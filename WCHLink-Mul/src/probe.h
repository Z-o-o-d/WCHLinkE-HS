#pragma once
#include <stdint.h>
#include <stdbool.h>
#ifdef LINKW
#define PRODUCT "LinkW-BLE CMSIS-DAP"
#else
#define PRODUCT "LinkE-HS CMSIS-DAP"
#endif
#define VENDOR "LinkE-HS"
#include "firmware_version.h"
extern char serial[11];
extern uint32_t probe_uid[3];
void board_init(void);
void port_enable(bool enable);
bool debug_high_z(void);
enum rst_output { RST_OPEN_DRAIN, RST_PUSH_PULL, RST_PULL_UP, RST_FLOAT };
void rst_mode(enum rst_output output, bool low);
void led(bool on);
bool led_locate(uint8_t flashes);
void led_service(void);
void delay_us(unsigned us);
void set_clock(uint32_t hz);
uint8_t shift(unsigned bits, bool tms, uint8_t tdi);
void power_set(unsigned rails);
unsigned power_get(void);
unsigned dap(const uint8_t *request, unsigned length, uint8_t *response, unsigned capacity);
void dap_reset(void);
void port_swd(void);
void control_init(void);
bool control_request(const uint8_t *p);
void report_state(uint8_t *dst, bool hs);
void rst_drive(bool low);
void routed_reset(unsigned source, bool high);
bool reset_level(unsigned source);
bool reset_target(void);
void finish_control(void);
unsigned sdi_cmd(const uint8_t *p, unsigned n, uint8_t *out);
bool dtm_begin(void);
bool dtm_active(void);
void dtm_off(void);
void rvswd_start(void);
bool rvswd_frame(uint8_t reg,bool write,uint32_t *data);
bool sdi_frame(uint8_t reg,bool write,uint32_t *data);
uint8_t dtm_shift(unsigned bits,bool tms,uint8_t tdi);
