#nullable enable
using Binding=LinkE.Wireless.Binding;
namespace LinkEGui;

public sealed partial class MainWindow
{
    readonly List<Probe> devices=new();
    int iapCount;
    bool iapSelected;
    bool sending;
    string? lastIapSerial;
    bool linkWIap,linkWReady;
    bool ManagingLinkW=>past?.IsW==true || selectedWireless!=null || (iapSelected&&linkWIap);
    readonly List<string> wirelessOnly=new();
    int WirelessStart=>devices.Count+(iapCount==1?1:0);
    int IndexFor(string? id)
    {
        if(id==null)return -1;
        int n=devices.FindIndex(p=>p.Serial==id);
        if(n>=0)return n;
        n=wirelessOnly.IndexOf(id);
        if(n>=0)return WirelessStart+n;
        n=offline.FindIndex(p=>p.Id==id);
        return n<0?-1:OfflineStart+n;
    }

    // Keep USB and IAP indices stable. Saved LinkW IDs remain selectable without USB.
    void SetInventory(IEnumerable<Probe> usb,int count,IEnumerable<Binding> saved)
    {
        devices.Clear();devices.AddRange(usb);
        iapCount=count;
        if(iapCount!=1){lastIapSerial=null;linkWIap=false;}
        SyncBindings(saved);
        RebuildNames();
        CountIap.Text="IAP 设备  "+iapCount;
    }

    sealed record DeviceOption(string Label,string Detail,bool History=false,bool Divider=false)
    {
        public override string ToString()=>Label;
    }

    int connectedBle;
    void RebuildNames()
    {
        // Keep the divider in the first offline row so the wheel and keyboard skip it.
        var usbIds=new HashSet<string>(devices.Select(p=>p.Serial));
        wirelessOnly.Clear();
        wirelessOnly.AddRange(sessions.Keys.Where(id=>!usbIds.Contains(id))
            .OrderByDescending(id=>sessions[id].Online).ThenBy(id=>id));
        connectedBle=wirelessOnly.TakeWhile(id=>sessions[id].Online).Count();
        offline.Clear();
        offline.AddRange(connectionLog.All.Where(r=>!sessions.ContainsKey(r.Id)&&!usbIds.Contains(r.Id)));
        var names=devices.Select(p=>new DeviceOption(devices.Count(x=>x.Serial==p.Serial)>1?p.ToString():p.Serial,
            "USB · "+p.Port)).ToList();
        if(iapCount==1)names.Add(new DeviceOption("IAP · WCH","USB"));
        int boundary=WirelessStart+connectedBle;
        foreach(var id in wirelessOnly){
            bool old=names.Count>=boundary;
            names.Add(new DeviceOption(id,old?"已配对 · 离线":"蓝牙",old,boundary>0&&names.Count==boundary));
        }
        foreach(var item in offline)
            names.Add(new DeviceOption(item.Id,item.IsW?"LinkW · 离线":"LinkE · 离线",true,boundary>0&&names.Count==boundary));
        bool wasBusy=busy;
        busy=true;
        Device.ItemsSource=names;
        busy=wasBusy;
    }

    void RefreshDeviceOrder()
    {
        if(working||closed||busy||!wirelessOnly.Where((id,n)=>sessions.TryGetValue(id,out var s)&&s.Online!=(n<connectedBle)).Any())return;
        int n=Device.SelectedIndex;
        string? id=selectedWireless??past?.Id;
        RebuildNames();
        busy=true;
        Device.SelectedIndex=n<WirelessStart?n:IndexFor(id);
        busy=false;
    }

    void ShowFirmware()
    {
        bool linkW=ManagingLinkW;
        StockMenu.Visibility=linkW?Visibility.Collapsed:Visibility.Visible;
        FirmwareName.Text=linkW?"LinkW-BLE  ·  SWD / JTAG / SDI":"LinkE-HS  ·  SWD / JTAG / SDI";
        linkWReady=false;
        if(linkW){
            try{
                Firmware.ReadLinkW(out var next);
                VersionNext.Text=next;
                linkWReady=true;
            }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){
                VersionNext.Text="未找到有效固件";
                UpgradeTip.Text="请将 LinkW 应用、VERSION 和 SHA256SUMS 放在 LinkW 目录。";
                return;
            }
        }else VersionNext.Text=Firmware.VersionLabel(Firmware.ImageVersion());
        UpgradeTip.Text=iapSelected?(linkW?"仅写入 LinkW 应用，请确认 IAP 设备未更换。":"仅适用于 LinkE。请勿向 LinkW 写入 LinkE 固件。"):
            linkW?"通过原厂 IAP 更新 LinkW，保留引导程序。":"确认写入后自动进入 IAP，仅更新探针。";
    }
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
        selectedWireless=null;past=null;wirelessLocator=false;
        DeviceState.Foreground=Ink(0x69ebc2);
        busy=true;Locate.IsOn=false;
        SpeedBadge.Visibility=Visibility.Collapsed;
        DeviceState.Text="未连接";Meta.Text="接入 LinkE / LinkW 后刷新";
        HeaderVersion.Text="固件 —";VersionNow.Text="—";ShowFirmware();
        for(int i=0;i<3;i++)state[i]=new Config();
        Blank();Render(0);
        Signals.Opacity=PinCard.Opacity=.5;
    }
    static int IapCount()=>Firmware.Count(0x4348,0x55e0);
    async Task Scan(string? wanted=null,bool selectIap=false)
    {
        string? previous=probe?.Serial??selectedWireless??past?.Id;
        wanted??=previous;
        var enabled=Locate.IsOn;int pattern=Pattern.SelectedIndex;
        StopLocator();
        try{
            var snapshot=await Task.Run(()=>(list:Probe.Find().ToArray(),count:IapCount(),
                stock:Firmware.Count(0x1a86,0x8010)+Firmware.Count(0x1a86,0x8012)+Firmware.Count(0x1a86,0x55dd)));
            if(closed)return;
            Binding[] saved;
            try{saved=await Binding.Known(snapshot.list);}
            catch(Exception ex){
                saved=sessions.Values.Select(s=>s.Target).ToArray();
                Write("暂时无法读取 Windows 蓝牙配对 · "+ex.Message,Level.Warning);
            }
            if(closed)return;
            RememberUsb(snapshot.list);
            SetInventory(snapshot.list,snapshot.count,saved);
            int n=IndexFor(wanted);
            if(iapCount==1&&(selectIap||iapSelected&&wanted==null))n=devices.Count;
            if(n<0&&Device.Items.Count!=0)n=0;
            busy=true;Device.SelectedIndex=n;busy=false;
            Write($"USB 下载器 {devices.Count}，已配对 LinkW {sessions.Count}，原厂 {snapshot.stock}，IAP {iapCount}。");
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
            ShowFirmware();
            Write("已选择 IAP 设备。",Level.Warning);return;
        }
        if(n>=OfflineStart){
            ShowOffline(offline[n-OfflineStart]);
            return;
        }
        if(n>=WirelessStart){
            string id=wirelessOnly[n-WirelessStart];
            bool keep=selectedWireless==id && probe==null;
            if(!keep){
                Disconnect();
                selectedWireless=id;
                Bus.SelectedIndex=Math.Max(0,Array.IndexOf(buses,connectionLog.InterfaceFor(id)));
                ShowFirmware();
                MaintenanceTab(BleTab,new RoutedEventArgs());
            }
            Meta.Text="LinkW     |     "+sessions[id].Target.Address.ToString("X12");
            HeaderVersion.Text="已配对";
            Actual.Text="电源与信号需通过 USB 读取";
            Candidate.Text="TCP 监听后，点「蓝牙读取」识别目标。";
            UpgradeTip.Text="请通过 USB 连接这只 LinkW 后再升级。";
            if(!keep)Write("已选择蓝牙下载器 "+id);
            return;
        }
        var p=devices[n];
        ProbeState value;
        try{value=await Task.Run(p.Read);}catch{Disconnect();throw;}
        if(closed)return;
        bool same=previous!=null && p.Serial==previous;
        probe=p;iapSelected=false;past=null;
        selectedWireless=p.LinkWAddress==0?null:p.Serial;
        wirelessLocator=false;
        DeviceState.Foreground=Ink(0x69ebc2);
        DeviceState.Text="●  已连接";
        HeaderVersion.Text="固件 "+p.VersionLabel;
        Meta.Text=(p.LinkWAddress!=0?"LinkW":"LinkE-HS")+"     |     "+p.Port;
        SetSpeed(value.HighSpeed);
        VersionNow.Text=p.VersionLabel;
        ShowFirmware();
        busy=true;
        if(!same)Bus.SelectedIndex=Math.Max(0,Array.IndexOf(buses,connectionLog.InterfaceFor(p.Serial)));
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
        bool wireless=CanLocateWireless && Locate.IsOn;
        Led.Opacity=(wireless||locating!=null)&&phase%2==0&&phase<=Pattern.SelectedIndex*2?1:.16;
        if(wireless && phase%2==0 && !sending && !flashing){
            var w=WirelessLink!;
            sending=true;
            try{await w.Locate((byte)(Pattern.SelectedIndex+1));}
            catch(Exception ex){
                if(WirelessLink==w&&!closed){Locate.IsOn=false;Write("蓝灯定位中断 · "+ex.Message,Level.Warning);}
            }finally{sending=false;}
            return;
        }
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
