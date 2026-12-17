#include "ch32v30x.h"
#include "probe.h"

#define TMS (1u << 13)  // PA13
#define TCK (1u << 13)  // PB13
#define TDO (1u << 14)  // PB14
#define TDI (1u << 15)  // PB15
#define RST (1u << 8)   // PC8, open drain by default
#define BLUE (1u << 9)
#define EN3_N (1u << 5) // PA5
#define EN5_N (1u << 12)// PB12
#define CPU_HZ 120000000u

char serial[11];
uint32_t probe_uid[3];
static unsigned spi_ctl, half_ticks;

static void mode(GPIO_TypeDef *gpio, unsigned pin, unsigned value)
{
    volatile uint32_t *reg = pin < 8 ? &gpio->CFGLR : &gpio->CFGHR;
    unsigned pos = (pin & 7) * 4;
    *reg = (*reg & ~(15u << pos)) | (value << pos);
}

static inline void drive(GPIO_TypeDef *gpio, unsigned mask, bool high)
{
    gpio->BSHR = high ? mask : mask << 16;
}

static bool debug_led, blue_on;
static uint8_t locator_flashes;
static uint32_t locator_last, locator_start;

static void blue_set(bool on)
{
    blue_on = on;
    drive(GPIOC, BLUE, !on);
}

void led(bool on)
{
    debug_led = on;
    if (!locator_flashes) blue_set(on);
}

bool led_locate(uint8_t flashes)
{
    if (flashes > 3) return false;
    uint32_t now = (uint32_t)SysTick->CNT;
    // Renew the timeout without restarting the current group of flashes.
    if (flashes != locator_flashes || now - locator_last >= CPU_HZ)
        locator_start = now;
    locator_last = now;
    locator_flashes = flashes;
    if (!flashes) blue_set(debug_led);
    return true;
}

void led_service(void)
{
    if (!locator_flashes) return;
    uint32_t now = (uint32_t)SysTick->CNT;
    if (now - locator_last >= CPU_HZ) {
        locator_flashes = 0;
        blue_set(debug_led);
        return;
    }
    // One group per second, alternating 100 ms on and 100 ms off.
    if (now - locator_start >= CPU_HZ) locator_start += CPU_HZ;
    unsigned slot = (now - locator_start) / (CPU_HZ / 10);
    bool on = slot < 2u * locator_flashes && !(slot & 1u);
    if (on != blue_on) blue_set(on);
}

void power_set(unsigned rails)
{
    drive(GPIOA, EN3_N, !(rails & 1));
    drive(GPIOB, EN5_N, !(rails & 2));
}

unsigned power_get(void)
{
    return ((GPIOA->OUTDR & EN3_N) ? 0u : 1u) |
           ((GPIOB->OUTDR & EN5_N) ? 0u : 2u);
}

void port_enable(bool on)
{
    if (debug_high_z()) on = false;
    if (on) {
        drive(GPIOB, TCK, false);
        drive(GPIOB, TDI, true);
        drive(GPIOA, TMS, true);

    }
    mode(GPIOB, 14, 4);
    mode(GPIOB, 15, on ? 3 : 4);
    mode(GPIOA, 13, on ? 3 : 4);
    mode(GPIOB, 13, on ? 3 : 4);

    led(on);
}

static inline void wait_ticks(unsigned n)
{
    uint32_t start = SysTick->CNT;
    while ((uint32_t)(SysTick->CNT - start) < n) {}
}

void delay_us(unsigned us) { wait_ticks(us * (CPU_HZ / 1000000)); }

void board_init(void)
{
    RCC->APB2PCENR |= 0x1d; // AFIO + A/B/C
    // Release all target signals before loading the saved power and pin states.
    AFIO->PCFR1 = AFIO_PCFR1_SWJ_CFG_DISABLE;
    port_enable(false);
    mode(GPIOB, 10, 4);
    mode(GPIOB, 11, 4);
    rst_mode(RST_FLOAT, false);
    power_set(0);
    mode(GPIOA, 5, 2);
    mode(GPIOB, 12, 2);
    led(false);
    mode(GPIOC, 9, 2);
    control_init();

    RCC->CTLR |= RCC_HSION;
    while (!(RCC->CTLR & RCC_HSIRDY)) {}
    RCC->CFGR0 &= ~RCC_SW;
    while (RCC->CFGR0 & RCC_SWS) {}
    RCC->CTLR &= ~RCC_PLLON;
    while (RCC->CTLR & RCC_PLLRDY) {}
    RCC->CTLR |= RCC_HSEON;
    while (!(RCC->CTLR & RCC_HSERDY)) {}
    RCC->CFGR2 = 0;
    RCC->CFGR0 = RCC_PLLSRC_HSE | RCC_PLLMULL10_EXTEN | RCC_PPRE1_DIV2;
    RCC->CTLR |= RCC_PLLON;
    while (!(RCC->CTLR & RCC_PLLRDY)) {}
    RCC->CFGR0 |= RCC_SW_PLL;
    while ((RCC->CFGR0 & RCC_SWS) != RCC_SWS_PLL) {}
    SysTick->CTLR = 0;
    SysTick->CNT = 0;
    SysTick->CMP = ~(uint64_t)0;
    SysTick->CTLR = 5; // free running, HCLK, no IRQ
    RCC->APB1PCENR |= RCC_APB1Periph_SPI2;
    set_clock(1000000);
    // The high word alone repeats on real LinkE units. Mix all 96 bits
    // (little endian) and use 10 hex digits like the original JTAG string.
    for (unsigned i=0; i<3; ++i)
        probe_uid[i] = ((volatile const uint32_t *)0x1ffff7e8u)[i];
    uint64_t hash = 14695981039346656037ULL;
    for (unsigned i=0; i<sizeof(probe_uid); ++i)
        hash = (hash ^ ((const uint8_t *)probe_uid)[i]) * 1099511628211ULL;
    for (unsigned i=0; i<10; ++i)
        serial[i] = "0123456789ABCDEF"[(hash >> (60 - 4*i)) & 15];
    serial[10] = 0;
}

void set_clock(uint32_t hz)
{
    // SPI2 on APB1 at 60 MHz. Round down to a supported SCK rate.
    if (hz > 30000000u) hz = 30000000u;
    unsigned br = 0;
    while (br < 8 && (CPU_HZ >> (br + 2)) > hz) ++br;
    spi_ctl = br == 8 ? 0 : (0x0384u | (br << 3)); // software NSS, master, LSB, mode 0
    half_ticks = (CPU_HZ / 2 + hz - 1) / hz;
}

static enum rst_output rst_output = RST_FLOAT;

void rst_drive(bool low)
{
    // PC8 has no pull-up in output mode. Assert with OD, release as input PU.
    // Disconnect the previous driver before changing the latch to high.
    if (rst_output == RST_FLOAT) {
        mode(GPIOC, 8, 4);
        drive(GPIOC, RST, true);
    } else if (!low && rst_output != RST_PUSH_PULL) {
        mode(GPIOC, 8, 7);
        drive(GPIOC, RST, true);
        if (rst_output == RST_PULL_UP) mode(GPIOC, 8, 8);
    } else {
        drive(GPIOC, RST, !low);
        mode(GPIOC, 8, rst_output == RST_PUSH_PULL ? 3 : 7);
    }
}

void rst_mode(enum rst_output output, bool low)
{
    rst_output = output;
    rst_drive(low);
}

uint8_t shift(unsigned bits, bool tms, uint8_t tdi)
{
    drive(GPIOB, TCK, false);
    drive(GPIOA, TMS, tms);
    if (bits == 8 && spi_ctl) {
        uint32_t gpio = GPIOB->CFGHR;
        SPI2->CTLR1 = spi_ctl | 0x40;
        GPIOB->CFGHR = (gpio & 0x000fffff) | 0xb4b00000;
        SPI2->DATAR = tdi;
        while (!(SPI2->STATR & 1)) {}
        uint8_t in = SPI2->DATAR;
        while (SPI2->STATR & 0x80) {}
        drive(GPIOB, TDI, tdi & 128);
        GPIOB->CFGHR = gpio;
        SPI2->CTLR1 = spi_ctl;
        return in;
    }
    uint8_t in = 0;
    for (unsigned i = 0; i < bits; ++i) {
        drive(GPIOB, TDI, (tdi >> i) & 1);
        wait_ticks(half_ticks);
        drive(GPIOB, TCK, true);
        if (GPIOB->INDR & TDO) in |= 1u << i;
        wait_ticks(half_ticks);
        drive(GPIOB, TCK, false);
    }
    return in;
}
void port_swd(void)
{
    port_enable(false);
    if (debug_high_z()) return;
    drive(GPIOA, TMS, true);
    drive(GPIOB, TCK, true);

    mode(GPIOA, 13, 3);
    mode(GPIOB, 13, 3);

    led(true);
}
