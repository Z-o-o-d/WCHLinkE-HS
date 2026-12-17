#nullable enable
using System.Threading;
using LinkE.Wireless;
using Binding=LinkE.Wireless.Binding;
namespace LinkEGui;

public sealed partial class MainWindow
{
    // Selection controls the UI and locator only. Connections belong to their own ID.
    sealed class BleSession(Binding target,int port)
    {
        public readonly Binding Target=target;
        public volatile LinkW? Link;
        public CancellationTokenSource? Opening,Server;
        public Task? ServerTask;
        public int Port=port;
        public volatile int TcpMode;
        public bool TcpPaused;
        public string TcpStatus="";
        public bool Paused,NeedsPair,Blocked;
        public string Error="";
        public DateTime RetryAfter;
        public RadioState? External;
        public bool Online=>External?.Online??(Link?.Online==true);
        public bool AutoConnect=>External==null&&Target.Verified&&!Paused&&!NeedsPair&&!Blocked;
        public string State=>External!=null?External.State:!Target.Verified?"待 USB 核对":Blocked?"地址不匹配":NeedsPair?"需重新配对":Paused?"已断开":
            Online?"已连接":Opening!=null?"连接中…":Error.Length>0?"离线 · 等待重连":"未连接";

        public void Close()
        {
            var pending=Opening;Opening=null;pending?.Cancel();
            var old=Link;Link=null;old?.Dispose();
        }
    }
    readonly Dictionary<string,BleSession> sessions=new();
    readonly DispatcherTimer wirelessTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly HashSet<string> offered=new();
    bool checkingBle,pairing,listing,wirelessLocator;
    string? selectedWireless;
    BleSession? SelectedSession=>selectedWireless!=null&&sessions.TryGetValue(selectedWireless,out var s)?s:null;
    LinkW? WirelessLink=>SelectedSession?.Link;
    bool CanLocateWireless=>probe==null && !iapSelected && WirelessLink?.Online==true;
    Probe? WiredLinkW=>probe is {LinkWAddress:>0}?probe:null;
    string lastScanError="";
    string? portOwner;
    int PortFor(string id)=>connectionLog.Allocate(id,sessions.Values.Select(s=>s.Port));

    void SyncBindings(IEnumerable<Binding> saved)
    {
        var known=saved.ToDictionary(b=>b.Id);
        foreach(var id in sessions.Keys.ToArray()){
            var s=sessions[id];
            if(known.TryGetValue(id,out var item)&&item.Address==s.Target.Address&&item.Verified==s.Target.Verified)continue;
            s.Server?.Cancel();
            s.Close();sessions.Remove(id);
        }
        foreach(var b in known.Values){
            if(!sessions.TryGetValue(b.Id,out var s))sessions.Add(b.Id,s=new BleSession(b,PortFor(b.Id)));
            s.Blocked=devices.Any(p=>p.Serial==b.Id && p.LinkWAddress!=b.Address);
            if(s.Blocked){
                s.Server?.Cancel();
                s.Close();
            }
        }
        var ids=devices.Where(p=>p.LinkWAddress!=0).Select(p=>p.Serial).Concat(known.Keys.OrderBy(k=>k)).Distinct().ToList();
        listing=true;
        if(!ids.SequenceEqual(BleDevice.Items.Cast<string>()))BleDevice.ItemsSource=ids;
        listing=false;
    }

    void MaintenanceTab(object sender,RoutedEventArgs e)
    {
        bool ble=sender==BleTab,isp=sender==IspTab;
        IspPane.Visibility=isp?Visibility.Visible:Visibility.Collapsed;
        ManagePane.Visibility=ble||isp?Visibility.Collapsed:Visibility.Visible;
        IspTab.Style=StyleOf(isp?"AccentButtonStyle":"SubtleButtonStyle");
        BlePane.Visibility=ble?Visibility.Visible:Visibility.Collapsed;
        ManageTab.Style=StyleOf(ble||isp?"SubtleButtonStyle":"AccentButtonStyle");
        BleTab.Style=StyleOf(ble?"AccentButtonStyle":"SubtleButtonStyle");
        RefreshWireless();
    }

    static void GreyBadge(Border badge,TextBlock label)
    {
        badge.Background=Ink(0x35475a);
        badge.BorderBrush=Ink(0x8896a6);
        label.Foreground=Ink(0xd2dbe5);
    }

    void HeaderLinks(bool isW,bool usbConnected,bool bleConnected,string status)
    {
        if(!usbConnected){
            SpeedBadge.Visibility=iapSelected?Visibility.Collapsed:Visibility.Visible;
            SpeedLabel.Text="USB 未连接";
            GreyBadge(SpeedBadge,SpeedLabel);
            SpeedBadge.ToolTip="当前探针没有 USB 数据连接";
        }
        BleBadge.Visibility=isW?Visibility.Visible:Visibility.Collapsed;
        if(!isW)return;
        BleLabel.Text="蓝牙 "+status;
        if(bleConnected){
            BleBadge.Background=Ink(0x094528);
            BleBadge.BorderBrush=Ink(0x4ade80);
            BleLabel.Foreground=Ink(0x9bffbf);
        }else GreyBadge(BleBadge,BleLabel);
    }

    void RefreshWireless()
    {
        RefreshDeviceOrder();
        var id=selectedWireless;
        var s=SelectedSession;
        var usb=WiredLinkW;
        bool online=s?.Online==true;
        bool bound=s!=null&&!s.NeedsPair;
        bool verified=bound && s!.Target.Verified;
        var server=s?.Server;
        bool active=server!=null;
        bool available=!working&&!pairing&&!closed;
        bool linkW=usb!=null||s!=null||past?.IsW==true;
        Read.Content=linkW?"USB 读取":"读取 ID 并推测";
        ReadBle.Visibility=linkW?Visibility.Visible:Visibility.Collapsed;
        ReadBle.IsEnabled=available&&BleReadPort>0;
        ReadBle.ToolTip=BleReadPort>0?$"经 127.0.0.1:{BleReadPort} 读取 ID 并推测型号":"请连接蓝牙，确保 TCP 正在监听且调试口可用。";
        listing=true;
        BleDevice.SelectedItem=id;
        listing=false;
        BleDevice.IsEnabled=available&&BleDevice.Items.Count!=0;
        BleDevice.ToolTip=$"已保存 {sessions.Count} 只 LinkW，在线 {sessions.Values.Count(v=>v.Online)} 只。切换选择不会断开连接。";
        PairButton.Visibility=verified?Visibility.Collapsed:Visibility.Visible;
        var saved=s?.Target??SavedBinding();
        ForgetButton.IsEnabled=available&&saved!=null&&s?.External==null;
        ForgetButton.ToolTip=s?.External!=null?"请先停止这只下载器的 CLI 会话。":
            "移除这只 LinkW 的 Windows 蓝牙配对和本机绑定，保留历史和端口。";
        PairButton.IsEnabled=available&&usb!=null&&s?.Blocked!=true;
        PairButton.Content=pairing?"处理中…":bound?"USB 核对":"USB 配对";
        ulong mac=usb?.LinkWAddress??saved?.Address??0;
        BleAddress.Text=mac==0?"":mac.ToString("X12");

        string status=pairing?"正在配对":s?.State??(usb!=null||past?.IsW==true?"未配对":BleDevice.Items.Count>0?"请选择 LinkW":"未发现 LinkW");
        HeaderLinks(usb!=null||s!=null||past?.IsW==true||probe==null&&past==null&&!iapSelected,
            probe!=null,online,id==null?(past!=null?"未配对":"未连接"):status);
        if(online){
            string signal=(s?.External?.Rssi??s?.Link?.Rssi) is int dbm?dbm+" dBm":"— dBm";
            BleLabel.Text+=" · "+signal;
            status+=" · "+signal;
        }
        WirelessStatus.Text="●  "+status;
        WirelessStatus.ToolTip=s?.Error.Length>0?s.Error:null;
        WirelessStatus.Foreground=Ink(online?(Dark?0x5af3bdu:0x008452u):
            s?.Opening!=null?(Dark?0x77ceffu:0x0067beu):
            s?.Error.Length>0||s?.Blocked==true?(Dark?0xffc258u:0x9f5100u):(Dark?0xc3cedbu:0x55677cu));
        ConnectButton.IsEnabled=available&&verified&&!s!.Blocked&&(!active||!server!.IsCancellationRequested);
        ConnectButton.Content=online?"断开":s?.Opening!=null?"取消":s?.AutoConnect==true&&s.Error.Length>0?"暂停重连":"连接";
        ConnectButton.Style=StyleOf(online||s?.Opening!=null?"SubtleButtonStyle":"AccentButtonStyle");
        if(probe==null&&!iapSelected&&s!=null){
            DeviceState.Text=online?"●  已连接":"●  未连接";
            DeviceState.Foreground=Ink(online?0x69ebc2u:s.Opening!=null?0x82caffu:0xffd18au);
            Locate.IsEnabled=Pattern.IsEnabled=available&&online;
            if(online&&s.External==null&&!wirelessLocator){
                wirelessLocator=true;Pattern.SelectedIndex=1;Locate.IsOn=true;
            }else if(!online){wirelessLocator=false;Locate.IsOn=false;}
        }
        AutoPair.IsEnabled=AutoServe.IsEnabled=available;
        string? owner=id??past?.Id;
        int port=s?.Port??connectionLog.SavedPort(owner);
        bool edit=available&&verified&&!s!.Blocked&&!active;
        if(portOwner!=owner||!edit||!TcpPort.IsKeyboardFocusWithin&&TcpPort.Text.Length==0){
            portOwner=owner;
            TcpPort.Text=port>0?port.ToString():"4441";
        }
        TcpPort.IsEnabled=edit;
        TcpButton.IsEnabled=available&&(active?!server!.IsCancellationRequested:s?.AutoConnect==true);
        TcpButton.Content=active?(server!.IsCancellationRequested?"停止中…":"停止服务"):"启动服务";
        TcpInfo.Text=active?s!.TcpStatus:
            s?.Blocked==true?"USB 地址与配对记录不同，已暂停连接。":
            !bound?"配对需用 USB 数据线连接并选中 LinkW。":
            !verified?"Windows 已配对。请用 USB 核对这只探针的 ID。":
            s!.Paused?"已保留配对记录，点连接可恢复自动重连。":
            s.TcpPaused?"自动启动已暂停，点启动服务可恢复。":
            AutoServe.IsOn?"蓝牙连上后自动监听，USB 和蓝牙可同时在线。":
            "启动本机 TCP 服务后，可用 OpenOCD 调试。";
        if(active&&s!.TcpMode==4&&online)TcpInfo.Text="蓝牙已连接，TCP 正在重试。请核对 LinkW 固件版本。";
        if(active&&s?.Link?.Retries>0)TcpInfo.Text="重传 "+s.Link.Retries+" · "+TcpInfo.Text;
        if(s?.External is RadioState external){
            TcpPort.IsEnabled=ConnectButton.IsEnabled=TcpButton.IsEnabled=false;
            TcpPort.Text=external.Port.ToString();
            TcpButton.Content="CLI 管理";
            TcpInfo.Text="CLI · "+external.TcpStatus;
            if(probe==null)Locate.IsEnabled=Pattern.IsEnabled=false;
        }
        TcpInfo.ToolTip=TcpInfo.Text;
    }

    async void BleDeviceChanged(object sender,SelectionChangedEventArgs e)
    {
        if(listing||working||BleDevice.SelectedItem is not string id||id==selectedWireless)return;
        int n=IndexFor(id);
        if(n<0)return;
        busy=true;Device.SelectedIndex=n;busy=false;
        await Run(()=>SelectDevice(n));
    }

    void StartWireless()
    {
        AutoPair.IsOn=connectionLog.AutoPair;
        AutoServe.IsOn=connectionLog.AutoServe;
        RefreshWireless();
        wirelessTimer.Tick+=CheckWireless;
        Closed+=(_,_)=>{
            wirelessTimer.Stop();
            foreach(var s in sessions.Values){s.Server?.Cancel();s.Close();}
        };
        wirelessTimer.Start();
        StartControlChannel();
    }
    Binding? SavedBinding()
    {
        string? id=selectedWireless??(past?.IsW==true?past.Id:null);
        return id==null?null:Binding.Remembered(id);
    }

    async void ForgetClick(object sender,RoutedEventArgs e)
    {
        if(working||closed||pairing)return;
        var target=SelectedSession?.Target??SavedBinding();
        if(target==null)return;
        await Run(async ()=>{
            if(!Confirm("遗忘蓝牙设备",$"下载器  {target.Id}\n蓝牙地址  {target.Address:X12}\n\n将停止这只下载器的 TCP 服务并断开蓝牙，移除 Windows 配对及本机绑定。请先结束调试和烧写。\n\n保留历史和端口。重新配对需要连接 USB。","遗忘配对"))return;
            await ForgetBle(target);
        });
    }
    async Task ForgetBle(Binding target)
    {
        string id=target.Id;
        sessions.TryGetValue(id,out var s);
        if(s?.External!=null||await Task.Run(()=>GuiChannel.Radio(id))!=null)
            throw new IOException("请先停止这只下载器的 CLI 会话。");
        offered.Add(id); // No automatic re-pair until the next physical USB insertion.
        if(s!=null){
            var ending=s.ServerTask;
            s.Paused=true;
            s.Server?.Cancel();
            s.Close();
            if(ending!=null)await ending;
        }
        using var guard=new Mutex(false,@"Local\LinkW-BLE-"+id,out bool free);
        if(!free)throw new IOException("设备仍在使用，请停止相应会话后重试。");
        await target.Forget();
        if(closed)return;
        sessions.Remove(id);
        Write("已遗忘蓝牙设备 · "+id+"，保留历史和端口。",Level.Success);
        await Scan();
    }

    async void PairClick(object sender,RoutedEventArgs e)
    {
        if(WiredLinkW is Probe usb)await PairUsb(usb);
    }
    async Task PairUsb(Probe usb)
    {
        if(pairing||closed||working||WiredLinkW!=usb||selectedWireless!=usb.Serial||
            SelectedSession is {NeedsPair:false,Target.Verified:true} or {Blocked:true})return;
        offered.Add(usb.Serial);
        pairing=true;
        try{
            await Run(async ()=>{
                if(!Confirm("LinkW 蓝牙配对",$"下载器  {usb.Serial} / {usb.Port}\n蓝牙地址  {usb.LinkWAddress:X12}\n\n请核对设备，并保持 USB 连接。配对后将保存到当前 Windows 用户。","配对"))return;
                Write("LinkW "+usb.Serial+" · 正在配对");
                var target=await Binding.Pair(usb,confirmed:true);
                if(closed)return;
                var saved=await Binding.Known(devices);
                if(closed)return;
                SyncBindings(saved);
                if(!sessions.ContainsKey(target.Id))throw new IOException("Windows 尚未确认配对，请稍后刷新。");
                var s=sessions[target.Id];
                s.NeedsPair=s.Paused=false;
                Write("已保存蓝牙配对 · "+target.Id,Level.Success);
                _=ConnectBle(s);
            });
        }finally{pairing=false;if(!closed)RefreshWireless();}
    }

    async Task ConnectBle(BleSession s)
    {
        if(closed||!s.AutoConnect||s.Opening!=null||s.Online)return;
        s.Close();
        string id=s.Target.Id;
        using var attempt=new CancellationTokenSource(TimeSpan.FromSeconds(18));
        s.Opening=attempt;
        RefreshWireless();
        try{
            var link=await LinkW.Open(s.Target,true,attempt.Token);
            if(closed||s.Opening!=attempt||!s.AutoConnect){link.Dispose();return;}
            if(!link.Online){link.Dispose();throw new IOException("蓝牙连接中断");}
            s.Link=link;s.Error="";
            Remember(id,true,"蓝牙",null);
            _=link.ReadSignal();
            Write("蓝牙已连接 · "+id,Level.Success);
            AutoStartTcp(s);
        }catch(Exception ex){
            if(closed||s.Opening!=attempt)return;
            s.NeedsPair=ex is PairingMissingException;
            if(s.NeedsPair)s.Server?.Cancel();
            string error=ex is OperationCanceledException?"蓝牙连接超时":ex.Message;
            if(s.Error!=error)Write(id+" · "+error+(s.NeedsPair?"":"，稍后自动重连。"),Level.Warning);
            s.Error=error;
            s.RetryAfter=DateTime.UtcNow.AddSeconds(5);
        }finally{
            if(s.Opening==attempt)s.Opening=null;
            if(!closed)RefreshWireless();
        }
    }

    void PauseBle(BleSession s)
    {
        string id=s.Target.Id;
        s.Server?.Cancel();
        s.Paused=true;s.Error="";s.Close();
        Write("蓝牙已断开 · "+id+"，本次运行暂停自动重连。");
        RefreshWireless();
    }
    async void ConnectClick(object sender,RoutedEventArgs e)
    {
        var s=SelectedSession;
        if(working||closed||s==null||!s.Target.Verified||s.NeedsPair||s.Blocked)return;
        if(s.Online||s.Opening!=null||s.AutoConnect&&s.Error.Length!=0){
            if(s.Server!=null&&!Confirm("断开蓝牙","此操作会同时停止这只下载器的 TCP 服务。请先结束正在进行的调试或烧写。","断开"))return;
            PauseBle(s);return;
        }
        s.Paused=false;
        await ConnectBle(s);
    }

    void KeepConnected()
    {
        foreach(var s in sessions.Values){
            if(s.External!=null)continue;
            if(s.Online){_=s.Link!.ReadSignal();AutoStartTcp(s);}
            if(!s.AutoConnect||s.Opening!=null||s.Online)continue;
            if(s.Link!=null){
                s.Close();
                Write("蓝牙掉线 · "+s.Target.Id+"，正在重连。",Level.Warning);
            }
            if(DateTime.UtcNow>=s.RetryAfter)_=ConnectBle(s);
        }
    }

    static IEnumerable<(string,ulong,string)> UsbKeys(IEnumerable<Probe> list)=>
        list.Select(p=>(p.Serial,p.LinkWAddress,p.Port)).OrderBy(p=>p.Serial).ThenBy(p=>p.Port);
    async void CheckWireless(object? sender,EventArgs e)
    {
        if(checkingBle||closed||working||flashing)return;
        checkingBle=true;
        try{
            var current=await Task.Run(()=>Probe.Find().ToArray());
            if(closed||working)return;
            offered.RemoveWhere(id=>!current.Any(p=>p.Serial==id));
            var saved=await Binding.Known(current);
            if(closed||working)return;
            if(!UsbKeys(current).SequenceEqual(UsbKeys(devices))||sessions.Count!=saved.Length||
               saved.Any(b=>!sessions.TryGetValue(b.Id,out var s)||s.Target.Address!=b.Address||s.Target.Verified!=b.Verified))
                await Run(()=>Scan());
            if(closed||working)return;
            if(pendingReadback!=null){
                var target=probe;
                string changed=pendingReadback;
                pendingReadback=null;
                if(target!=null&&target.Serial==changed)await Run(async ()=>{
                    var latest=await Task.Run(target.Read);
                    if(!closed&&probe==target){
                        bool boot=report?.Defaults.EncodeConfig()!=latest.Defaults.EncodeConfig();
                        SyncState(latest,boot?2:0);
                        Write("已同步 CLI 设置 · "+changed);
                    }
                });
            }
            var ids=sessions.Keys.ToArray();
            var external=await Task.Run(()=>ids.ToDictionary(id=>id,id=>GuiChannel.Radio(id)));
            if(closed||working)return;
            foreach(var item in sessions){
                external.TryGetValue(item.Key,out var other);
                if(other!=null&&item.Value.External==null)item.Value.Close();
                item.Value.External=other;
            }
            lastScanError="";
            foreach(var p in current.Where(p=>sessions.ContainsKey(p.Serial)))offered.Add(p.Serial);
            if(AutoPair.IsOn && WiredLinkW is Probe usb && !offered.Contains(usb.Serial) && SelectedSession==null)
                await PairUsb(usb);
        }catch(Exception ex){
            if(!closed&&ex.Message!=lastScanError){
                lastScanError=ex.Message;Write("LinkW · "+ex.Message,Level.Warning);
            }
        }finally{
            checkingBle=false;
            if(!closed&&!working){KeepConnected();RefreshWireless();}
        }
    }

    void WirelessOptionsChanged(object sender,RoutedEventArgs e)
    {
        connectionLog.AutoPair=AutoPair.IsOn;
        connectionLog.AutoServe=AutoServe.IsOn;
        SaveConnections();
        if(sender==AutoPair&&AutoPair.IsOn&&WiredLinkW!=null)offered.Remove(WiredLinkW.Serial);
        if(sender==AutoServe&&AutoServe.IsOn){
            foreach(var s in sessions.Values){
                s.TcpPaused=false;
                if(s.Online)AutoStartTcp(s);
            }
        }
        RefreshWireless();
    }

    void AutoStartTcp(BleSession s)
    {
        if(!closed&&AutoServe.IsOn&&!s.TcpPaused&&s.AutoConnect&&s.Server==null)
            s.ServerTask=Serve(s,s.Port);
    }

    async void TcpClick(object sender,RoutedEventArgs e)
    {
        var s=SelectedSession;
        if(working||s==null)return;
        if(s.Server!=null){
            s.TcpPaused=true;
            s.Server.Cancel();
            RefreshWireless();
            return;
        }
        if(!s.AutoConnect)return;
        if(!int.TryParse(TcpPort.Text,out int port)||port<1||port>65535){
            Write("TCP 端口应为 1 至 65535。",Level.Warning);TcpPort.Focus();return;
        }
        if(connectionLog.Reserved(s.Target.Id,port)||sessions.Values.Any(other=>other!=s&&other.Port==port)){
            Write("端口 "+port+" 已由其他下载器保留，请换一个端口。",Level.Warning);
            TcpPort.Focus();return;
        }
        await (s.ServerTask=Serve(s,port));
    }

    async Task Serve(BleSession s,int port)
    {
        var target=s.Target;
        using var stop=new CancellationTokenSource();
        s.Server=stop;s.TcpPaused=false;s.TcpStatus="正在等待无线连接…";
        void Status(string line)=>Dispatcher.InvokeAsync(()=>{
            if(closed||s.Server!=stop||stop.IsCancellationRequested)return;
            Write(line);
            s.TcpStatus=line.Substring(target.Id.Length).Trim();
            RefreshWireless();
        });
        try{
            using var owner=new Mutex(false,@"Local\LinkW-BLE-"+target.Id,out bool created);
            if(!created)throw new IOException("该下载器已有 TCP 或 CLI 会话。");
            if(port!=s.Port){
                s.Port=port;
                connectionLog.ChangePort(target.Id,port);
                SaveConnections();
            }
            RefreshWireless();
            await Task.Run(()=>WirelessCommands.Watch(target,port,stop.Token,Status,()=>s.Link!,mode=>s.TcpMode=mode));
        }catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        catch(Exception ex){
            if(!closed&&!stop.IsCancellationRequested){
                s.TcpPaused=true;
                Write($"TCP · {target.Id} · {port} · {ex.Message}",Level.Error);
            }
        }finally{
            s.Server=null;s.TcpMode=0;
            if(!closed){RefreshWireless();Write("TCP 服务已停止 · "+target.Id);}
        }
    }
}
