#include "channels.h"
#include "probe.h"

// USB DAP and radio DAP execute serially in the main loop. During enumeration
// the USB interrupt may only close the USB side, never the wireless session.
static volatile enum dap_channel owner;

void channel_close(enum dap_channel source)
{
    if(owner!=source)return;
    owner=CHANNEL_NONE;
    dap_reset();
}

unsigned channel_dap(enum dap_channel source,const uint8_t *p,unsigned n,uint8_t *out)
{
    if(!n||n>64)return 0;
    uint8_t cmd=p[0];
    if(owner!=CHANNEL_NONE && owner!=source && cmd!=0 && cmd!=0x80){
        // DAP_Connect reports no available port. Ignore the losing client's
        // cleanup packets, especially DAP_Disconnect and HostStatus.
        out[0]=cmd;
        out[1]=(cmd==1 || cmd==2 || cmd==3)?0:0xff;
        if(cmd==5 || cmd==6){
            out[1]=out[2]=0;
            out[cmd==5?2:3]=8; // DAP_TRANSFER_ERROR, zero transfers
            return cmd==5?3:4;
        }
        return 2;
    }
    unsigned len=dap(p,n,out,64);
    if(len>=2 && out[0]==cmd){
        if((cmd==2 && (out[1]==1 || out[1]==2)) || (cmd==0x81 && !out[1]))owner=source;
        if(cmd==3 && !out[1])owner=CHANNEL_NONE;
    }
    return len;
}
