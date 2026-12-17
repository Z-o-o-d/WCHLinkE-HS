#include "cdc.h"
#include <string.h>

// RX uses a circular DMA buffer so JTAG operations can run in parallel.
#define RING 4096u
static uint8_t ring[RING] __attribute__((aligned(4)));
static uint8_t notify[16] __attribute__((aligned(4)));

#ifdef LINKW
#include "ch32v20x.h"
#include "ch32v20x_usb.h"
#define DATA1 USBFS_UEP_T_TOG
#define NAK USBFS_UEP_T_RES_NAK
#define U USBFSD
#define UART_PORT USART2
#define UART_HZ 48000000u
#define UART_CLOCK RCC_APB1Periph_USART2
#define UART_TX_DMA DMA1_Channel7
#define UART_RX_DMA DMA1_Channel6
#define UART_PINS GPIOA->CFGLR // PA2 TX and PA3 RX
// USBFS bidirectional EP4 requires consecutive OUT and IN buffers.
static uint8_t ep4[128] __attribute__((aligned(4)));
static uint8_t *const out=ep4, *const in=ep4+64;
#else
#include "ch32v30x.h"
#define DATA1 USBHS_UEP_T_TOG_DATA1
#define NAK USBHS_UEP_T_RES_NAK
#define U USBHSD
#define UART_PORT USART3
#define UART_HZ 60000000u
#define UART_CLOCK RCC_APB1Periph_USART3
#define UART_TX_DMA DMA1_Channel2
#define UART_RX_DMA DMA1_Channel3
#define UART_PINS GPIOB->CFGHR // PB10 TX and PB11 RX
static uint8_t in[512] __attribute__((aligned(4)));
static uint8_t out[512] __attribute__((aligned(4)));
#endif
uint8_t coding[7] = {0,0xc2,1,0,0,0,8};
static unsigned head, packet_size;
static bool sending, writing, high_z;

bool cdc_configure(const uint8_t *data)
{
    uint32_t baud;
    memcpy(&baud,data,4);
    if (baud < 1200 || baud > 3000000 || data[4] > 2 ||
        data[5] > 2 || (data[6] != 8 && !(data[6] == 7 && data[5]))) return false;
    if (coding != data) memcpy(coding,data,7);
    if (high_z) return true; // keep line coding without restarting the UART
    UART_PORT->CTLR1 = 0;
    UART_PORT->BRR = (UART_HZ + baud/2)/baud;
    UART_PORT->CTLR2 = (data[4] == 1 ? 3 : data[4]) << 12;
    UART_PORT->CTLR3 = 0xc0;
    UART_PORT->CTLR1 = 0x200c | (data[5] ? 0x400 : 0) |
                    (data[5] == 1 ? 0x200 : 0) | (data[5] && data[6]==8 ? 0x1000 : 0);
    return true;
}

static void configure_pins(void)
{
    // Preserve USB data toggles when changing modes on a live COM port.
    U->UEP4_TX_CTRL = (U->UEP4_TX_CTRL & DATA1) | NAK;
    U->UEP4_RX_CTRL = (U->UEP4_RX_CTRL & DATA1) | NAK;
    UART_PINS = (UART_PINS & ~0xff00u) | 0x4400u;
    UART_TX_DMA->CFGR = UART_RX_DMA->CFGR = 0;
    UART_PORT->CTLR1 = 0;
    UART_PORT->CTLR3 = 0;
    sending = writing = false;
    head = 0;
    if (!high_z && packet_size) {
        // Flush the UART and cancel any pre-isolation transfer.
        RCC->APB1PRSTR |= UART_CLOCK;
        RCC->APB1PRSTR &= ~UART_CLOCK;
        UART_RX_DMA->MADDR = (uint32_t)ring;
        UART_RX_DMA->PADDR = (uint32_t)&UART_PORT->DATAR;
        UART_RX_DMA->CNTR = RING;
        UART_RX_DMA->CFGR = 0x20a1;
        UART_TX_DMA->MADDR = (uint32_t)out;
        UART_TX_DMA->PADDR = (uint32_t)&UART_PORT->DATAR;
        cdc_configure(coding);
        UART_PINS = (UART_PINS & ~0xff00u) | 0x4b00u;
    }
    U->UEP4_RX_CTRL &= DATA1;
}

void cdc_set_high_z(bool value)
{
    if (high_z == value) return;
    high_z = value;
    if (packet_size) configure_pins(); // USB clocks may not be ready at boot
}

void cdc_reset(unsigned packet)
{
    packet_size = packet;
#ifdef LINKW
    U->UEP3_DMA = (uint32_t)notify;
    U->UEP4_DMA = (uint32_t)ep4;
#else
    U->UEP3_MAX_LEN = 16;
    U->UEP3_TX_DMA = (uint32_t)notify;
    U->UEP4_MAX_LEN = packet;
    U->UEP4_TX_DMA = (uint32_t)in;
    U->UEP4_RX_DMA = (uint32_t)out;
#endif
    U->UEP3_TX_CTRL = NAK;
    U->UEP4_TX_CTRL = NAK;
    U->UEP4_RX_CTRL = 0;
    RCC->AHBPCENR |= RCC_AHBPeriph_DMA1;
    RCC->APB1PCENR |= UART_CLOCK;
    configure_pins();
}

void cdc_receive(unsigned count)
{
    U->UEP4_RX_CTRL = ((U->UEP4_RX_CTRL ^ DATA1) & DATA1) | NAK;
    if (count && count <= packet_size && !high_z) {
        UART_TX_DMA->CFGR = 0;
        UART_TX_DMA->CNTR = count;
        UART_TX_DMA->CFGR = 0x1091; // memory to peripheral
        writing = true;
    } else U->UEP4_RX_CTRL &= DATA1;
}

void cdc_sent(void)
{
    U->UEP4_TX_CTRL = ((U->UEP4_TX_CTRL ^ DATA1) & DATA1) | NAK;
    sending = false;
}

void cdc_service(void)
{
    if (high_z || !packet_size) return;
    if (writing && UART_TX_DMA->CNTR == 0) {
        writing = false;
        U->UEP4_RX_CTRL &= DATA1;
    }
    unsigned tail = (RING-UART_RX_DMA->CNTR) & (RING-1);
    if (sending || head == tail) return;
    unsigned count = (tail-head) & (RING-1);
    if (count >= packet_size) count = packet_size-1;
    for (unsigned i = 0; i < count; i++) {
        in[i] = ring[head];
        head = (head+1) & (RING-1);
    }
    sending = true;
    U->UEP4_TX_LEN = count;
    U->UEP4_TX_CTRL &= DATA1;
}
