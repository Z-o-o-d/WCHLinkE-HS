#include "DAP_config.h"
#include "DAP.h"
#include "probe_log.h"

void dap_reset(void)
{
    dtm_off();
    DAP_Setup();
    set_clock(DAP_DEFAULT_SWJ_CLOCK);
}

// DAP_ProcessCommand has no size parameters. Validate variable-size frames
// before starting any clocks or writing a response to the USB DMA buffer.
static bool valid(const uint8_t *p, unsigned n, unsigned cap)
{
    unsigned pos, used, count;
    switch (p[0]) {
    case 0: case 2: case 0x13: return n >= 2;
    case 1: case 9: return n >= 3;
    case 3: case 0x0a: return true;
    case 4: case 8: return n >= 6;
    case 5:
        if (n < 3 || !DAP_Data.debug_port) return false;
        pos = 3; used = 3;
        for (unsigned i = 0; i < p[2]; i++) {
            if (pos >= n) return false;
            unsigned req = p[pos++];
            if (!(req & DAP_TRANSFER_RnW) || (req & DAP_TRANSFER_MATCH_VALUE)) pos += 4;
            if (req & DAP_TRANSFER_RnW) used += 4;
            if (req & DAP_TRANSFER_TIMESTAMP) used += 4;
        }
        return pos <= n && used <= cap;
    case 6:
        if (n < 5 || !DAP_Data.debug_port) return false;
        count = p[2] | (p[3]<<8);
        return (p[4] & DAP_TRANSFER_RnW) ? 4+count*4 <= cap : 5+count*4 <= n;
    case 0x10: return n >= 7;
    case 0x11: return n >= 5;
    case 0x12: return n >= 2 && 2u + ((p[1] ? p[1] : 256u)+7)/8 <= n;
    case 0x14: case 0x1d:
        if (n < 2 || !p[1] || DAP_Data.debug_port != (p[0] == 0x14 ? 2 : 1)) return false;
        pos = used = 2;
        for (unsigned i = 0; i < p[1]; ++i) {
            if (pos >= n) return false;
            unsigned flags = p[pos++], bytes = (((flags-1)&63)>>3)+1;
            if (flags & 128) used += bytes;
            if (p[0] == 0x14 || !(flags & 128)) pos += bytes;
        }
        return pos <= n && used <= cap;
    case 0x15:
        if (n < 2 || !p[1] || p[1] > DAP_JTAG_DEV_CNT || n < 2u+p[1]) return false;
        for (unsigned i = 0; i < p[1]; i++)
            if (p[2+i] < 2 || p[2+i] > 32) return false;
        return true;
    case 0x16: return n >= 2 && DAP_Data.debug_port == 2 && p[1] < DAP_Data.jtag_dev.count;
    default: return false;
    }
}

// The generic CMSIS JTAG-DP paths remain available for ARM. OpenOCD's raw
// scans use SPI2 for complete bytes and GPIO for the final 1..7 bits.
static unsigned scan(const uint8_t *p, uint8_t *out)
{
    unsigned pos = 2, used = 2;
    out[0] = 0x14; out[1] = 0;
    for (unsigned i = 0; i < p[1]; ++i) {
        unsigned flags = p[pos++];
        unsigned bits = ((flags-1)&63)+1;
        while (bits) {
            unsigned count = bits > 8 ? 8 : bits;
            uint8_t data = (dtm_active() ? dtm_shift : shift)(count, flags & 64, p[pos++]);
            if (flags & 128) out[used++] = data;
            bits -= count;
        }
    }
    return used;
}

unsigned dap(const uint8_t *p, unsigned n, uint8_t *out, unsigned cap)
{
    if (!n || n > cap || cap < 64) return 0;
    // Read-only DAP vendor command for checking the full UID on the bench.
    if (p[0] == 0x80) {
        out[0] = 0x80;
        memcpy(out + 1, probe_uid, sizeof(probe_uid));
        return 1 + sizeof(probe_uid);
    }
    // SWJ sequences and vendor protocols can change GPIO direction without
    // a preceding Connect. Gate them here, before any pin or SPI operation.
    if (debug_high_z() && p[0] != 0 && p[0] != 1 && p[0] != 3) {
        out[0] = p[0];
        out[1] = p[0] == 2 ? 0 : 0xff; // DAP_Connect: no port selected
        return 2;
    }
    if (p[0] == 0x81) return sdi_cmd(p,n,out);
    if (p[0] == 2 || p[0] == 3) dtm_off();
    if (!valid(p,n,cap)) { out[0] = 0xff; return 1; }
    if (p[0] == 0x14) return scan(p,out);
    if (p[0] == 0x11) {
        uint32_t hz;
        memcpy(&hz,p+1,4);
        if (hz < 10000 || hz > 100000000) { out[0]=0x11; out[1]=0xff; return 2; }
        set_clock(hz);
    }
    unsigned len = DAP_ProcessCommand(p,out) & 0xffff;
    if (p[0] == 2 || p[0] == 3) probe_log(LOG_DAP,p[0],out[1]);
    if (p[0] == 0 && p[1] == 0xff) { out[2] = cap; out[3] = cap >> 8; }
    if (p[0] == 0 && p[1] == 0xf0) out[2] &= ~0x10; // no queued commands
    return len;
}
