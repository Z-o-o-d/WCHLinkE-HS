// Host-side register model for LinkW CDC. No real USB device needed.
#include <assert.h>
#include <stdint.h>
#include <stdio.h>
#define LINKW
#define __CH32V20x_H
static struct { uint32_t UEP3_DMA,UEP4_DMA,UEP3_TX_CTRL,UEP4_TX_CTRL,UEP4_RX_CTRL,UEP4_TX_LEN; } usb;
static struct { uint32_t CTLR1,CTLR2,CTLR3,BRR,DATAR; } uart;
static struct { uint32_t APB1PRSTR,AHBPCENR,APB1PCENR; } clocks;
static struct { uint32_t CFGLR; } gpio;
static struct { uint32_t CFGR,CNTR,MADDR,PADDR; } tx,rx;
#define RCC (&clocks)
#define RCC_APB1Periph_USART2 1
#define RCC_AHBPeriph_DMA1 1
#define USART2 (&uart)
#define USBFSD (&usb)
#define GPIOA (&gpio)
#define DMA1_Channel6 (&rx)
#define DMA1_Channel7 (&tx)
#include "../../src/cdc.c"

int main(void)
{
    gpio.CFGLR=0xabcdef12;
    cdc_reset(0);
    assert(gpio.CFGLR==0xabcd4412 && !uart.CTLR1);
    cdc_reset(64);
    assert(gpio.CFGLR==0xabcd4b12 && in-out==64);
    unsigned rates[]={1200,9600,115200,230400,460800,921600,1000000,1500000,2000000,3000000};
    for(unsigned i=0;i<sizeof(rates)/sizeof(*rates);i++){
        unsigned baud=rates[i];
        uint8_t frame[]={baud,baud>>8,baud>>16,baud>>24,0,0,8};
        assert(cdc_configure(frame));
        assert(uart.BRR==(48000000u+baud/2)/baud);
        assert(uart.CTLR1==0x200c && uart.CTLR3==0xc0);
        for(unsigned j=0;j<64;j++)out[j]=j+i;
        cdc_receive(64);
        assert(tx.CNTR==64 && writing && (usb.UEP4_RX_CTRL&NAK));
        for(unsigned j=0;j<64;j++)ring[(head+j)%RING]=out[j];
        rx.CNTR=RING-((head+64)%RING);
        tx.CNTR=0;
        cdc_service();
        assert(!writing && !(usb.UEP4_RX_CTRL&NAK));
        assert(sending && usb.UEP4_TX_LEN==63 && !memcmp(out,in,63));
        cdc_sent();
        cdc_service();
        assert(usb.UEP4_TX_LEN==1 && in[0]==out[63]);
        cdc_sent();
        cdc_receive(8);
        cdc_set_high_z(true);
        assert(gpio.CFGLR==0xabcd4412 && !uart.CTLR1 && !tx.CFGR && !rx.CFGR);
        cdc_receive(8);
        assert(!writing && !sending);
        cdc_set_high_z(false);
        assert(gpio.CFGLR==0xabcd4b12 && uart.BRR==(48000000u+baud/2)/baud);
        head=RING-3;
    }
    puts("PASS LinkW CDC: 10 rates, EP4 IN/OUT, wraparound, high impedance");
}
