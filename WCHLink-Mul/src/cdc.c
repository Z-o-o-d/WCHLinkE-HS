#include "ch32v30x.h"
#include "cdc.h"
#include <string.h>

// USART3 RX uses a circular DMA buffer so JTAG operations can run in parallel.
#define RING 4096u
#define DATA1 USBHS_UEP_T_TOG_DATA1
#define NAK USBHS_UEP_T_RES_NAK
#define U USBHSD
static uint8_t ring[RING] __attribute__((aligned(4)));
static uint8_t in[512] __attribute__((aligned(4)));
static uint8_t out[512] __attribute__((aligned(4)));
static uint8_t notify[16] __attribute__((aligned(4)));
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
    if (high_z) return true; // keep line coding without restarting USART3
    USART3->CTLR1 = 0;
    USART3->BRR = (60000000u + baud/2)/baud;
    USART3->CTLR2 = data[4] << 12;
    USART3->CTLR3 = 0xc0;
    USART3->CTLR1 = 0x200c | (data[5] ? 0x400 : 0) |
                    (data[5] == 1 ? 0x200 : 0) | (data[5] && data[6]==8 ? 0x1000 : 0);
    return true;
}

static void configure_pins(void)
{
    // Preserve USB data toggles when changing modes on a live COM port.
    U->UEP4_TX_CTRL = (U->UEP4_TX_CTRL & DATA1) | NAK;
    U->UEP4_RX_CTRL = (U->UEP4_RX_CTRL & DATA1) | NAK;
    GPIOB->CFGHR = (GPIOB->CFGHR & ~0xff00u) | 0x4400u;
    DMA1_Channel2->CFGR = DMA1_Channel3->CFGR = 0;
    USART3->CTLR1 = 0;
    USART3->CTLR3 = 0;
    sending = writing = false;
    head = 0;
    if (!high_z) {
        // Flush the UART and cancel any pre-isolation transfer.
        RCC->APB1PRSTR |= RCC_APB1Periph_USART3;
        RCC->APB1PRSTR &= ~RCC_APB1Periph_USART3;
        DMA1_Channel3->MADDR = (uint32_t)ring;
        DMA1_Channel3->PADDR = (uint32_t)&USART3->DATAR;
        DMA1_Channel3->CNTR = RING;
        DMA1_Channel3->CFGR = 0x20a1;
        DMA1_Channel2->MADDR = (uint32_t)out;
        DMA1_Channel2->PADDR = (uint32_t)&USART3->DATAR;
        cdc_configure(coding);
        GPIOB->CFGHR = (GPIOB->CFGHR & ~0xff00u) | 0x4b00u;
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
    U->UEP3_MAX_LEN = 16;
    U->UEP3_TX_DMA = (uint32_t)notify;
    U->UEP3_TX_CTRL = NAK;
    U->UEP4_MAX_LEN = packet;
    U->UEP4_TX_DMA = (uint32_t)in;
    U->UEP4_RX_DMA = (uint32_t)out;
    U->UEP4_TX_CTRL = NAK;
    U->UEP4_RX_CTRL = 0;
    RCC->AHBPCENR |= RCC_AHBPeriph_DMA1;
    RCC->APB1PCENR |= RCC_APB1Periph_USART3;
    configure_pins();
}

void cdc_receive(unsigned count)
{
    U->UEP4_RX_CTRL = ((U->UEP4_RX_CTRL ^ DATA1) & DATA1) | NAK;
    if (count && !high_z) {
        DMA1_Channel2->CFGR = 0;
        DMA1_Channel2->CNTR = count;
        DMA1_Channel2->CFGR = 0x1091; // memory to peripheral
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
    if (high_z) return;
    if (writing && DMA1_Channel2->CNTR == 0) {
        writing = false;
        U->UEP4_RX_CTRL &= DATA1;
    }
    unsigned tail = (RING-DMA1_Channel3->CNTR) & (RING-1);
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
