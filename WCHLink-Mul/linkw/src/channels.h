#pragma once
#include <stdint.h>

// Enumeration, CDC, logs, BLE notifications and the TCP listener never own the
// target. Only the DAP session using the shared JP1 signals needs exclusivity.
enum dap_channel { CHANNEL_NONE, CHANNEL_USB, CHANNEL_BLE };
void channel_close(enum dap_channel source);
unsigned channel_dap(enum dap_channel source,const uint8_t *p,unsigned n,uint8_t *out);
