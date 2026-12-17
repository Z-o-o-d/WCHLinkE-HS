#pragma once
#include <stdint.h>
#include <stdbool.h>

// t in milliseconds. Only a configured data link counts as USB.
static inline bool green_level(uint32_t t, bool usb, bool ble, uint8_t tcp, uint32_t age)
{
    if(!ble) return usb && (t%2000)<1000;
    if(age>=3000) tcp=0;
    if(tcp==2) return true;
    unsigned slot=t%1000;
    return slot<100 || (tcp==1 && slot>=200 && slot<300);
}

static inline bool blue_level(uint32_t age, uint32_t phase, uint8_t flashes, bool debug)
{
    if(!flashes || age>=1000) return debug;
    unsigned slot=(phase%1000)/100;
    return slot<2u*flashes && !(slot&1);
}
