#include "linkw.h"
#include "channels.h"
#include "cdc.h"
#include "ch32v20x_usb.h"

#define U USBFSD
#define NAK USBFS_UEP_T_RES_NAK
#define STALL USBFS_UEP_T_RES_STALL
#define DATA1 USBFS_UEP_T_TOG
#define DMA __attribute__((aligned(4)))

#include "usb_log.h"
volatile bool usb_online;
static volatile bool interrupt_mode;
static uint8_t ep0[64] DMA,ep1[128] DMA,hid[8] DMA,scratch[160];
static uint8_t address,idle;
static bool feature,line;
static const uint8_t *next;
static unsigned left;

static const uint8_t dev[]={18,1,0,2,0xef,2,1,64,9,0x12,1,0,0,3,1,2,3,1};
static const uint8_t report[]={
    0x06,0x31,0xff,0x09,1,0xa1,1,0x15,0,0x26,255,0,0x75,8,0x95,8,
    0x09,2,0xb1,2,0x09,3,0x81,2,0xc0
};
static const uint8_t cfg[]={
    9,2,148,0,5,1,0,0x80,250,
    9,4,0,0,2,255,0,0,4,
    7,5,1,2,64,0,0, 7,5,0x81,2,64,0,0,
    9,4,1,0,1,3,0,0,2,
    9,0x21,0x11,1,0,1,0x22,sizeof(report),0,
    7,5,0x82,3,8,0,8,
    8,11,2,2,2,2,1,0,
    9,4,2,0,1,2,2,1,0,
    5,0x24,0,0x10,1, 5,0x24,1,0,3, 4,0x24,2,2, 5,0x24,6,2,3,
    7,5,0x83,3,16,0,8,
    9,4,3,0,2,10,0,0,0,
    7,5,4,2,64,0,0, 7,5,0x84,2,64,0,0,
    LOG_DESCRIPTOR(5)
};
_Static_assert(sizeof(cfg)==148,"USB FS configuration");
static const char *const names[]={"LinkW-BLE " LINKE_LABEL,linkw_name,serial,"CMSIS-DAP v2","LinkW-BLE Log"};
static const uint8_t lang[]={4,3,9,4};
static const uint8_t msft[]={18,3,'M',0,'S',0,'F',0,'T',0,'1',0,'0',0,'0',0,0x20,0};
static const uint8_t compat[40]={40,0,0,0,0,1,4,0,1,0,0,0,0,0,0,0,0,1,'W','I','N','U','S','B'};

static unsigned utf(uint8_t *dst,const char *s)
{
    unsigned i=0;
    do{dst[i++]=*s;dst[i++]=0;}while(*s++);
    return i;
}
static void stall(void){U->UEP0_TX_CTRL=U->UEP0_RX_CTRL=DATA1|STALL;}
static void part(unsigned toggle)
{
    unsigned n=left>64?64:left;
    if(n){memcpy(ep0,next,n);left-=n;next+=n;}
    U->UEP0_TX_LEN=n;
    U->UEP0_TX_CTRL=toggle;
    U->UEP0_RX_CTRL=DATA1;
}
static void ports(void)
{
    U->UEP5_TX_CTRL=NAK;
    U->UEP1_RX_CTRL=usb_online?0:NAK;
    U->UEP1_TX_CTRL=U->UEP2_TX_CTRL=NAK;
    cdc_reset(usb_online?64:0);
    channel_close(CHANNEL_USB);
}
static void setup(void)
{
    unsigned req=(ep0[0]<<8)|ep0[1],v=ep0[2]|ep0[3]<<8,i=ep0[4]|ep0[5]<<8,n=ep0[6]|ep0[7]<<8;
    address=255;feature=line=false;next=scratch;left=0;
    U->UEP0_TX_CTRL=DATA1|NAK;
    U->UEP0_RX_CTRL=DATA1|USBFS_UEP_R_RES_ACK;
    if(!(req&0x8000)&&n&&req!=0x2109&&req!=0x2120)return stall();
#define SEND(a) do{next=a;left=sizeof(a);}while(0)
    switch(req){
    case 0x8006:
        if(v==0x100)SEND(dev);
        else if(v==0x200)SEND(cfg);
        else if(v==0x300)SEND(lang);
        else if(v==0x3ee)SEND(msft);
        else if(v>=0x301&&v<=0x305){
            left=utf(scratch+2,names[v-0x301]);
            scratch[0]=left;scratch[1]=3;
        }else return stall();
        break;
    case 0x8106:
        if(i!=1&&i!=4)return stall();
        if(v==0x2200&&i==4)SEND(log_report);
        else if(v==0x2200)SEND(report);
        else if(v==0x2100){next=cfg+(i==4?132:41);left=9;}
        else return stall();
        break;
    case 0xc020:if(i!=4)return stall();SEND(compat);break;
    case 0xc120:{
        if(i!=5||v)return stall();
        const uint8_t head[]={146,0,0,0,0,1,5,0,1,0,136,0,0,0,7,0,0,0,42,0};
        memset(scratch,0,sizeof(scratch));memcpy(scratch,head,sizeof(head));
        utf(scratch+20,"DeviceInterfaceGUIDs");scratch[62]=80;
        utf(scratch+66,"{CDB3B5AD-293B-4663-AA36-1AAE46463776}");left=146;
        break;
    }
    case 5:if(v>127)return stall();address=v;break;
    case 9:
        if(v>1)return stall();
        usb_online=v;
        ports();
        if(v){
            // After enumeration, run slow DAP and control requests in the main loop.
            NVIC_DisableIRQ(USBFS_IRQn);
            interrupt_mode=false;
        }
        break;
    case 0x8008:scratch[0]=usb_online;left=1;break;
    case 0x810a:scratch[0]=0;left=1;break;
    case 0x010b:if(v||i>4)return stall();break;
    case 0x8000:case 0x8100:case 0x8200:scratch[0]=scratch[1]=0;left=2;break;
    case 0x0201:
        if(v)return stall();
        if(i==4||i==0x84||i==0x83)cdc_reset(usb_online?64:0);
        else if(i==1||i==0x81){U->UEP1_RX_CTRL=0;U->UEP1_TX_CTRL=NAK;channel_close(CHANNEL_USB);}
        else if(i==0x85)U->UEP5_TX_CTRL=NAK;
        else if(i==0x82)U->UEP2_TX_CTRL=NAK;
        else return stall();
        break;
    case 0x2120:
        if(!usb_online||i!=2||n!=7)return stall();
        line=true;U->UEP0_RX_CTRL=DATA1;return;
    case 0xa121:if(i!=2)return stall();SEND(coding);break;
    case 0x2122:if(i!=2)return stall();break;
    case 0x210a:if(i==4)log_idle=v>>8;else idle=v>>8;break;
    case 0xa102:scratch[0]=i==4?log_idle:idle;left=1;break;
    case 0xa101:
        if(i==4&&(v==0x100||v==0x300)){
            memcpy(scratch,v==0x300?&log_status:&log_tx,8);left=8;break;
        }
        if(i!=1||(v!=0x300&&v!=0x100))return stall();
        report_state(scratch,false);left=8;break;
    case 0x2109:
        if(!usb_online||i!=1||v!=0x300||n!=8)return stall();
        feature=true;U->UEP0_RX_CTRL=DATA1;return;
    default:return stall();
    }
    if(left>n)left=n;
    part(DATA1);
}

void usb_init(void)
{
    // The factory updater uses the same controller. Remove its pull-up
    // and gate USBFS before reprogramming the PLL divider (RCC_CFGR0).
    NVIC_DisableIRQ(USBFS_IRQn);
    RCC_AHBPeriphClockCmd(RCC_AHBPeriph_USBFS,ENABLE);
    U->INT_EN=0;
    U->BASE_CTRL=0;
    U->UDEV_CTRL=0;
    RCC_AHBPeriphClockCmd(RCC_AHBPeriph_USBFS,DISABLE);
    // PB6/PB7 are USB2 DM/DP. Leave PA11/PA12 available for debug.
    GPIOB->CFGLR=(GPIOB->CFGLR&0x00ffffffu)|0x44000000u;
    delay_us(250000);
    RCC_ClocksTypeDef clocks;
    RCC_GetClocksFreq(&clocks);
    RCC_USBCLKConfig(clocks.SYSCLK_Frequency==144000000u ? RCC_USBCLKSource_PLLCLK_Div3 :
                     clocks.SYSCLK_Frequency==48000000u ? RCC_USBCLKSource_PLLCLK_Div1 :
                     RCC_USBCLKSource_PLLCLK_Div2);
    RCC_AHBPeriphClockCmd(RCC_AHBPeriph_USBFS,ENABLE);
    delay_us(100);
    U->BASE_CTRL=0;
    U->UEP4_1_MOD=USBFS_UEP1_RX_EN|USBFS_UEP1_TX_EN|USBFS_UEP4_RX_EN|USBFS_UEP4_TX_EN;
    U->UEP5_6_MOD=USBFS_UEP5_TX_EN;
    U->UEP5_DMA=(uint32_t)&log_tx;
    U->UEP2_3_MOD=USBFS_UEP2_TX_EN|USBFS_UEP3_TX_EN;
    U->UEP0_DMA=(uint32_t)ep0;U->UEP1_DMA=(uint32_t)ep1;U->UEP2_DMA=(uint32_t)hid;
    U->UEP0_RX_CTRL=0;U->UEP0_TX_CTRL=NAK;
    ports();
    U->INT_FG=0xff;U->INT_EN=USBFS_UIE_TRANSFER|USBFS_UIE_BUS_RST|USBFS_UIE_SUSPEND;
    U->DEV_ADDR=0;
    U->BASE_CTRL=USBFS_UC_DEV_PU_EN|USBFS_UC_INT_BUSY|USBFS_UC_DMA_EN;
    U->UDEV_CTRL=USBFS_UD_PD_DIS|USBFS_UD_PORT_EN;
    interrupt_mode=true;
    NVIC_EnableIRQ(USBFS_IRQn);
}
static void usb_event(void)
{
    uint8_t flags=U->INT_FG;
    if((flags&USBFS_UIF_BUS_RST)&&!(flags&USBFS_UIF_TRANSFER)){
        bool configured=usb_online;
        U->DEV_ADDR=0;usb_online=false;feature=line=false;address=255;left=0;
        U->UEP0_RX_CTRL=0;U->UEP0_TX_CTRL=NAK;
        if(configured)ports();
        U->INT_FG=USBFS_UIF_BUS_RST;
        if(!interrupt_mode){interrupt_mode=true;NVIC_EnableIRQ(USBFS_IRQn);}
        return;
    }
    if(flags&USBFS_UIF_TRANSFER){
        uint8_t status=U->INT_ST;
        if((status&USBFS_UIS_TOKEN_MASK)==USBFS_UIS_TOKEN_SETUP){
            setup();
        }else switch(status&(USBFS_UIS_TOKEN_MASK|USBFS_UIS_ENDP_MASK)){
        case 0x20:
            finish_control();
            if(address!=255){U->DEV_ADDR=address;address=255;}
            if(left)part((U->UEP0_TX_CTRL^DATA1)&DATA1);
            else {U->UEP0_TX_CTRL=NAK;U->UEP0_RX_CTRL=DATA1;}
            break;
        case 0:
            if(line&&(status&USBFS_UIS_TOG_OK)){
                line=false;
                if(U->RX_LEN!=7||!cdc_configure(ep0))stall();
                else {uint32_t baud;memcpy(&baud,ep0,4);probe_log(LOG_BAUD,0,baud);part(DATA1);}
            }else if(feature&&(status&USBFS_UIS_TOG_OK)){
                feature=line=false;
                if(U->RX_LEN!=8||!control_request(ep0))stall();
                else part(DATA1);
            }
            break;
        case 1:
            if(usb_online&&(status&USBFS_UIS_TOG_OK)){
                U->UEP1_RX_CTRL=((U->UEP1_RX_CTRL^DATA1)&DATA1)|NAK;
                unsigned n=channel_dap(CHANNEL_USB,ep1,U->RX_LEN,ep1+64);
                if(!n||n>64){ep1[64]=0xff;n=1;}
                U->UEP1_TX_LEN=n;
                U->UEP1_TX_CTRL&=DATA1;
            }
            break;
        case 4:
            if(usb_online&&(status&USBFS_UIS_TOG_OK))cdc_receive(U->RX_LEN);
            break;
        case 0x25:log_sent();break;
        case 0x24:cdc_sent();break;
        case 0x21:
            U->UEP1_TX_CTRL=((U->UEP1_TX_CTRL^DATA1)&DATA1)|NAK;
            U->UEP1_RX_CTRL&=DATA1;
            break;
        }
        U->INT_FG=USBFS_UIF_TRANSFER;
    }
    if(flags&USBFS_UIF_SUSPEND)U->INT_FG=USBFS_UIF_SUSPEND;
}
__attribute__((interrupt("WCH-Interrupt-fast"),used))
void USBFS_IRQHandler(void)
{
    if(interrupt_mode)usb_event();
}
void usb_poll(void)
{
    if(!interrupt_mode)usb_event();
    if(usb_online){
        // A self-powered probe can see suspend instead of a bus reset on
        // unplug. Release only a stale USB owner after sustained suspend.
        static uint32_t last_active;
        if(!(U->MIS_ST&USBFS_UMS_SUSPEND))last_active=millis();
        else if((uint32_t)(millis()-last_active)>=3000u)channel_close(CHANNEL_USB);
        cdc_service();log_poll();
    }
}
