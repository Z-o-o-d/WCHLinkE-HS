// LinkW application startup. The factory IAP loads one ordinary executable.
// Raw LZMA1, lc=0, lp=1, pb=1. The previous flash pages are the dictionary.
// This runs before C initialization, so all state is local and all code here
// (including the vendor page routines) is linked into the lower application.
#include <stdint.h>
#include <stdbool.h>
#include <stddef.h>
#ifndef EXPAND_TEST
#include "ch32v20x.h"
#include "ch32v20x_flash.h"
#define DEST ((const volatile uint8_t *)0x08020000u)
#else
#include <string.h>
static uint8_t test_flash[320*1024];
#define DEST test_flash
static unsigned writes, fail_at;
#endif
#define MAX_OUTPUT (320u*1024u)
#define PAGE 256u

typedef struct {
    uint32_t magic, compressed, length, crc, packed_crc, check;
    uint8_t data[];
} Image;

static uint32_t crc32(const volatile uint8_t *p, unsigned n)
{
    uint32_t v=~0u;
    while(n--){
        v^=*p++;
        for(unsigned i=0;i<8;i++)v=(v>>1)^((0u-(v&1))&0xedb88320u);
    }
    return ~v;
}

typedef uint16_t Prob;
typedef struct {
    Prob choice[2], low[2][8], mid[2][8], high[256];
} Length;
typedef struct {
    Prob match[12][2], rep[12], g0[12], g1[12], g2[12], shortrep[12][2];
    Prob slot[4][64], special[115], align[16], literal[2][768];
    Length len[2];
} Model;
typedef struct {
    uint32_t range, code;
    const uint8_t *p,*end;
    bool bad;
} Stream;

static void normalize(Stream *s)
{
    if(s->range < (1u<<24)){
        if(s->p==s->end){s->bad=true;return;}
        s->range<<=8;
        s->code=(s->code<<8)|*s->p++;
    }
}
static unsigned bit(Stream *s,Prob *p)
{
    normalize(s);
    unsigned bound=(s->range>>11)*(*p);
    if(s->code<bound){
        s->range=bound; *p+=(2048-*p)>>5;
        return 0;
    }
    s->range-=bound; s->code-=bound; *p-=*p>>5;
    return 1;
}
static unsigned tree(Stream *s,Prob *p,unsigned n)
{
    unsigned x=1;
    while(x<n)x=2*x+bit(s,p+x);
    return x-n;
}
static unsigned reverse(Stream *s,Prob *p,unsigned n)
{
    unsigned x=1,v=0;
    for(unsigned i=0;i<n;i++){
        unsigned b=bit(s,p+x);
        x=2*x+b;
        v|=b<<i;
    }
    return v;
}

static bool commit(unsigned offset,uint32_t *words)
{
    const uint8_t *page=(const uint8_t *)words;
    for(unsigned j=0;j<PAGE;j++){
        if(DEST[offset+j]==page[j])continue;
#ifdef EXPAND_TEST
        if(++writes==fail_at)return false;
        memcpy(DEST+offset,page,PAGE);
#else
        uint32_t addr=(uint32_t)DEST+offset;
        FLASH_Unlock_Fast();
        FLASH_ErasePage_Fast(addr);
        FLASH_ProgramPage_Fast(addr,words);
        FLASH_Lock_Fast();
        FLASH_Lock();
#endif
        for(unsigned k=0;k<PAGE;k++)if(DEST[offset+k]!=page[k])return false;
        break;
    }
    return true;
}
static uint8_t prior(const uint8_t *page,unsigned pos,unsigned distance)
{
    unsigned i=pos-distance;
    return i<(pos&~255u)?DEST[i]:page[i&255];
}
static bool expand(const Image *im,unsigned available)
{
    if(available<sizeof(Image) || im->magic!=0x315a574c || im->compressed<5 ||
       im->compressed>available-sizeof(Image) || !im->length || im->length>MAX_OUTPUT ||
       (im->length&255) || crc32((const uint8_t *)im,20)!=im->check)return false;
    if(crc32(DEST,im->length)==im->crc)return true;
    if(im->data[0] || crc32(im->data,im->compressed)!=im->packed_crc)return false;

    Stream stream={~0u,0,im->data+1,im->data+im->compressed,false};
    Stream *s=&stream;
    for(int i=0;i<4;i++)s->code=(s->code<<8)|*s->p++;
    Model m;
    for(unsigned i=0;i<sizeof(m)/sizeof(Prob);i++)((Prob *)(void *)&m)[i]=1024;
    unsigned state=0,pos=0;
    volatile unsigned rep[4];
    for(unsigned i=0;i<4;i++)rep[i]=1;
    uint32_t words[64];
    uint8_t *page=(uint8_t *)words;
    while(pos<im->length){
        unsigned ps=pos&1,n=1,x=1;
        bool match=bit(s,&m.match[state][ps]);
        if(!match){
            Prob *lit=m.literal[ps];
            if(state>=7){
                unsigned hint=prior(page,pos,rep[0]);
                while(x<256){
                    unsigned b=(hint>>7)&1;
                    hint<<=1;
                    unsigned next=bit(s,lit+256+256*b+x);
                    x=2*x+next;
                    if(b!=next)break;
                }
            }
            while(x<256)x=2*x+bit(s,lit+x);
            state=state<4?0:state<10?state-3:state-6;
        }else{
            unsigned repeat=bit(s,&m.rep[state]);
            bool single=false;
            if(repeat){
                if(!bit(s,&m.g0[state])){
                    single=!bit(s,&m.shortrep[state][ps]);
                }else{
                    unsigned j=!bit(s,&m.g1[state])?1:2+bit(s,&m.g2[state]);
                    unsigned d=rep[j];
                    for(;j;j--)rep[j]=rep[j-1];
                    rep[0]=d;
                }
            }
            if(!single){
                Length *l=&m.len[repeat];
                n=!bit(s,l->choice)?2+tree(s,l->low[ps],8):
                  !bit(s,l->choice+1)?10+tree(s,l->mid[ps],8):18+tree(s,l->high,256);
            }
            if(!repeat){
                unsigned slot=tree(s,m.slot[n<5?n-2:3],64),d=slot;
                if(slot>=4){
                    unsigned k=(slot>>1)-1;
                    d=(2u+(slot&1))<<k;
                    if(slot<14)d+=reverse(s,m.special+(d-slot),k);
                    else{
                        unsigned v=0;
                        for(unsigned i=4;i<k;i++){
                            normalize(s);
                            s->range>>=1;
                            unsigned b=s->code>=s->range;
                            if(b)s->code-=s->range;
                            v=2*v+b;
                        }
                        d+=(v<<4)+reverse(s,m.align,4);
                    }
                }
                rep[3]=rep[2];rep[2]=rep[1];rep[1]=rep[0];rep[0]=d+1;
            }
            state=state<7?(single?9:repeat?8:7):(repeat?11:10);
            if(!rep[0] || rep[0]>pos)return false;
        }
        if(s->bad || n>im->length-pos)return false;
        while(n--){
            page[pos&255]=match?prior(page,pos,rep[0]):(uint8_t)x;
            if(!(++pos&255) && !commit(pos-PAGE,words))return false;
        }
    }
    return crc32(DEST,im->length)==im->crc;
}

#ifndef EXPAND_TEST
// LinkW uses the final 256-byte user page for the factory boot selection.
// Only update the APP/IAP byte, leaving the RV/ARM and calibration data intact.
bool linkw_request_iap(void)
{
    const uint32_t addr=0x08077f00u;
    const volatile uint32_t *p=(const volatile uint32_t *)addr;
    uint32_t saved[64];
    for(unsigned i=0;i<64;i++)saved[i]=p[i];
    if(saved[2]!=0x48435740u || ((saved[3]>>8)&255)!=0x5a)return false;
    saved[3]=(saved[3]&~0xff00u)|0xa500u;
    FLASH_Unlock_Fast();
    FLASH_ErasePage_Fast(addr);
    FLASH_ProgramPage_Fast(addr,saved);
    FLASH_Lock_Fast();
    FLASH_Lock();
    for(unsigned i=0;i<64;i++)if(saved[i]!=p[i])return false;
    return true;
}

// ModeS (PA4) is separate from the ROM ISP's BOOT0 button.
// Poll before the extended image is needed so a failed expansion is recoverable.
static bool recovery_held(void)
{
    RCC->APB2PCENR|=RCC_APB2Periph_GPIOA;
    GPIOA->BSHR=1u<<4;
    GPIOA->CFGLR=(GPIOA->CFGLR&~(15u<<16))|(8u<<16);
    for(volatile unsigned i=0;i<2000;i++){}
    for(unsigned i=0;i<200000;i++)if(GPIOA->INDR&(1u<<4))return false;
    return true;
}
extern const Image packed_image;
void expand_app(void)
{
    if(recovery_held() && linkw_request_iap()){
        NVIC_SystemReset();
        for(;;){}
    }
    if(!expand(&packed_image,0x1e000u-(uintptr_t)&packed_image))for(;;){}
    __asm__ volatile(".word 0x0000100f" ::: "memory"); // fence.i
}
#endif
