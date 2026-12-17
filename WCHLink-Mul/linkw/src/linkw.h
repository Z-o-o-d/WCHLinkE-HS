#pragma once
#include "config.h"
#include "HAL.h"
#include "probe.h"
#include <string.h>
extern char linkw_name[25];
extern volatile bool usb_online;
#include "probe_log.h"
void usb_init(void);
void usb_poll(void);
void radio_init(void);
void radio_poll(void);
uint32_t millis(void);
void indicators(bool ble,uint8_t tcp,uint32_t age);
