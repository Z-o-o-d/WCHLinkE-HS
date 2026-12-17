#include "../src/channels.h"
#include <assert.h>
#include <stdio.h>

static unsigned calls,resets;
void dap_reset(void){resets++;}
unsigned dap(const uint8_t *p,unsigned n,uint8_t *out,unsigned cap)
{
    assert(n && cap==64);
    calls++;
    out[0]=p[0];
    out[1]=p[0]==2?p[1]:0;
    return 2;
}

static uint8_t request(enum dap_channel source,uint8_t cmd)
{
    uint8_t p[]={cmd,2},out[64];
    unsigned len=channel_dap(source,p,sizeof(p),out);
    assert(len>=2 && out[0]==cmd);
    return out[1];
}

int main(void)
{
    for(int i=0;i<2;i++){
        enum dap_channel a=i?CHANNEL_USB:CHANNEL_BLE,b=i?CHANNEL_BLE:CHANNEL_USB;
        assert(request(a,2)==2);
        unsigned before=calls,closed=resets;
        assert(request(b,0)==0 && request(b,0x80)==0);
        assert(request(b,2)==0 && request(b,0x81)==0xff);
        assert(request(b,0x14)==0xff && request(b,3)==0);
        channel_close(b);
        assert(calls==before+2 && resets==closed);
        assert(request(a,0x14)==0 && request(a,3)==0);
        assert(request(b,0x81)==0 && request(a,2)==0);
        channel_close(b);
        assert(resets==closed+1 && request(a,2)==2);
        channel_close(a);
    }
    puts("PASS: USB and BLE coexist, both orders, loser cleanup, SDI and owner loss");
}
