#pragma once
#include <string.h>
#include "probe.h"
#ifdef LINKW
#include "ch32v20x.h"
#define CPU_CLOCK 96000000u
#define DAP_PACKET_SIZE 64
#else
#include "ch32v30x.h"

#define CPU_CLOCK 120000000u
#define DAP_PACKET_SIZE 512
#endif
#define DAP_UART_USB_COM_PORT 1
#define IO_PORT_WRITE_CYCLES 2u
#define DELAY_SLOW_CYCLES 2u
#define DAP_DEFAULT_PORT 1
#define DAP_DEFAULT_SWJ_CLOCK 1000000u
#define DAP_SWD 1
#define DAP_JTAG 1
#define DAP_JTAG_DEV_CNT 8
#define DAP_PACKET_COUNT 1
#define DAP_UART 0
#define SWO_UART 0
#define SWO_MANCHESTER 0
#define SWO_STREAM 0
#define TIMESTAMP_CLOCK 0
#define TIMESTAMP_GET() 0
#define DAP_SETUP() port_enable(false)
#define PORT_OFF() port_enable(false)
#define PORT_JTAG_SETUP() port_enable(true)
#define PORT_SWD_SETUP() port_swd()
#define LED_CONNECTED_OUT(x) led((x)&1)
#define LED_RUNNING_OUT(x) ((void)(x))
#ifdef LINKW
#define PIN_SWCLK_TCK_SET() (GPIOA->BSHR=1u<<5)
#define PIN_SWCLK_TCK_CLR() (GPIOA->BCR=1u<<5)
#define PIN_SWCLK_TCK_IN() ((GPIOA->INDR>>5)&1)
#define PIN_SWDIO_TMS_IN() ((GPIOA->INDR>>11)&1)
#define PIN_SWDIO_TMS_SET() (GPIOA->BSHR=1u<<11)
#define PIN_SWDIO_TMS_CLR() (GPIOA->BCR=1u<<11)
#define PIN_SWDIO_IN() PIN_SWDIO_TMS_IN()
#define PIN_SWDIO_OUT(x) (GPIOA->BSHR=((x)&1)?(1u<<11):(1u<<27))
#define PIN_SWDIO_OUT_ENABLE() (GPIOA->CFGHR=(GPIOA->CFGHR&~(15u<<12))|(3u<<12))
#define PIN_SWDIO_OUT_DISABLE() (GPIOA->CFGHR=(GPIOA->CFGHR&~(15u<<12))|(4u<<12))
#define PIN_TDI_IN() ((GPIOA->INDR>>7)&1)
#define PIN_TDI_OUT(x) (GPIOA->BSHR=((x)&1)?(1u<<7):(1u<<23))
#define PIN_TDO_IN() ((GPIOA->INDR>>6)&1)
#else
#define PIN_SWCLK_TCK_SET() (GPIOB->BSHR = 1u << 13)
#define PIN_SWCLK_TCK_CLR() (GPIOB->BCR = 1u << 13)
#define PIN_SWCLK_TCK_IN() ((GPIOB->INDR >> 13) & 1)
#define PIN_SWDIO_TMS_IN() ((GPIOA->INDR >> 13) & 1)
#define PIN_SWDIO_TMS_SET() (GPIOA->BSHR = 1u << 13)
#define PIN_SWDIO_TMS_CLR() (GPIOA->BCR = 1u << 13)
#define PIN_SWDIO_IN() PIN_SWDIO_TMS_IN()
#define PIN_SWDIO_OUT(x) (GPIOA->BSHR = ((x)&1) ? (1u<<13) : (1u<<29))
#define PIN_SWDIO_OUT_ENABLE() (GPIOA->CFGHR = (GPIOA->CFGHR & ~(15u<<20)) | (3u<<20))
#define PIN_SWDIO_OUT_DISABLE() (GPIOA->CFGHR = (GPIOA->CFGHR & ~(15u<<20)) | (4u<<20))
#define PIN_TDI_IN() ((GPIOB->INDR >> 15) & 1)
#define PIN_TDI_OUT(x) (GPIOB->BSHR = ((x)&1) ? (1u<<15) : (1u<<31))
#define PIN_TDO_IN() ((GPIOB->INDR >> 14) & 1)
#endif
#define PIN_nRESET_IN() reset_level(1)
#define PIN_nRESET_OUT(x) routed_reset(1,(x)&1)
#define PIN_nTRST_IN() reset_level(2)
#define PIN_nTRST_OUT(x) routed_reset(2,(x)&1)
#define RESET_TARGET() reset_target()
static inline uint8_t dap_string(char *dst,const char *src) {
    unsigned n = strlen(src)+1;
    memcpy(dst,src,n);
    return n;
}
#define DAP_GetVendorString(p) dap_string(p,VENDOR)
#define DAP_GetProductString(p) dap_string(p,PRODUCT)
#define DAP_GetSerNumString(p) dap_string(p,serial)
#define DAP_GetProductFirmwareVersionString(p) dap_string(p,LINKE_VERSION)
#define DAP_GetTargetDeviceVendorString(p) 0
#define DAP_GetTargetDeviceNameString(p) 0
#define DAP_GetTargetBoardVendorString(p) 0
#define DAP_GetTargetBoardNameString(p) 0
