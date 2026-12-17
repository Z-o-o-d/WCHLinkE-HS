#include "../src/lights.h"
#include <assert.h>
#include <stdio.h>

int main(void)
{
    for(unsigned ms=0; ms<4000; ms++){
        assert(!green_level(ms,false,false,2,0));
        assert(green_level(ms,true,false,0,0)==(ms%2000<1000));
        for(unsigned mode=0;mode<3;mode++)
            assert(green_level(ms,true,true,mode,0)==green_level(ms,false,true,mode,0));
        assert(green_level(ms,false,true,0,0)==(ms%1000<100));
        assert(green_level(ms,false,true,1,0)==(ms%1000<100||(ms%1000>=200&&ms%1000<300)));
        assert(green_level(ms,false,true,2,0));
        assert(green_level(ms,false,true,2,3000)==(ms%1000<100));
        for(unsigned n=1;n<=3;n++){
            unsigned step=(ms/100)%10;
            assert(blue_level(100,ms,n,false)==(step<2*n && step%2==0));
            assert(blue_level(1000,ms,n,true));
            assert(!blue_level(1000,ms,n,false));
        }
    }
    puts("PASS: LinkW green USB/BLE/TCP and blue locator timeout");
}
