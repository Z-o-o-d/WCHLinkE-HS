#include "DAP_config.h"

// WCH SWIO, 120 MHz HCLK. Send MSB first and encode bits as low pulse
// widths. During turnaround charge the line briefly, then select input
// with a pull-up to let the target extend a zero pulse.
#ifdef LINKW
enum { TICKS = 16, IO_POS = 12 };
#else
enum { TICKS = 20, IO_POS = 20 };
#endif

static inline void wait_ticks(unsigned count)
{
    uint32_t start = SysTick->CNT;
    while ((uint32_t)(SysTick->CNT - start) < count) {}
}

static void pulse_out(unsigned bits, uint32_t val)
{
    while (bits) {
        bool one = (val >> (--bits)) & 1;
        PIN_SWDIO_TMS_CLR();
        wait_ticks(one ? TICKS : TICKS*3);
        PIN_SWDIO_TMS_SET();
        wait_ticks(one ? TICKS*3 : TICKS);
    }
}

static bool two_wire;
bool sdi_frame(uint8_t reg, bool write, uint32_t *data)
{
    if (two_wire) return rvswd_frame(reg,write,data);
    uint32_t output = GPIOA->CFGHR;
    uint32_t input = (output & ~(15u << IO_POS)) | (8u << IO_POS);
    pulse_out(9, 0x100 | (reg << 1) | write);
    if (write) {
        pulse_out(32, *data);
    } else {
        uint32_t v = 0;
        for (unsigned i=0; i<32; ++i) {
            PIN_SWDIO_TMS_CLR();
            wait_ticks(TICKS/2);
            PIN_SWDIO_TMS_SET();
            GPIOA->CFGHR = input;
            wait_ticks(TICKS);
            v = (v << 1) | PIN_SWDIO_IN();
            uint32_t start = SysTick->CNT;
            while (!PIN_SWDIO_IN()) {
                if ((uint32_t)(SysTick->CNT - start) > 2400) {
                    // Keep a stuck line released until the host reconnects.
                    return false;
                }
            }
            GPIOA->CFGHR = output;
            wait_ticks(TICKS);
        }
        *data = v;
    }
    delay_us(8);
    return true;
}

// Vendor request 81 04 selects SWIO, 81 05 selects RVSWD with a virtual
// RISC-V DTM. Disconnect, bus reset or a new DAP_Connect clears the mode.
unsigned sdi_cmd(const uint8_t *p, unsigned n, uint8_t *out)
{
    out[0] = 0x81;
    out[1] = 0xff;
    if (n < 2 || (p[1] != 4 && p[1] != 5)) return 2;
    dap_reset();
    two_wire = p[1] == 5;
    if (two_wire) {
        rvswd_start();
    } else {
        PIN_SWDIO_TMS_CLR();
        PIN_SWDIO_OUT_ENABLE();
        led(true);
        delay_us(2000);
        PIN_SWDIO_TMS_SET();
        delay_us(50);
    }
    uint32_t cfg = 0x5aa50400;
    for (unsigned i=0; i<2; ++i) {
        sdi_frame(0x7e, true, &cfg);
        sdi_frame(0x7d, true, &cfg);
    }
    if (!dtm_begin()) {
        dap_reset();
        return 2;
    }
    out[1] = 0;
    return 2;
}
