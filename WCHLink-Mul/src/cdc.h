#pragma once
#include <stdbool.h>
#include <stdint.h>
void cdc_reset(unsigned packet);
void cdc_set_high_z(bool high_z);
void cdc_service(void);
void cdc_receive(unsigned count);
void cdc_sent(void);
bool cdc_configure(const uint8_t *data);
extern uint8_t coding[7];
