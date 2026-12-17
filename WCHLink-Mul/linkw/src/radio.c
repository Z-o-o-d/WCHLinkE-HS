#include "linkw.h"
#include "frames.h"
#include "channels.h"

static const uint8_t ids[][16]={
#define LW_UUID(n) {0x81,0x38,0xa0,0x02,0x1c,0x7b,0x81,0x86,0x09,0x4a,0xe5,0xe6,n,0x71,0xef,0x26}
    LW_UUID(0),LW_UUID(1),LW_UUID(2),LW_UUID(3),LW_UUID(4),LW_UUID(5),LW_UUID(6)
};
static const gattAttrType_t svc={16,ids[0]};
static uint8_t rd=GATT_PROP_READ,wr=GATT_PROP_WRITE,nt=GATT_PROP_NOTIFY;
static gattCharCfg_t cfg[1];
static uint8_t reply[64],tcp;
static dap_frames_t frame;
static uint16_t conn=INVALID_CONNHANDLE;
static uint32_t renew;
static uint8_t locator;
static int8_t rssi=127;
static uint32_t sampled,asked;
#define DECL(p) {{2,characterUUID},GATT_PERMIT_READ,0,&p}
#define PROTECTED_WRITE (GATT_PERMIT_WRITE | GATT_PERMIT_ENCRYPT_WRITE)
static gattAttribute_t attrs[]={
    {{2,primaryServiceUUID},GATT_PERMIT_READ,0,(uint8_t*)&svc},
    DECL(rd),{{16,ids[1]},GATT_PERMIT_READ|GATT_PERMIT_ENCRYPT_READ,0,(uint8_t*)serial},
    DECL(wr),{{16,ids[2]},PROTECTED_WRITE,0,frame.request},
    DECL(nt),{{16,ids[3]},0,0,reply},
    {{2,clientCharCfgUUID},GATT_PERMIT_READ|PROTECTED_WRITE,0,(uint8_t*)cfg},
    DECL(wr),{{16,ids[4]},PROTECTED_WRITE,0,&tcp},
    DECL(wr),{{16,ids[5]},PROTECTED_WRITE,0,&locator},
    DECL(rd),{{16,ids[6]},GATT_PERMIT_READ|GATT_PERMIT_ENCRYPT_READ,0,(uint8_t*)&rssi}
};

static void reset_radio(void)
{
    memset(&frame,0,sizeof(frame));
    channel_close(CHANNEL_BLE);
    tcp=0;
}
static uint8_t read_attr(uint16_t h,gattAttribute_t *a,uint8_t *v,uint16_t *n,uint16_t off,uint16_t max,uint8_t method)
{
    if(off)return ATT_ERR_INVALID_OFFSET;
    if(a==&attrs[13] && max>=2 && h==conn){
        v[0]=1; // Replay-capable protocol. 127 means no recent sample.
        v[1]=(millis()-sampled<6000u)?(uint8_t)rssi:127;
        *n=2;return SUCCESS;
    }
    if(a!=&attrs[2] || max<10)return ATT_ERR_INVALID_HANDLE;
    memcpy(v,serial,10);*n=10;return SUCCESS;
}
static uint8_t write_attr(uint16_t h,gattAttribute_t *a,uint8_t *v,uint16_t n,uint16_t off,uint8_t method)
{
    if(off)return ATT_ERR_INVALID_OFFSET;
    if(a==&attrs[7])
        return GATTServApp_ProcessCCCWriteReq(h,a,v,n,off,GATT_CLIENT_CFG_NOTIFY);
    if(h!=conn)return ATT_ERR_WRITE_NOT_PERMITTED;
    if(a==&attrs[11])return n==1 && led_locate(v[0])?SUCCESS:ATT_ERR_INVALID_VALUE;
    if(a==&attrs[9]){
        if(n!=1 || v[0]>2)return ATT_ERR_INVALID_VALUE;
        if(v[0]!=tcp){probe_log(LOG_TCP,v[0],0);reset_radio();}
        tcp=v[0];renew=millis();
        return SUCCESS;
    }
    if(a!=&attrs[4] || tcp!=2 || n<4 || n>20 ||
       !(GATTServApp_ReadCharCfg(h,cfg)&GATT_CLIENT_CFG_NOTIFY))return ATT_ERR_INVALID_VALUE;
    if(!accept_frame(&frame,v,n))return ATT_ERR_INVALID_VALUE;
    renew=millis();
    return SUCCESS;
}

static gattServiceCBs_t callbacks={read_attr,write_attr,NULL};
static void changed(gapRole_States_t state,gapRoleEvent_t *evt)
{
    if(!evt)return;
    if(evt->gap.opcode==GAP_LINK_ESTABLISHED_EVENT){
        probe_log(LOG_BLE_CONNECT,evt->linkCmpl.hdr.status,evt->linkCmpl.connInterval);
        if(evt->linkCmpl.hdr.status==SUCCESS)conn=evt->linkCmpl.connectionHandle;
    }
    if(evt->gap.opcode==GAP_LINK_TERMINATED_EVENT){
        probe_log(LOG_BLE_CLOSE,evt->linkTerminate.reason,evt->linkTerminate.hdr.status);
        GATTServApp_InitCharCfg(INVALID_CONNHANDLE,cfg);
        conn=INVALID_CONNHANDLE;rssi=127;
        if(!usb_online)led_locate(0);
        reset_radio();
        uint8_t on=1;
        GAPRole_SetParameter(GAPROLE_ADVERT_ENABLED,1,&on);
    }
}
static void read_rssi(uint16_t handle,int8_t value)
{
    if(handle==conn){rssi=value;sampled=millis();}
}
static gapRolesCBs_t roles={.pfnStateChange=changed,.pfnRssiRead=read_rssi};
// Only a confirmed, wired host may start pairing. Re-pairing after Windows
// forgets a device must not erase the other bonds or force a factory reset.
static bool pair_enabled;
static uint32_t pair_started;
bool linkw_pair_window(uint8_t seconds)
{
    if(!usb_online || (seconds!=0 && seconds!=30))return false;
    pair_started=millis();
    pair_enabled=seconds!=0;
    return true;
}
static bool pairing_allowed(void)
{
    return usb_online && pair_enabled && (uint32_t)(millis()-pair_started)<30000u;
}
static void pair_changed(uint16_t handle,uint8_t state,uint8_t status)
{
    (void)handle;
    probe_log(LOG_PAIR,state,status);
    if(state==GAPBOND_PAIRING_STATE_BOND_SAVED && status==SUCCESS)pair_enabled=false;
}
// The WCH stack also invokes this callback for Just Works (both flags zero).
// There is no PIN to submit in that state. The default passcode handler tries
// to set one and aborts authentication on an invalid state.
static void pair_ui(uint8_t *addr,uint16_t handle,uint8_t inputs,uint8_t outputs)
{
    (void)addr;
    probe_log(LOG_PAIR_UI,inputs,outputs);
    if(inputs || outputs || !pairing_allowed())
        GAPBondMgr_PasscodeRsp(handle,SMP_PAIRING_FAILED_AUTH_REQ,0);
}
static gapBondCBs_t bonds={.passcodeCB=pair_ui,.pairStateCB=pair_changed};
static uint16_t events(uint8_t task,uint16_t mask)
{
    if(mask&SYS_EVENT_MSG){
        uint8_t *msg;
        while((msg=tmos_msg_receive(task)))tmos_msg_deallocate(msg);
    }
    if(mask&1)GAPRole_PeripheralStartDevice(task,&bonds,&roles);
    return 0;
}

static uint8_t adv[21]={2,GAP_ADTYPE_FLAGS,GAP_ADTYPE_FLAGS_GENERAL|GAP_ADTYPE_FLAGS_BREDR_NOT_SUPPORTED,
    17,0x07};
void radio_init(void)
{
    memcpy(adv+5,ids[0],16);
    uint8_t name[24]={23,GAP_ADTYPE_LOCAL_NAME_COMPLETE};
    memcpy(name+2,linkw_name,22);
    uint8_t on=1,off=0,io=GAPBOND_IO_CAP_NO_INPUT_NO_OUTPUT;
    GAPRole_SetParameter(GAPROLE_ADVERT_ENABLED,1,&on);
    GAPRole_SetParameter(GAPROLE_ADVERT_DATA,sizeof(adv),adv);
    GAPRole_SetParameter(GAPROLE_SCAN_RSP_DATA,sizeof(name),name);
    GAPBondMgr_SetParameter(GAPBOND_PERI_PAIRING_MODE,1,&off);
    GAPBondMgr_SetParameter(GAPBOND_PERI_IO_CAPABILITIES,1,&io);
    GAPBondMgr_SetParameter(GAPBOND_PERI_MITM_PROTECTION,1,&off);
    GAPBondMgr_SetParameter(GAPBOND_PERI_BONDING_ENABLED,1,&on);
    uint8_t sc=GAPBondMgr_SetParameter(GAPBOND_PERI_SC_PROTECTION,1,&on);
    probe_log(LOG_SECURITY,sc,0);
    GGS_AddService(GATT_ALL_SERVICES);
    GATTServApp_AddService(GATT_ALL_SERVICES);
    GGS_SetParameter(GGS_DEVICE_NAME_ATT,22,linkw_name);
    GATTServApp_InitCharCfg(INVALID_CONNHANDLE,cfg);
    GATTServApp_RegisterService(attrs,sizeof(attrs)/sizeof(*attrs),GATT_MAX_ENCRYPT_KEY_SIZE,&callbacks);
    tmos_set_event(TMOS_ProcessEventRegister(events),1);
}

void radio_poll(void)
{
    static bool wired;
    static bool accepting;
    bool changed_usb=wired!=usb_online;
    if(changed_usb){
        wired=usb_online;
        probe_log(LOG_USB,wired,64);
    }
    if(!pairing_allowed())pair_enabled=false;
    if(changed_usb || accepting!=pair_enabled){
        uint8_t count=0;
        uint8_t read=GAPBondMgr_GetParameter(GAPBOND_BOND_COUNT,&count);
        uint8_t mode=pair_enabled?GAPBOND_PAIRING_MODE_WAIT_FOR_REQ:GAPBOND_PAIRING_MODE_NO_PAIRING;
        uint8_t rc=GAPBondMgr_SetParameter(GAPBOND_PERI_PAIRING_MODE,1,&mode);
        if(!rc)accepting=pair_enabled;
        probe_log(LOG_BOND_MODE,mode,count|((unsigned)(read?read:rc)<<8));
    }
    if(conn!=INVALID_CONNHANDLE && (uint32_t)(millis()-asked)>=2000u){
        asked=millis();
        GAPRole_ReadRssiCmd(conn);
    }
    unsigned age=millis()-renew;
    if(tcp && age>=3000)reset_radio();
    indicators(conn!=INVALID_CONNHANDLE,tcp,age);
    if(conn==INVALID_CONNHANDLE || tcp!=2)return;
    if(frame.ready){
        unsigned count=channel_dap(CHANNEL_BLE,frame.request,frame.want,reply);
        if(!count || count>64){reset_radio();return;}
        complete_frame(&frame,count);
    }
    if(!frame.size)return;
    unsigned n=frame.size-frame.sent>16?16:frame.size-frame.sent;
    attHandleValueNoti_t msg={0};
    msg.handle=attrs[6].handle;msg.len=n+4;
    msg.pValue=GATT_bm_alloc(conn,ATT_HANDLE_VALUE_NOTI,msg.len,NULL,0);
    if(!msg.pValue)return;
    msg.pValue[0]=frame.seq;msg.pValue[1]=frame.seq>>8;
    msg.pValue[2]=frame.sent;msg.pValue[3]=frame.size;
    memcpy(msg.pValue+4,reply+frame.sent,n);
    if(GATT_Notification(conn,&msg,FALSE)!=SUCCESS){
        GATT_bm_free((gattMsg_t*)&msg,ATT_HANDLE_VALUE_NOTI);
        return;
    }
    frame.sent+=n;
    if(frame.sent==frame.size)frame.size=frame.sent=0;
}

// The SDK startup provides a weak loop. The radio requires the baseband ISR.
__attribute__((interrupt("WCH-Interrupt-fast"),section(".highcode"),used))
void BB_IRQHandler(void) { BB_IRQLibHandler(); }

__attribute__((aligned(4))) uint32_t MEM_BUF[BLE_MEMHEAP_SIZE/4];
int main(void)
{
    SystemCoreClockUpdate();
    Delay_Init();
    board_init();
    WCHBLE_Init();
    HAL_Init();
    GAPRole_PeripheralInit();
    radio_init();
    usb_init();
    for(;;){TMOS_SystemProcess();usb_poll();radio_poll();}
}
