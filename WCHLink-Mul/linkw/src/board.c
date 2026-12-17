#include "linkw.h"
#include "lights.h"
#include "DAP_config.h"

char serial[11],linkw_name[25]="LinkW-BLE ";
uint32_t probe_uid[3];
static const char hex[]="0123456789ABCDEF";
static unsigned half_ticks;
static bool debug;
static uint8_t flashes;
static uint32_t first,renew;
static enum rst_output rst;

uint32_t millis(void)
{
    // TMOS ticks are 625 us. Account for rollover before converting to ms.
    static uint32_t last,ms;
    static unsigned residue;
    uint32_t now=TMOS_GetSystemClock();
    uint32_t ticks=now-last;
    last=now;
    residue+=(ticks&7)*5;
    ms+=(ticks>>3)*5+(residue>>3);
    residue&=7;
    return ms;
}
static void pin(GPIO_TypeDef *g,unsigned i,unsigned mode)
{
    volatile uint32_t *cfg=i<8?&g->CFGLR:&g->CFGHR;
    unsigned pos=4*(i&7);
    *cfg=(*cfg&~(15u<<pos))|(mode<<pos);
}
void led(bool on){debug=on;}
bool led_locate(uint8_t n)
{
    if(n>3)return false;
    uint32_t now=millis();
    if(n!=flashes || now-renew>=1000)first=now;
    renew=now;
    flashes=n;
    return true;
}
void indicators(bool ble,uint8_t tcp,uint32_t age)
{
    uint32_t now=millis();
    if(now-renew>=1000)flashes=0;
    bool blue=blue_level(now-renew,now-first,flashes,debug);
    bool green=green_level(now,usb_online,ble,tcp,age);
    GPIOC->BSHR=(blue?1u<<25:1u<<9)|(green?1u<<23:1u<<7);
}
void power_set(unsigned rails){GPIOA->BSHR=((~rails)&3)|((rails&3)<<16);}
unsigned power_get(void){return (~GPIOA->OUTDR)&3;}
void rst_drive(bool low)
{
    pin(GPIOC,8,4);
    GPIOC->BSHR=(low&&rst!=RST_FLOAT)?1u<<24:1u<<8;
    pin(GPIOC,8,rst==RST_FLOAT?4:rst==RST_PUSH_PULL?3:rst==RST_PULL_UP&&!low?8:7);
}
void rst_mode(enum rst_output output,bool low){rst=output;rst_drive(low);}
void port_enable(bool enable)
{
    bool on=enable&&!debug_high_z();
    if(on)GPIOA->BSHR=(1u<<11)|(1u<<7)|(1u<<21);
    pin(GPIOA,5,on?3:4);pin(GPIOA,6,4);pin(GPIOA,7,on?3:4);
    pin(GPIOA,11,on?3:4);
    led(on);
}
void port_swd(void)
{
    port_enable(false);
    if(debug_high_z())return;
    GPIOA->BSHR=(1u<<5)|(1u<<11);
    pin(GPIOA,5,3);pin(GPIOA,11,3);led(true);
}
static inline void ticks(unsigned n){uint32_t start=SysTick->CNT;while((uint32_t)(SysTick->CNT-start)<n){}}
void delay_us(unsigned n){ticks(n*96);}
// Keep the DAP timing counter running across BLE bond storage callbacks.
void Delay_Init(void){SysTick->CTLR=0;SysTick->CMP=~(uint64_t)0;SysTick->CTLR=5;}
void Delay_Ms(uint32_t ms){while(ms--)ticks(96000);}
void Delay_Us(uint32_t us){delay_us(us);}
void set_clock(uint32_t hz){half_ticks=48000000u/hz;}
uint8_t shift(unsigned count,bool tms,uint8_t tdi)
{
    PIN_SWCLK_TCK_CLR();PIN_SWDIO_OUT(tms);
    uint8_t result=0;
    for(unsigned i=0;i<count;i++){
        PIN_TDI_OUT(tdi>>i);
        ticks(half_ticks);PIN_SWCLK_TCK_SET();
        if(PIN_TDO_IN())result|=1u<<i;
        ticks(half_ticks);PIN_SWCLK_TCK_CLR();
    }
    return result;
}

void board_init(void)
{
    RCC->APB2PCENR|=0x1d;
    AFIO->PCFR1=AFIO_PCFR1_SWJ_CFG_DISABLE;
    for(unsigned i=11;i<=14;i++)pin(GPIOA,i,4);
    power_set(0);pin(GPIOA,0,2);pin(GPIOA,1,2);
    GPIOC->BSHR=(1u<<9)|(1u<<7);
    pin(GPIOC,7,2);pin(GPIOC,9,2);
    rst_mode(RST_FLOAT,false);port_enable(false);
    SysTick->CTLR=0;SysTick->CMP=~(uint64_t)0;SysTick->CTLR=5;
    uint64_t hash=14695981039346656037ULL;
    for(unsigned i=0;i<3;i++)probe_uid[i]=((const volatile uint32_t*)0x1ffff7e8u)[i];
    for(unsigned i=0;i<12;i++)hash=(hash^((const uint8_t*)probe_uid)[i])*1099511628211ULL;
    for(unsigned i=0;i<10;i++)serial[i]=hex[(hash>>(60-4*i))&15];
    uint8_t mac[6];
    FLASH_GetMACAddress(mac);
    for(unsigned i=0;i<6;i++){
        linkw_name[10+2*i]=hex[mac[5-i]>>4];
        linkw_name[11+2*i]=hex[mac[5-i]&15];
    }
    control_init();
    dap_reset();
}
