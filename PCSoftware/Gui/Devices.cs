#nullable enable
namespace LinkEGui;

public sealed partial class MainWindow
{
    readonly List<Probe> devices=new();
    int iapCount;
    bool iapSelected;
    bool sending;
    string? lastIapSerial;
    Probe? locating;
    readonly object locatorLock=new();

    void SetSpeed(bool high)
    {
        SpeedBadge.Visibility=Visibility.Visible;
        SpeedBadge.Background=Ink(high?0x064c47u:0x623709u);
        SpeedBadge.BorderBrush=Ink(high?0x33ddb2u:0xffb34au);
        SpeedLabel.Foreground=Ink(high?0x81ffdeu:0xffd399u);
        SpeedLabel.Text=high?"USB HS":"USB FS";
        ToolTipService.SetToolTip(SpeedBadge,high?"High Speed · 480 Mbit/s":"Full Speed · 12 Mbit/s");
    }
    void Disconnect()
    {
        StopLocator(); probe=null;report=null;iapSelected=false;
        busy=true;Locate.IsOn=false;
        SpeedBadge.Visibility=Visibility.Collapsed;
        DeviceState.Text="未连接";Meta.Text="插入 LinkE-HS 或进入 IAP 后刷新";
        HeaderVersion.Text="固件 —";VersionNow.Text="—";
        for(int i=0;i<3;i++)state[i]=new Config();
        Blank();Render(0);
        Signals.Opacity=PinCard.Opacity=.5;
    }
    static int IapCount()=>Firmware.Count(0x4348,0x55e0);
    async Task Scan(string? wanted=null,bool selectIap=false)
    {
        string? previous=probe?.Serial;
        wanted??=previous;
        var enabled=Locate.IsOn;int pattern=Pattern.SelectedIndex;
        StopLocator();
        try{
            var snapshot=await Task.Run(()=>(list:Probe.Find().ToArray(),count:IapCount(),
                stock:Firmware.Count(0x1a86,0x8010)+Firmware.Count(0x1a86,0x8012)+Firmware.Count(0x1a86,0x55dd)));
            if(closed)return;
            devices.Clear();devices.AddRange(snapshot.list);
            iapCount=snapshot.count;
            if(iapCount!=1)lastIapSerial=null;
            var names=devices.Select(p=>devices.Count(x=>x.Serial==p.Serial)>1?p.ToString():p.Serial).ToList();
            if(iapCount==1)names.Add("IAP · WCH");
            int n=devices.FindIndex(p=>p.Serial==wanted);
            if(iapCount==1&&(selectIap||iapSelected&&wanted==null))n=devices.Count;
            if(n<0&&names.Count!=0)n=0;
            busy=true;Device.ItemsSource=names;Device.SelectedIndex=n;busy=false;
            CountIap.Text="IAP 设备  "+iapCount;
            VersionNext.Text=Firmware.VersionLabel(Firmware.ImageVersion());
            Write($"扫描到 {devices.Count} 只 LinkE-HS，原厂 {snapshot.stock}，IAP {iapCount}。");
            if(iapCount>1)Write("请仅保留一只 IAP 设备。",Level.Warning);
            if(n<0){
                Disconnect();
                if(snapshot.stock>0)Write("原厂设备请按住 IAP 插入 USB，蓝灯闪烁后松开并刷新。",Level.Warning);
                else Write("未找到可操作的下载器，请检查 USB 并刷新。",Level.Warning);
            }else await SelectDevice(n,previous,enabled,pattern);
        }catch{if(!closed)Disconnect();throw;}
    }
    async Task SelectDevice(int n,string? previous=null,bool enabled=true,int pattern=1)
    {
        StopLocator();
        if(n==devices.Count && iapCount==1){
            Disconnect();iapSelected=true;
            DeviceState.Text="●  IAP";Meta.Text=lastIapSerial==null?"WCH 升级模式 · 无法读取原序列号":"进入 IAP 前的探针  "+lastIapSerial;
            UpgradeTip.Text="已处于 IAP。请确认只接入一只待升级设备。";
            Write("已选择 IAP 设备。",Level.Warning);return;
        }
        var p=devices[n];
        ProbeState value;
        try{value=await Task.Run(p.Read);}catch{Disconnect();throw;}
        if(closed)return;
        bool same=previous!=null && p.Serial==previous;
        probe=p;iapSelected=false;
        DeviceState.Text="●  已连接";
        HeaderVersion.Text="固件 "+p.VersionLabel;
        Meta.Text=$"LinkE-HS     |     {p.Port}";
        SetSpeed(value.HighSpeed);
        VersionNow.Text=p.VersionLabel;
        UpgradeTip.Text="确认写入后自动进入 IAP，仅更新探针。";
        busy=true;
        Pattern.SelectedIndex=same&&pattern>=0?pattern:1;
        Locate.IsOn=value.SupportsLocator && (!same||enabled);
        busy=false;
        SyncState(value,0,!same);
        locating=Locate.IsOn?p:null;
        Write($"已连接 {p} · {p.VersionLabel}"+(Locate.IsOn?" · 蓝灯"+Pattern.SelectedItem:""),Level.Success);
        if(!value.SupportsLocator||!value.SupportsHighZ||!value.SupportsResetDrive)
            Write("当前固件不支持部分功能，可更新 LinkE-HS。",Level.Warning);
    }
    async void DeviceChanged(object s,SelectionChangedEventArgs e)
    {
        if(busy||working||Device.SelectedIndex<0)return;
        int n=Device.SelectedIndex;
        await Run(()=>SelectDevice(n));
    }
    async void RefreshDevices(object s,RoutedEventArgs e)=>await Run(()=>Scan());

    void StopLocator()
    {
        var p=locating;locating=null;
        if(p==null)return;
        // A disconnected device also expires the last heartbeat after one second.
        try{lock(locatorLock)p.Locate(LocatorMode.Off);}catch(IOException){}
    }
    void LocateChanged(object s,RoutedEventArgs e)
    {
        if(busy||!InControl)return;
        if(Locate.IsOn)locating=probe;else StopLocator();
        Write(Locate.IsOn?"蓝灯定位 · "+Pattern.SelectedItem:"已关闭蓝灯定位。");
    }
    void PatternChanged(object s,SelectionChangedEventArgs e)
    {
        phase=0;
        if(!busy&&Locate.IsOn)Write("蓝灯定位 · "+Pattern.SelectedItem);
    }
    async void Heartbeat(object? sender,EventArgs e)
    {
        if(closed)return;
        phase=(phase+1)%10;
        Led.Opacity=locating!=null&&phase%2==0&&phase<=Pattern.SelectedIndex*2?1:.16;
        var p=locating;
        if(p==null||phase%2!=0||sending||flashing)return;
        sending=true;
        var mode=(LocatorMode)(Pattern.SelectedIndex+1);
        try{
            await Task.Run(()=>{lock(locatorLock){if(locating==p)p.Locate(mode);}});
        }catch(Exception ex){
            if(!closed && locating==p){
                locating=null;busy=true;Locate.IsOn=false;busy=false;
                Write("蓝灯定位中断，请刷新 · "+ex.Message,Level.Warning);
                if(!working)await Run(()=>Scan());
            }
        }finally{sending=false;}
    }
}
