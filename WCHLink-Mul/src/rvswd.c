#include "DAP_config.h"

// WCH short RVSWD frame on CLK and IO, distinct from ARM SWD.
// MSB first, separate even parity for the header and data.
static inline void half_period(void)
{
    uint32_t start = SysTick->CNT;
    while ((uint32_t)(SysTick->CNT-start) < 60) {}
}

static void send_bits(uint32_t word,unsigned bits)
{
    while(bits) {
        --bits;
        PIN_SWCLK_TCK_CLR();
        PIN_SWDIO_OUT(word >> bits);
        half_period();
        PIN_SWCLK_TCK_SET();
        half_period();
    }
}

static unsigned read_bit(void)
{
    PIN_SWCLK_TCK_CLR();
    half_period();
    PIN_SWCLK_TCK_SET();
    half_period();
    return PIN_SWDIO_IN();
}

static unsigned parity(uint32_t x)
{
    x ^= x>>16;
    x ^= x>>8;
    x ^= x>>4;
    return (0x6996u >> (x & 15)) & 1;
}

static void stop_frame(void)
{
    send_bits(0,1);
    PIN_SWDIO_TMS_SET();
    delay_us(3);
}

void rvswd_start(void)
{
    port_swd();
    for(unsigned i=0; i<4; i++) send_bits(0xffffffff,25);
    stop_frame();
}

bool rvswd_frame(uint8_t reg,bool write,uint32_t *data)
{
    unsigned header = (reg<<1) | write;
    PIN_SWDIO_TMS_CLR();
    half_period();
    send_bits((header<<6) | (parity(header)<<5) | 0x15,14);
    bool ok=true;
    if(write) {
        send_bits(*data,32);
        send_bits(parity(*data),1);
    } else {
        uint32_t word=0;
        PIN_SWDIO_OUT_DISABLE();
        for(unsigned i=0; i<32; ++i) word=(word<<1) | read_bit();
        ok=read_bit()==parity(word);
        *data=word;
        PIN_SWCLK_TCK_CLR();
        PIN_SWDIO_TMS_SET();
        PIN_SWDIO_OUT_ENABLE();
    }
    send_bits(0x17,5);
    stop_frame();
    return ok;
}
