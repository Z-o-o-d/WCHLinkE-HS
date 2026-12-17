#include "ch32v30x.h"
#include "probe.h"
#include "cdc.h"
#include <string.h>

#define U USBHSD
#define DMA __attribute__((aligned(4)))
#define DATA1 USBHS_UEP_T_TOG_DATA1
#define NAK USBHS_UEP_T_RES_NAK
#define STALL USBHS_UEP_T_RES_STALL
#include "usb_log.h"
#define LOHI(x) ((x)&255), ((x)>>8)
static uint8_t ep0[64] DMA, rx[512] DMA, tx[512] DMA, hid_in[8] DMA;
static uint8_t config, address, idle;
static bool setting_power, setting_line;
static unsigned packet;
static const uint8_t *next_in;
static unsigned remaining;
static uint8_t scratch[192];

// Basic USB inventories expose iManufacturer even when they skip configurations.
// The full patch number is in iManufacturer and DAP_Info 0x09.
#define USB_MAKER VENDOR " " LINKE_LABEL " | Docs: https://github.com/Z-o-o-d/WCHLinkE-HS"
#define USB_FEATURES "CMSIS-DAP v2 / SWD / JTAG / WCH-SDI / UART / HID Power + RST"
static const char *const strings[] = {
    USB_MAKER, PRODUCT, serial, "CMSIS-DAP v2", "LinkE-HS Power", USB_FEATURES, "LinkE-HS Log"
};
// utf16 also writes a terminating pair after the transmitted descriptor.
_Static_assert(2 + 2 * sizeof(USB_MAKER) <= sizeof(scratch), "USB manufacturer too long");
_Static_assert(2 + 2 * sizeof(USB_FEATURES) <= sizeof(scratch), "USB configuration too long");

static const uint8_t device[] = {
    18,1,0,2,0xef,2,1,64, LOHI(0x1209),LOHI(0x0001),LOHI(0x0200),1,2,3,1
};
static const uint8_t qualifier[] = {10,6,0,2,0xef,2,1,64,1,0};
static const uint8_t report[] = {
    0x06,0x31,0xff,0x09,1,0xa1,1,0x15,0,0x26,255,0,0x75,8,0x95,8,
    0x09,2,0xb1,2,0x09,3,0x81,2,0xc0
};
static uint8_t cfg[] = {
    9,2,148,0,5,1,6,0x80,250,
    9,4,0,0,2,255,0,0,4,
    7,5,1,2,0,2,0, 7,5,0x81,2,0,2,0,
    9,4,1,0,1,3,0,0,5,
    9,0x21,0x11,1,0,1,0x22,LOHI(sizeof(report)),
    7,5,0x82,3,8,0,8,
    8,11,2,2,2,2,1,0,
    9,4,2,0,1,2,2,1,0,
    5,0x24,0,0x10,1, 5,0x24,1,0,3, 4,0x24,2,2, 5,0x24,6,2,3,
    7,5,0x83,3,16,0,8,
    9,4,3,0,2,10,0,0,0,
    7,5,4,2,0,2,0, 7,5,0x84,2,0,2,0,
    LOG_DESCRIPTOR(7)
};
_Static_assert(sizeof(cfg)==148,"configuration length");
static const uint8_t lang[] = {4,3,9,4};
static const uint8_t msft[] = {18,3,'M',0,'S',0,'F',0,'T',0,'1',0,'0',0,'0',0,0x20,0};
static const uint8_t compat[40] = {
    40,0,0,0,0,1,4,0,1,0,0,0,0,0,0,0,0,1,'W','I','N','U','S','B'
};

static void endpoints(void)
{
    packet = (U->SPEED_TYPE & USBHS_USB_SPEED_TYPE) == USBHS_USB_SPEED_HIGH ? 512 : 64;
    U->ENDP_CONFIG = USBHS_UEP1_R_EN | USBHS_UEP1_T_EN | USBHS_UEP2_T_EN |
                     USBHS_UEP3_T_EN | USBHS_UEP4_T_EN | USBHS_UEP4_R_EN | USBHS_UEP5_T_EN;
    U->UEP5_TX_DMA = (uint32_t)&log_tx;
    U->UEP5_MAX_LEN = sizeof(log_tx);
    U->UEP5_TX_CTRL = NAK;
    cdc_reset(packet);
    U->UEP0_MAX_LEN = 64;
    U->UEP1_MAX_LEN = packet;
    U->UEP2_MAX_LEN = 8;
    U->UEP0_DMA = (uint32_t)ep0;
    U->UEP1_RX_DMA = (uint32_t)rx;
    U->UEP1_TX_DMA = (uint32_t)tx;
    U->UEP2_TX_DMA = (uint32_t)hid_in;
    U->UEP0_TX_CTRL = U->UEP1_TX_CTRL = U->UEP2_TX_CTRL = NAK;
    U->UEP0_RX_CTRL = 0;
    U->UEP1_RX_CTRL = config ? 0 : NAK;
}

static unsigned utf16(uint8_t *dst, const char *s)
{
    unsigned n = 0;
    do {
        dst[n++] = *s;
        dst[n++] = 0;
    } while (*s++);
    return n;
}

static void send_part(unsigned toggle)
{
    unsigned count = remaining < 64 ? remaining : 64;
    if (count) {
        memcpy(ep0, next_in, count);
        next_in += count;
        remaining -= count;
    }
    U->UEP0_TX_LEN = count;
    U->UEP0_TX_CTRL = toggle;
    U->UEP0_RX_CTRL = DATA1;
}

static void stall(void)
{
    U->UEP0_TX_CTRL = U->UEP0_RX_CTRL = DATA1 | STALL;
}

static volatile uint8_t *endpoint(unsigned index)
{
    if (index == 0x83) return &U->UEP3_TX_CTRL;
    if (index == 4) return &U->UEP4_RX_CTRL;
    if (index == 0x84) return &U->UEP4_TX_CTRL;
    if (index == 1) return &U->UEP1_RX_CTRL;
    if (index == 0x81) return &U->UEP1_TX_CTRL;
    if (index == 0x85) return &U->UEP5_TX_CTRL;
    if (index == 0x82) return &U->UEP2_TX_CTRL;
    return NULL;
}

static void setup(void)
{
    unsigned req = (ep0[0] << 8) | ep0[1];
    unsigned value = ep0[2] | (ep0[3] << 8);
    unsigned index = ep0[4] | (ep0[5] << 8);
    unsigned len = ep0[6] | (ep0[7] << 8);
    unsigned size = 0;
    volatile uint8_t *ctrl = endpoint(index);
    setting_line = false;
    address = 255;
    setting_power = false;
    remaining = 0;
    next_in = scratch;
    U->UEP0_TX_CTRL = U->UEP0_RX_CTRL = NAK;
    if (!(req & 0x8000) && len && req != 0x2109 && req != 0x2120) return stall();
#define REPLY(a) do { next_in = a; size = sizeof(a); } while (0)
    switch (req) {
    case 0x8006:
        if (value == 0x100) REPLY(device);
        else if (value == 0x600) REPLY(qualifier);
        else if (value == 0x200 || value == 0x700) {
            bool hs = (U->SPEED_TYPE & USBHS_USB_SPEED_TYPE) == USBHS_USB_SPEED_HIGH;
            if (value == 0x700) hs = !hs;
            cfg[1] = value >> 8;
            cfg[113] = cfg[120] = cfg[22] = cfg[29] = hs ? 0 : 64;
            cfg[114] = cfg[121] = cfg[23] = cfg[30] = hs ? 2 : 0;
            REPLY(cfg);
        } else if (value == 0x300) REPLY(lang);
        else if (value == 0x3ee) REPLY(msft);
        else if (value >= 0x301 && value < 0x301 + sizeof(strings)/sizeof(strings[0])) {
            size = utf16(scratch+2, strings[value-0x301]);
            scratch[0] = size;
            scratch[1] = 3;
        } else return stall();
        break;
    case 0x8106:
        if (index != 1 && index != 4) return stall();
        if (value == 0x2200 && index == 4) REPLY(log_report);
        else if (value == 0x2200) REPLY(report);
        else if (value == 0x2100) { next_in = cfg+(index==4?132:41); size = 9; }
        else return stall();
        break;
    case 0xc020:
        if (index != 4) return stall();
        REPLY(compat);
        break;
    case 0xc120: { // Microsoft OS 1.0 extended properties, interface 0
        if (index != 5 || value != 0) return stall();
        const uint8_t head[] = {146,0,0,0,0,1,5,0,1,0,136,0,0,0,7,0,0,0,42,0};
        memset(scratch, 0, sizeof(scratch));
        memcpy(scratch, head, sizeof(head));
        utf16(scratch+20,"DeviceInterfaceGUIDs");
        scratch[62] = 80;
        utf16(scratch+66,"{CDB3B5AD-293B-4663-AA36-1AAE46463776}");
        size = 146;
        break;
    }
    case 0x0005:
        if (value > 127) return stall();
        address = value;
        break;
    case 0x0009:
        if (value > 1) return stall();
        config = value;
        probe_log(LOG_USB,config,packet);
        dap_reset();

        endpoints();
        break;
    case 0x8008: scratch[0] = config; size = 1; break;
    case 0x810a: scratch[0] = 0; size = 1; break;
    case 0x010b: if (value || index > 4) return stall(); break;
    case 0x8000: case 0x8100: case 0x8200:
        scratch[0] = ctrl && req == 0x8200 && (*ctrl & 3) == STALL;
        scratch[1] = 0;
        size = 2;
        break;
    case 0x0201: case 0x0203:
        if (value || !ctrl) return stall();
        *ctrl = req == 0x0203 ? STALL : (index < 0x80 ? 0 : NAK);
        break;
    case 0x2120:
        if (index != 2 || len != 7) return stall();
        setting_line = true;
        U->UEP0_RX_CTRL = DATA1;
        return;
    case 0xa121: if (index != 2) return stall(); REPLY(coding); break;
    case 0x2122: if (index != 2) return stall(); break;
    case 0x210a: if(index==4)log_idle=value>>8;else idle=value>>8; break;
    case 0xa102: scratch[0] = index==4?log_idle:idle; size = 1; break;
    case 0xa101:
        if(index==4 && (value==0x100 || value==0x300)){
            memcpy(scratch,value==0x300?&log_status:&log_tx,8);size=8;break;
        }
        if (index != 1 || (value != 0x300 && value != 0x100)) return stall();
        report_state(scratch, packet == 512);
        size = 8;
        break;
    case 0x2109:
        if (!config || index != 1 || value != 0x300 || len != 8) return stall();
        setting_power = true;
        U->UEP0_RX_CTRL = DATA1;
        return;
    default: return stall();
    }
    remaining = len < size ? len : size;
    send_part(DATA1);
}

static void transfer(uint8_t st)
{
    switch (st & (USBHS_UIS_TOKEN_MASK | USBHS_UIS_ENDP_MASK)) {
    case USBHS_UIS_TOKEN_IN:
        finish_control();
        if (address != 255) { U->DEV_AD = address; address = 255; }
        send_part((U->UEP0_TX_CTRL ^ DATA1) & DATA1);
        break;
    case USBHS_UIS_TOKEN_OUT:
        if (!(st & USBHS_UIS_TOG_OK)) break;
        if (setting_line) {
            setting_line = false;
            if (U->RX_LEN != 7 || !cdc_configure(ep0)) return stall();
            uint32_t baud;
            memcpy(&baud,ep0,4);
            probe_log(LOG_BAUD,0,baud);
            send_part(DATA1);
        } else if (setting_power) {
            setting_power = false;
            if (U->RX_LEN != 8 || !control_request(ep0)) return stall();
            report_state(hid_in, packet == 512);
            U->UEP2_TX_LEN = 8;
            U->UEP2_TX_CTRL &= DATA1;
            send_part(DATA1);
        } else U->UEP0_TX_CTRL = NAK;
        break;
    case USBHS_UIS_TOKEN_OUT | 1:
        if (!(st & USBHS_UIS_TOG_OK)) break;
        U->UEP1_RX_CTRL = ((U->UEP1_RX_CTRL ^ DATA1) & DATA1) | NAK;
        unsigned count = dap(rx, U->RX_LEN, tx, packet);
        if (count) {
            U->UEP1_TX_LEN = count;
            U->UEP1_TX_CTRL &= DATA1;
        } else U->UEP1_RX_CTRL &= DATA1;
        break;
    case USBHS_UIS_TOKEN_IN | 1:
        U->UEP1_TX_CTRL = ((U->UEP1_TX_CTRL ^ DATA1) & DATA1) | NAK;
        U->UEP1_RX_CTRL &= DATA1;
        break;
    case USBHS_UIS_TOKEN_IN | 5: log_sent(); break;
    case USBHS_UIS_TOKEN_IN | 4: cdc_sent(); break;
    case USBHS_UIS_TOKEN_OUT | 4:
        if (st & USBHS_UIS_TOG_OK) cdc_receive(U->RX_LEN);
        break;
    case USBHS_UIS_TOKEN_IN | 2:
        U->UEP2_TX_CTRL = ((U->UEP2_TX_CTRL ^ DATA1) & DATA1) | NAK;
        break;
    }
}

int main(void)
{
    board_init();
    // HSE 12 MHz / 3 = 4 MHz USB PHY reference (same as LinkE JTAG).
    RCC->CFGR2 = 0xd2000000;
    RCC->AHBPCENR |= RCC_AHBPeriph_USBHS;
    U->CONTROL = USBHS_UC_CLR_ALL | USBHS_UC_RESET_SIE;
    delay_us(100);
    U->CONTROL = 0;
    U->HOST_CTRL = USBHS_UH_PHY_SUSPENDM;
    U->CONTROL = USBHS_UC_DMA_EN | USBHS_UC_INT_BUSY | USBHS_UC_SPEED_HIGH;
    U->INT_EN = USBHS_UIE_SETUP_ACT | USBHS_UIE_TRANSFER | USBHS_UIE_BUS_RST | USBHS_UIE_SUSPEND;
    U->INT_FG = 255;
    endpoints();
    U->CONTROL |= USBHS_UC_DEV_PU_EN;
    // Single-buffer polling. INT_BUSY NAKs new traffic during a transaction.
    for (;;) {
        led_service();
        if (config) { cdc_service();log_poll(); }
        uint8_t flags = U->INT_FG;
        if (flags & USBHS_UIF_BUS_RST) {
            config = 0;
            U->DEV_AD = 0;
            dap_reset();

            endpoints();
            U->INT_FG = flags;
        } else if (flags & USBHS_UIF_TRANSFER) {
            transfer(U->INT_ST);
            U->INT_FG = USBHS_UIF_TRANSFER;
        } else if (flags & USBHS_UIF_SETUP_ACT) {
            setup();
            U->INT_FG = USBHS_UIF_SETUP_ACT;
        } else if (flags & USBHS_UIF_SUSPEND) {
            if (U->MIS_ST & USBHS_UMS_SUSPEND) {
                dap_reset();

            }
            U->INT_FG = USBHS_UIF_SUSPEND;
        }
    }
}
