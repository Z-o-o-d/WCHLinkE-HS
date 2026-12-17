#pragma once
#include <stdbool.h>
#include <stdint.h>
#include <string.h>

// One in-flight DAP request per encrypted connection. No retry can move a
// completed transaction back to ready. Reset this state when ownership changes.
typedef struct {
    uint8_t request[64];
    uint16_t seq,request_crc;
    unsigned got,want,cached,size,sent;
    bool ready;
} dap_frames_t;

static uint16_t crc16(const uint8_t *p,unsigned len)
{
    uint16_t crc=0xffff;
    while(len--){
        crc^=(uint16_t)*p++<<8;
        for(unsigned i=0;i<8;i++)crc=(crc<<1)^((crc&0x8000)?0x1021:0);
    }
    return crc;
}

static bool accept_frame(dap_frames_t *s,const uint8_t *v,unsigned n)
{
    if(n<4 || n>20)return false;
    uint16_t tag=v[0]|(v[1]<<8);
    if(!tag)return false;
    if(n==4){
        // A replay request contains the original transaction and request CRC.
        if(tag!=s->seq || !s->cached || (v[2]|(v[3]<<8))!=s->request_crc)return false;
        s->size=s->cached;s->sent=0;
        return true;
    }
    const unsigned offset=v[2],total=v[3],end=offset+n-4;
    if(total>64 || end>total)return false;
    if(tag==s->seq){
        if(total!=s->want)return false;
        // The peer may have missed the write ACK. Only ACK identical bytes.
        if(end<=s->got)return memcmp(s->request+offset,v+4,n-4)==0;
        if(offset!=s->got || s->ready || s->cached)return false;
    }else{
        if(offset || s->ready || s->size || (s->got&&!s->cached))return false;
        s->seq=tag;s->want=total;s->got=s->cached=0;
    }
    memcpy(s->request+offset,v+4,n-4);
    s->got=end;s->ready=end==total;
    return true;
}

static void complete_frame(dap_frames_t *s,unsigned size)
{
    s->request_crc=crc16(s->request,s->want);
    s->ready=false;
    s->sent=0;s->size=s->cached=size;
}
