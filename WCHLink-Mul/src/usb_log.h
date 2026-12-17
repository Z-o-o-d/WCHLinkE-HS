// Included once by the active USB backend. These macros use its register names.
#include "probe_log.h"
static const uint8_t log_report[]={
    0x06,0x32,0xff,0x09,1,0xa1,1,0x15,0,0x26,255,0,0x75,8,0x95,8,
    0x09,2,0x81,2,0x09,3,0xb1,2,0xc0
};
#define LOG_DESCRIPTOR(name) \
    9,4,4,0,1,3,0,0,name, 9,0x21,0x11,1,0,1,0x22,sizeof(log_report),0, 7,5,0x85,3,8,0,4

typedef struct {uint8_t magic,seq,event,detail;uint32_t value;} LogFrame;
_Static_assert(sizeof(LogFrame)==8,"HID log report size");
static LogFrame log_queue[32],log_tx DMA,log_status;
static uint8_t log_head,log_tail,log_idle;

// Never wait for the host. Drop the oldest record on overflow. Sequence numbers
// let readers identify gaps. USB control handling and TMOS share the main loop
// once the configuration is active.
void probe_log(unsigned event,unsigned detail,uint32_t value)
{
    static uint8_t seq;
    LogFrame item={0x4c,++seq,event,detail,value};
    if(event==LOG_USB || event==LOG_BOND_MODE)log_status=item;
    log_queue[log_head]=item;
    log_head=(log_head+1)&31;
    if(log_head==log_tail)log_tail=(log_tail+1)&31;
}
static void log_poll(void)
{
    if(log_head==log_tail || (U->UEP5_TX_CTRL&3)!=NAK)return;
    log_tx=log_queue[log_tail];
    log_tail=(log_tail+1)&31;
    U->UEP5_TX_LEN=sizeof(log_tx);
    U->UEP5_TX_CTRL&=DATA1;
}
static void log_sent(void)
{
    U->UEP5_TX_CTRL=((U->UEP5_TX_CTRL^DATA1)&DATA1)|NAK;
}
