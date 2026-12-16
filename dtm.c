#include "DAP_config.h"
#include "DAP.h"

// One RISC-V Debug Transport Module behind CMSIS-DAP JTAG. Only enabled
// by an explicit vendor request. Normal scan sequences still use SPI2.
enum state { TAP_RESET, IDLE, DR_SEL, DR_CAP, DR_SHIFT, DR_EXIT1, DR_PAUSE,
             DR_EXIT2, DR_UPDATE, IR_SEL, IR_CAP, IR_SHIFT, IR_EXIT1,
             IR_PAUSE, IR_EXIT2, IR_UPDATE };
static const uint8_t next[16][2] = {
    {IDLE,TAP_RESET},{IDLE,DR_SEL},{DR_CAP,IR_SEL},{DR_SHIFT,DR_EXIT1},
    {DR_SHIFT,DR_EXIT1},{DR_PAUSE,DR_UPDATE},{DR_PAUSE,DR_EXIT2},
    {DR_SHIFT,DR_UPDATE},{IDLE,DR_SEL},{IR_CAP,TAP_RESET},{IR_SHIFT,IR_EXIT1},
    {IR_SHIFT,IR_EXIT1},{IR_PAUSE,IR_UPDATE},{IR_PAUSE,IR_EXIT2},
    {IR_SHIFT,IR_UPDATE},{IDLE,DR_SEL}
};
static enum state state;
static uint8_t ir, width;
static uint64_t sr, reply;
static bool enabled, error;
static uint32_t idcode;

bool dtm_active(void) { return enabled; }
void dtm_off(void) { enabled=false; }
bool dtm_begin(void)
{
    uint32_t status=0, check=0;
    enabled = false;
    if (!sdi_frame(0x11,false,&status) || (status&15)!=2 ||
        !sdi_frame(0x11,false,&check) || check!=status ||
        !sdi_frame(0x7c,false,&idcode) || !(idcode&1) || idcode==0xffffffff) return false;
    state=TAP_RESET;
    ir=1;
    reply=0;
    error=false;
    DAP_Data.debug_port=2;
    enabled=true;
    return true;
}
static void capture(void)
{
    width=32;
    switch(ir) {
    case 1: sr=idcode; break;
    case 0x10: sr=1 | (7<<4) | (error?2<<10:0); break;
    case 0x11: sr=reply; width=41; break;
    default: sr=0; width=1; break;
    }
}
static void update(void)
{
    if(ir==0x10 && (sr&0x30000)) { error=false; reply=0; }
    if(ir!=0x11 || error) return;
    uint8_t op=sr&3, reg=(uint8_t)(sr>>34);
    if(op==0) return;
    uint32_t value=(uint32_t)(sr>>2);
    error=op==3 || !sdi_frame(reg,op==2,&value);
    reply=((uint64_t)reg<<34) | ((uint64_t)value<<2) | (error?2:0);
}
uint8_t dtm_shift(unsigned bits,bool tms,uint8_t tdi)
{
    uint8_t out=0;
    for(unsigned i=0;i<bits;i++) {
        if(state==DR_SHIFT || state==IR_SHIFT) {
            out|=(sr&1)<<i;
            sr=(sr>>1) | ((uint64_t)((tdi>>i)&1)<<(width-1));
        }
        state=next[state][tms];
        switch(state) {
        case TAP_RESET: ir=1; break;
        case IR_CAP: sr=1; width=5; break;
        case IR_UPDATE: ir=(uint8_t)sr; break;
        case DR_CAP: capture(); break;
        case DR_UPDATE: update(); break;
        default: break;
        }
    }
    return out;
}
