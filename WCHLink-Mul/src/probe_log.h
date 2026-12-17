#pragma once
#include <stdint.h>

// MI_04 is read-only. Its input and feature reports contain only event metadata.
// No report ID on the wire. The Windows HID API prepends a zero byte.
enum {
    LOG_USB=1, LOG_DAP, LOG_CONFIG, LOG_BAUD, LOG_LOCATOR,
    LOG_BLE_CONNECT=16, LOG_BLE_CLOSE, LOG_PAIR, LOG_BOND_MODE, LOG_SECURITY, LOG_TCP, LOG_PAIR_UI
};
void probe_log(unsigned event, unsigned detail, uint32_t value);
