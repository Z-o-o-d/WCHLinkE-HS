#include "probe.h"
#include "probe_log.h"
#include "cdc.h"
#ifdef LINKW
#include "ch32v20x.h"
#include "ch32v20x_flash.h"
#else
#include "ch32v30x.h"
#include "ch32v30x_flash.h"
#endif
#include <string.h>

// Two erase blocks in our own application partition. A torn save leaves
// the preceding record intact. The factory bootloader and option bytes are outside these blocks.
#define FIRST 0x0801e000u
#define SECOND 0x0801f000u
#define MAGIC 0x4c450200u
static uint32_t active, generation;
static uint16_t defaults = 19;
static uint8_t route = 2;
#define UART_Z  0x20u
#define DEBUG_Z 0x40u
#define Z_MASK (UART_Z | DEBUG_Z)
#define RST_PP  0x80u
#define RST_PU  0x100u
#define DRIVE_MASK (RST_PP | RST_PU)
static uint8_t isolation;
static uint16_t drive_bits;

bool debug_high_z(void) { return (isolation & DEBUG_Z) != 0; }
static bool rst_high_z(void) { return route != 0 && debug_high_z(); }

static bool valid(unsigned bits)
{
    return (bits & DRIVE_MASK) != DRIVE_MASK && (bits & 0x18) != 0x18 &&
           !((bits & DEBUG_Z) && (bits & 0x18) && (bits & 4));
}

static bool load_record(uint32_t addr)
{
    volatile const uint32_t *r = (volatile const uint32_t *)addr;
    // Bit 8 was zero in all existing records. Both new flags clear means OD.
    if ((r[0]&~0x1ffu) != MAGIC || !valid(r[0]&0x1ffu) ||
        r[2] != ~r[0] || r[3] != ~r[1]) return false;
    if (active && (int32_t)(r[1]-generation) <= 0) return false;
    defaults = r[0]&0x1ffu;
    generation = r[1];
    active = addr;
    return true;
}

static bool save(uint16_t bits)
{
    if (bits == defaults) return true;
    uint32_t addr = active == FIRST ? SECOND : FIRST;
    uint32_t record[] = {MAGIC | bits, generation+1, ~(MAGIC | bits), ~(generation+1)};
    FLASH_Unlock();
    bool ok = FLASH_ErasePage(addr) == FLASH_COMPLETE;
    for (unsigned i=0; ok && i<4; i++)
        ok = FLASH_ProgramWord(addr+4*i,record[i]) == FLASH_COMPLETE;
    FLASH_Lock();
    return ok && load_record(addr) && defaults == bits;
}

static void apply(uint16_t bits)
{
    // Disconnect before removing power. Reconnect only after power is applied.
    bool detach = (bits & DEBUG_Z) && !debug_high_z();
    isolation = bits & Z_MASK;
    if (detach || (power_get() & ~(unsigned)bits) != 0) dap_reset();
    route = (bits >> 3) & 3;
    drive_bits = bits & DRIVE_MASK;
    enum rst_output output = drive_bits == RST_PP ? RST_PUSH_PULL :
                             drive_bits == RST_PU ? RST_PULL_UP : RST_OPEN_DRAIN;
    if (bits & UART_Z) cdc_set_high_z(true);
    if (rst_high_z()) rst_mode(RST_FLOAT, false);
    else if (bits & 4) rst_mode(output, true);
    else if (output != RST_PUSH_PULL) rst_mode(output, false);
    power_set(bits & 3);
    if (!rst_high_z() && !(bits & 4) && output == RST_PUSH_PULL) rst_mode(output, false);
    if (!(bits & UART_Z)) cdc_set_high_z(false);
}

void control_init(void)
{
    load_record(FIRST);
    load_record(SECOND);
    apply(defaults);
}

void routed_reset(unsigned source, bool high)
{
    if (!rst_high_z() && route == source) rst_drive(!high);
}

bool reset_level(unsigned source) { return debug_high_z() || route != source || (GPIOC->INDR & 256); }
bool reset_target(void)
{
    if (debug_high_z() || route != 1) return false;
    rst_drive(true);
    delay_us(1000);
    rst_drive(false);
    return true;
}

void report_state(uint8_t *dst, bool hs)
{
    memcpy(dst, "LEHS", 4);
    dst[4] = 2;
    dst[5] = power_get() | ((GPIOC->OUTDR & 256) ? 0 : 4) | (route << 3) | isolation | 128; // supports PU
    // Keep USB speed in byte 6 bit 7 for older hosts. Report drive mode separately.
    dst[6] = (defaults & 127) | (hs ? 128 : 0);
    dst[7] = ((GPIOC->INDR & 256) ? 1 : 0) | 2 | 4 | 8  // PC8, Hi-Z, locator, RST mode support
           | ((drive_bits & RST_PP) ? 16 : 0) | ((defaults & RST_PP) ? 32 : 0)
           | ((drive_bits & RST_PU) ? 64 : 0) | ((defaults & RST_PU) ? 128 : 0);
}

#ifdef LINKW
extern bool linkw_request_iap(void);
extern bool linkw_pair_window(uint8_t seconds);
static bool pending_iap;
static bool arm_iap(void)
{
    __disable_irq();
    pending_iap=linkw_request_iap();
    __enable_irq();
    return pending_iap;
}
void finish_control(void)
{
    if(!pending_iap)return;
    delay_us(25000);
    port_enable(false);
    cdc_set_high_z(true);
    rst_mode(RST_FLOAT,false);
    USBFSD->BASE_CTRL=0;
    delay_us(50000);
    NVIC_SystemReset();
    for(;;){}
}
#else
// LinkE-R0-1v3: same boot selection record used by the two supplied
// WCH firmwares. Preserve every other byte, including the RV/ARM setting.
static bool pending_iap;
static bool arm_iap(void)
{
    const uint32_t addr = 0x08037f00u;
    uint32_t image[64];
    uint8_t *b = (uint8_t *)image;
    memcpy(image,(const void *)addr,sizeof(image));
    if (memcmp(b+8,"@WCH",4) || b[13]!=0x5a) return false;
    b[13] = 0xa5;
    FLASH_Unlock_Fast();
    FLASH_ErasePage_Fast(addr);
    FLASH_ProgramPage_Fast(addr,image);
    FLASH_Lock_Fast();
    pending_iap = !memcmp((const void *)addr,image,sizeof(image));
    return pending_iap;
}

void finish_control(void)
{
    if (!pending_iap) return;
    delay_us(25000);
    port_enable(false);
    cdc_set_high_z(true);
    rst_mode(RST_FLOAT, false);
    USBHSD->CONTROL = USBHS_UC_CLR_ALL | USBHS_UC_RESET_SIE;
    delay_us(50000);
    NVIC_SystemReset();
    for (;;) {}
}

#endif

bool control_request(const uint8_t *p)
{
    if (memcmp(p,"LEHS",4) || p[4] != 2 || p[7] != (0x5a ^ p[5] ^ p[6])) return false;
    uint16_t bits = p[5];
    switch (p[6]) {
    // 7/8 select OD or PP, 9/10 select internal pull-up. Preserve legacy writes.
    case 1: case 4: case 7: case 9:
        if (p[6] == 9) bits |= RST_PU;
        else if (p[6] != 7) bits = (bits & ~RST_PP) | drive_bits;
        if (p[6] == 1) bits = (bits & ~Z_MASK) | isolation;
        if (!valid(bits)) return false;
        apply(bits);
        probe_log(LOG_CONFIG,p[6],bits);
        return true;
    case 2: case 5: case 8: case 10:
        if (p[6] == 10) bits |= RST_PU;
        else if (p[6] != 8) bits = (bits & ~RST_PP) | (defaults & DRIVE_MASK);
        if (p[6] == 2) bits = (bits & ~Z_MASK) | (defaults & Z_MASK);
        if(!valid(bits)||!save(bits))return false;
        probe_log(LOG_CONFIG,p[6],bits);
        return true;
    case 6: {
        static uint8_t previous;
        if(!led_locate(p[5]))return false;
        if(previous!=p[5])probe_log(LOG_LOCATOR,p[5],0);
        previous=p[5];
        return true;
    }
#ifdef LINKW
    case 0x50: return linkw_pair_window(p[5]);
#endif
    case 0x49: return p[5] == 0xa5 && arm_iap();
    case 3:
        if (rst_high_z() || !p[5] || p[5] > 50) return false;
        probe_log(LOG_CONFIG,3,p[5]);
        rst_drive(true);
        delay_us(p[5]*1000);
        rst_drive(false);
        return true;
    default: return false;
    }
}
