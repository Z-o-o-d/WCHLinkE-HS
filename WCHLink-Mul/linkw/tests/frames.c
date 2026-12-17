#include "../src/frames.h"
#include <assert.h>
#include <stdio.h>
int main(void)
{
    dap_frames_t s={0};
    assert(crc16((const uint8_t*)"123456789",9)==0x29b1);
    unsigned executions=0;
    for(unsigned len=1;len<=64;len++){
        uint8_t packet[20]={(uint8_t)len,0,0,(uint8_t)len};
        for(unsigned i=0;i<len;i+=16){
            packet[2]=i;
            unsigned n=len-i<16?len-i:16;
            for(unsigned k=0;k<n;k++)packet[k+4]=k+i;
            assert(accept_frame(&s,packet,n+4));
            assert(accept_frame(&s,packet,n+4));
            packet[4]^=1;
            assert(!accept_frame(&s,packet,n+4));
            packet[4]^=1;
            if(s.ready){executions++;complete_frame(&s,len);}
            assert(accept_frame(&s,packet,n+4)&&!s.ready);
        }
        assert(executions==len);
        s.sent=s.size=0;
        uint8_t replay[4]={(uint8_t)len,0,(uint8_t)s.request_crc,(uint8_t)(s.request_crc>>8)};
        for(int i=0;i<2;i++){
            assert(accept_frame(&s,replay,4)&&!s.ready&&s.size==len&&s.sent==0);
            s.size=s.sent=0;
        }
        replay[2]^=1;assert(!accept_frame(&s,replay,4));
        replay[0]++;assert(!accept_frame(&s,replay,4));
    }
    puts("PASS 64 lengths, duplicate ACK, two cached replays, CRC and sequence guards");
}
