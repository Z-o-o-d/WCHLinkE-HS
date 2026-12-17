using LinkE.Wireless;
using System.Windows.Media.Imaging;
using Binding=LinkE.Wireless.Binding;

namespace LinkEGui;

// Included only with -p:GuiSmoke=true. No output, reset, flash or IAP commands.
public sealed partial class MainWindow
{
    readonly string testLog=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"history-smoke.xml");
    partial void PrepareChecks()
    {
        if(File.Exists(testLog))File.Delete(testLog);
        connectionLog=new ConnectionLog(testLog);
    }

    async Task<string> CheckHistory()
    {
        string oldId=probe?.Serial??selectedWireless??past?.Id;
        int imported=connectionLog.All.Count();
        await CaptureDropdown("Selector");
        App.SetTheme(true);
        await CaptureDropdown("SelectorDark");
        App.SetTheme(false);
        var options=Device.Items.Cast<DeviceOption>().ToArray();
        int live=options.TakeWhile(r=>!r.History).Count();
        if(live>0&&live<options.Length){
            int n=Device.SelectedIndex;
            if(n==live-1){
                Device.StepWheel(-120);
                if(Device.SelectedIndex!=live||InControl)throw new Exception("Wheel failed to cross divider");
                Device.StepWheel(120);
                for(int i=0;i<100&&working;i++)await Task.Delay(50);
                if(Device.SelectedIndex!=n||working)throw new Exception("Wheel failed to return");
            }
        }
        if(options.Skip(live).Any(r=>!r.History)||options.Count(r=>r.Divider)!=(live!=0&&options.Length>live?1:0))
            throw new Exception("Incorrect history divider");
        string dummy="FFF0000003";
        Remember(dummy,true,"蓝牙","test");
        Remember(dummy,true,"USB · COM88",null);
        var saved=new ConnectionLog(testLog);
        saved.Load();
        const string other="FFF0000004";
        int firstPort=saved.SavedPort(dummy);
        Remember(other,true,"蓝牙",null);
        int secondPort=connectionLog.SavedPort(other);
        if(firstPort<1||secondPort<1||firstPort==secondPort)throw new Exception("TCP port allocation");
        connectionLog.ChangePort(dummy,32123);
        connectionLog.AutoPair=true;connectionLog.AutoServe=false;
        connectionLog.Save();
        saved.Load();
        if(saved.SavedPort(other)!=secondPort||saved.Allocate(dummy,new[]{secondPort})!=32123||
            !saved.Reserved(other,32123)||!saved.AutoPair||saved.AutoServe)
            throw new Exception("Port history / options");
        connectionLog.Forget(other);
        connectionLog.AutoPair=false;connectionLog.AutoServe=true;
        connectionLog.Save();
        if(saved.All.Single(x=>x.Id==dummy).Version!="test")throw new Exception("Missing metadata");
        RebuildNames();
        Device.SelectedIndex=IndexFor(dummy);
        if(past?.Id!=dummy||probe!=null||Read.IsEnabled||WriteButton.IsEnabled||EnterButton.IsEnabled||
           Locate.IsEnabled||SpeedLabel.Text!="USB 未连接"||BleLabel.Text!="蓝牙 未配对"||
           !Equals(BleBadge.Background.ToString(),SpeedBadge.Background.ToString()))throw new Exception("Offline history controls");
        await Snapshot("Historic");
        HeaderLinks(true,false,true,"已连接");
        if(BleLabel.Text!="蓝牙 已连接"||BleBadge.Background.ToString()!="#FF094528")throw new Exception("BLE badge");
        RemoveHistory(dummy);
        saved.Load();
        if(past!=null||IndexFor(dummy)!=-1||saved.Contains(dummy)||saved.All.Count()!=imported)throw new Exception("Forget selected");
        RemoveHistory(null);
        saved.Load();
        if(offline.Count!=0||saved.All.Any()||Device.Items.Count!=OfflineStart)throw new Exception("Clear history");
        await Run(()=>Scan(oldId));
        return $"history {imported} IDs · offline selection · delete/clear · badges · TCP ports · auto options";
    }
    async Task CaptureDropdown(string name)
    {
        if(Device.Items.Count==0)return;
        Device.IsDropDownOpen=true;
        await Task.Delay(150);
        var popup=(Popup)Device.Template.FindName("PART_Popup",Device);
        await Snapshot(name,(FrameworkElement)popup.Child);
        Device.IsDropDownOpen=false;
    }

    async Task Snapshot(string name,FrameworkElement capture=null)
    {
        await Task.Delay(400);
        var source=capture??Layout;
        source.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(source.ActualWidth),(int)Math.Ceiling(source.ActualHeight),
            96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var drawing=visual.RenderOpen())
            drawing.DrawRectangle(new VisualBrush(source),null,new Rect(0,0,source.ActualWidth,source.ActualHeight));
        bmp.Render(visual);
        using var stream=File.Create(Path.GetFullPath(name+".png"));
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));enc.Save(stream);
    }

    // Keep serial numbers, local firmware builds and private board data out of README.
    async Task DocumentationExample()
    {
        heartbeat.Stop();StopLocator();probe=null;
        Layout.IsHitTestVisible=false;
        App.SetTheme(false);Render(view);PaintLogs();
        await Task.Delay(150);
        busy=true;
        BleBadge.Visibility=Visibility.Collapsed;
        Device.ItemsSource=new[]{new DeviceOption("A1B2C3D4E5","USB · COM7")};Device.SelectedIndex=0;
        Locate.IsOn=true;Led.Opacity=1;DeviceState.Text="●  已连接";
        HeaderVersion.Text="固件 v2.1.0";Meta.Text="LinkE-HS     |     COM7";
        FirmwareName.Text="LinkE-HS  ·  SWD / JTAG / SDI";StockMenu.Visibility=Visibility.Visible;
        CountIap.Text="IAP 设备  0";VersionNow.Text=VersionNext.Text="v2.1.0";
        UpgradeTip.Text="确认写入后自动进入 IAP，仅更新探针。";
        Bus.SelectedIndex=1;
        SyncState(new ProbeState{Current=new Outputs{Route=ResetRoute.MCU},Defaults=new Outputs{Route=ResetRoute.Manual},
            SupportsHighZ=true,SupportsResetDrive=true,SupportsLocator=true,SupportsResetPullUp=true,HighSpeed=true,PinHigh=true},0,true);
        Signals.Opacity=PinCard.Opacity=1;
        foreach(var item in live)item.IsEnabled=true;
        foreach(var item in settings)item.IsEnabled=true;
        foreach(var item in actionButtons)item.IsEnabled=true;
        EnableResetSelectors(true);
        Device.IsEnabled=Pattern.IsEnabled=Locate.IsEnabled=Pulse.IsEnabled=Read.IsEnabled=EnterButton.IsEnabled=WriteButton.IsEnabled=StockMenu.IsEnabled=true;
        Ids.Text="0x00000410";Candidate.Text=ChipDetector.Lookup("ARM-SWD",Ids.Text);
        history.Clear();PaintLogs();
        Write("已连接 A1B2C3D4E5 / COM7 · 蓝灯双闪",Level.Success);
        Write("ARM-SWD 读取目标芯片 ID");
        Write("ARM-SWD Chip ID  0x00000410",Level.Success);
        Write(Candidate.Text);
        await Snapshot("Guide");
        if(PinCard.ActualWidth<DetectCard.ActualWidth || PinCard.ActualWidth>DetectCard.ActualWidth*1.35)
            throw new Exception("Card width imbalance");
    }
    async Task CheckWheel()
    {
        if(probe==null)return;
        var saved=probe.Read();
        int start=Device.SelectedIndex;
        if(devices.Count>1){
            int next=start==0?1:start-1;
            async Task Switch(int n){
                Device.StepWheel(n>Device.SelectedIndex?-120:120);
                for(int retry=0;retry<100&&working;retry++)await Task.Delay(50);
                if(working || probe!=devices[n] || Device.SelectedIndex!=n)throw new Exception("Device wheel");
                if(report?.SupportsLocator==true && (!Locate.IsOn || Pattern.SelectedIndex!=1))throw new Exception("Locator");
            }
            await Switch(next);
            await Switch(start);
        }
        var old=state[1] with {};
        var originalReport=report!;
        // Exercise both editable controls on the draft only, including legacy probes.
        report=new ProbeState{SupportsHighZ=true,SupportsResetDrive=true,SupportsResetPullUp=true,PinHigh=saved.PinHigh};
        state[1]=new Config{Route=0,Drive=0};
        Render(1);
        var r=routeBoxes[1];var d=driveBoxes[1];
        r.StepWheel(120);r.StepWheel(-60);
        if(state[1].Route!=0)throw new Exception("Wheel limit / fractional delta");
        r.StepWheel(-60);d.StepWheel(-120);
        if(state[1].Route!=1||state[1].Drive!=1)throw new Exception("Draft wheel");
        d.StepWheel(-120);r.StepWheel(-120);
        if(state[1].Drive!=2||state[1].Route!=2)throw new Exception("Last item");
        state[1].DebugZ=true;Render(1);d.StepWheel(120);
        if(d.IsEnabled||state[1].Drive!=2)throw new Exception("High-Z lock");
        r.StepWheel(240);d.StepWheel(120);
        if(!d.IsEnabled||state[1].Drive!=1||state[1].Route!=0)throw new Exception("Manual mode");
        report=originalReport;state[1]=old;Render(0);
        var after=probe!.Read();
        if(after.Current.EncodeConfig()!=saved.Current.EncodeConfig()||after.Defaults.EncodeConfig()!=saved.Defaults.EncodeConfig())
            throw new Exception("Draft changed hardware");
    }
    async Task<string> CheckBluetooth()
    {
        // Opt-in: exercise the selected, already bound USB LinkW. Never initiate pairing.
        bool liveBle=Environment.GetCommandLineArgs().Contains("--ble-live");
        string result="Windows bond filter · offline list · USB pairing gate";
        var usb=WiredLinkW;
        var current=SelectedSession;
        if(liveBle){
            if(usb==null||current==null||!BleDevice.IsEnabled||!ConnectButton.IsEnabled)
                throw new Exception("Select a paired USB LinkW for --ble-live");
            await ConnectBle(current);
            if(!current.Online||!Equals(ConnectButton.Content,"断开"))throw new Exception("GATT: "+current.Error);
            var link=current.Link;
            var listener=current.Server;
            for(int i=0;i<100&&(current.TcpMode!=1||link.Rssi==null);i++)await Task.Delay(100);
            RefreshWireless();
            if(!Read.IsEnabled||!ReadBle.IsEnabled||!ForgetButton.IsEnabled)throw new Exception("Dual link commands");
            await Snapshot("BleConnected");
            // Simulate the two Windows inventory changes without toggling power.
            // Keep the real paired GATT object and real TCP listener under test.
            await Run(async ()=>{
                var detached=devices.Where(p=>p.Serial!=usb.Serial).ToArray();
                var bindings=sessions.Values.Select(s=>s.Target).ToArray();
                SetInventory(detached,iapCount,bindings);
                int i=IndexFor(usb.Serial);
                busy=true;Device.SelectedIndex=i;busy=false;
                await SelectDevice(i);
            });
            if(probe!=null||Read.IsEnabled||!ReadBle.IsEnabled||current!=SelectedSession||current.Link!=link||
               current.Server!=listener||current.TcpMode!=1)throw new Exception("Simulated USB removal interrupted BLE or TCP");
            await Task.Delay(1600);
            await Snapshot("BleOnly");
            await Run(()=>Scan());
            if(current!=SelectedSession||current.Link!=link||current.Server!=listener||probe?.Serial!=usb.Serial||!InControl)
                throw new Exception("USB refresh dropped BLE");
            for(int i=0;i<50&&current.TcpMode!=1;i++)await Task.Delay(100);
            if(current.Server==null||current.TcpMode!=1||current.Link!=link)throw new Exception("USB suppressed TCP or re-opened BLE");
            TcpClick(TcpButton,null);
            for(int i=0;i<50&&current.Server!=null;i++)await Task.Delay(100);
            if(current.Server!=null||!current.Online||current.Link!=link)throw new Exception("Stopping TCP dropped BLE");
            ConnectClick(ConnectButton,null);
            await Task.Delay(2300);
            await Run(()=>Scan());
            KeepConnected();
            if(current.Link!=null||current.Opening!=null||!current.Paused||!InControl||
                !Equals(ConnectButton.Content,"连接"))throw new Exception("Unexpected automatic reconnect");
            await Snapshot("BlePaused");
            ConnectClick(ConnectButton,null);
            for(int i=0;i<205&&current.Opening!=null;i++)await Task.Delay(100);
            if(!current.Online||current.Paused)throw new Exception("Manual reconnect: "+current.Error);
            result+=" · live BLE · parallel USB/TCP · simulated USB removal/return · TCP stop · pause/resume";
        }

        // Add a disconnected probe in memory only. Never attempt radio access to this test ID.
        var dummy=new Binding("FFF0000001",0x112233445501);
        var dummy2=new Binding("FFF0000002",0x112233445502);
        var saved=(await Binding.Known(devices)).Concat(new[]{dummy,dummy2}).ToArray();
        var history=new[]{dummy,dummy2};
        var resolved=Binding.Resolve(history,new[]{(dummy.Address,""),(0x112233445503UL,"LinkW-BLE 112233445503"),(0x112233445504UL,"other")},devices);
        if(resolved.Length!=2||resolved[0].Id!=dummy.Id||!resolved[0].Verified||resolved[1].Verified||
           Binding.Resolve(history,Array.Empty<(ulong,string)>(),devices).Length!=0)
            throw new Exception("Windows bond filtering");
        var wired=devices.ToArray();
        string oldId=probe?.Serial??selectedWireless;
        await Run(async ()=>{
            SetInventory(wired,iapCount,saved);
            int n=IndexFor(oldId);
            if(n>=0){
                busy=true;Device.SelectedIndex=n;busy=false;
                await SelectDevice(n);
            }
        });
        if(usb!=null&&(Device.Items.Count!=wired.Length+wirelessOnly.Count+offline.Count+(iapCount==1?1:0)||
            BleDevice.Items.Cast<string>().Count(id=>id==usb.Serial)!=1))throw new Exception("Duplicate LinkW");
        BleDevice.SelectedItem=dummy.Id;
        if(probe!=null||!Device.IsEnabled||!BleDevice.IsEnabled||!ConnectButton.IsEnabled||
           !ForgetButton.IsEnabled||PairButton.IsEnabled||EnterButton.IsEnabled||WriteButton.IsEnabled||Read.IsEnabled||
           SelectedSession?.Target.Id!=dummy.Id||Device.SelectedIndex!=IndexFor(dummy.Id))
            throw new Exception("Offline selection / USB controls");
        if(liveBle&&!current.Online)throw new Exception("Selecting another ID disconnected USB LinkW BLE");
        var a=sessions[dummy.Id];var b=sessions[dummy2.Id];
        // Exercise the observers without radios. With no borrowed BLE links they cannot listen.
        AutoStartTcp(a); AutoStartTcp(b);
        if(a.Server==null||b.Server==null||a.Port==b.Port||TcpPort.Text!=a.Port.ToString())
            throw new Exception("Per-ID TCP workers");
        TcpClick(TcpButton,null);
        for(int i=0;i<40&&a.Server!=null;i++)await Task.Delay(50);
        AutoStartTcp(a);
        if(a.Server!=null||!a.TcpPaused||b.Server==null)throw new Exception("Stop must stay per ID");
        b.Server.Cancel();
        for(int i=0;i<40&&b.Server!=null;i++)await Task.Delay(50);
        PauseBle(SelectedSession);
        await Snapshot("BleOffline");
        Device.SelectedIndex=IndexFor(dummy2.Id);
        if(!Equals(BleDevice.SelectedItem,dummy2.Id)||!SelectedSession.AutoConnect)throw new Exception("Per-ID selection");
        await Run(async ()=>{
            SetInventory(Array.Empty<Probe>(),0,new[]{dummy,dummy2});
            busy=true;Device.SelectedIndex=0;busy=false;
            await SelectDevice(0);
        });
        if(!Device.IsEnabled||!SelectedSession.Paused||PairButton.IsEnabled||!BleDevice.IsEnabled)
            throw new Exception("Saved-only inventory");
        if(usb!=null){
            await Run(async ()=>{
                SetInventory(new[]{usb},0,Array.Empty<Binding>());
                busy=true;Device.SelectedIndex=0;busy=false;
                await SelectDevice(0);
            });
            if(!PairButton.IsEnabled||ConnectButton.IsEnabled||TcpButton.IsEnabled)throw new Exception("USB pairing gate");
            await Snapshot("BlePair");
        }
        await Run(()=>Scan(oldId));
        return result;
    }
    async Task CheckIsp()
    {
        MaintenanceTab(IspTab,null);
        if(BlePane.Visibility==Visibility.Visible||ManagePane.Visibility==Visibility.Visible||
           IspPane.Visibility!=Visibility.Visible||!IspReadButton.IsEnabled)
            throw new Exception("ISP navigation");
        void Reject(Action f){
            try{f();}catch(IOException){return;}catch(InvalidDataException){return;}
            throw new Exception("Unsafe ISP input accepted");
        }
        foreach(var chip in new[]{"CH32V208GBU","CH32V305FBP"}){
            var target=new LinkE.Wireless.LinkWIsp.Chip{
                Name=chip,Path="unit-test",Uid="0000000000000001",Options=Enumerable.Repeat((byte)255,12).ToArray()
            };
            Reject(()=>IspPackage.Guard(target,target));
            target.Options[0]=0xa5;target.Options[1]=0x5a;
            IspPackage.Guard(target,target);
            target.Options[9]=0;
            Reject(()=>IspPackage.Guard(target,target));
            var file=chip=="CH32V208GBU"?"LinkW/LinkW-BLE-CH32V208-WCHISP.hex":"LinkE-HS-CH32V305-WCHISP.hex";
            if(!File.Exists(file))continue;
            var pkg=new IspPackage(target);
            var hex=File.ReadAllBytes(file);
            var app=File.ReadAllBytes(target.IsW?"LinkW/LinkW-BLE.bin":"LinkE-HS.bin");
            Reject(()=>IspPackage.CheckImage(hex,app,!target.IsW));
            hex[32]^=1;
            Reject(()=>IspPackage.CheckImage(hex,app,target.IsW));
        }
        Reject(()=>IspPackage.Result("{\"Status\":\"Fail\",\"Code\":5}",0,"UID"));
        foreach(var code in new[]{5,12,14}){
            string output=(code==5?"Deprotect succeed\n":"")+"{\"Status\":\"Fail\",\"Code\":"+code+"}";
            try{IspPackage.Result(output,0,"下载");throw new Exception("Invalid ISP success");}
            catch(IspRecovery ex) when(code==5&&ex.Reinsert||code==12&&!ex.Reinsert){}
            catch(IOException ex) when(code==14&&ex is not IspRecovery){}
        }
        Reject(()=>IspPackage.Result("",0,"校验"));
        IspPackage.Result("{\"Status\":\"Finished\",\"Code\":0}",0,"校验");
        if(IspPackage.Result("Device UID:12-34-56-78-90-AB-CD-EF",0,"UID")!="1234567890ABCDEF")
            throw new Exception("UID parser");
        if(Environment.GetCommandLineArgs().Contains("--isp-read")){
            await InspectIsp(false);
            if(IspUid.Text.Length!=16 || !history.Any(x=>x.ToString().Contains("只读核对通过")))
                throw new Exception(IspTip.Text);
        }
        await Snapshot("Isp");
        IspGuideButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var opened=guide??throw new Exception("No ISP guide");
        IspGuideButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(opened!=guide||opened.HexName.Text!=IspPackage.LinkWHexName||
           !Equals(opened.CopyPath.ToolTip,IspPackage.LinkWHexPath))throw new Exception("Wrong ISP guide or file");
        await Snapshot("IspGuide",opened.GuideLayout);
        App.SetTheme(true);
        OpenGuide("0000000000000001",true);
        if(!opened.PathHint.Text.Contains("0000000000000001"))throw new Exception("Missing retry UID");
        await Snapshot("IspGuideDark",opened.GuideLayout);
        App.SetTheme(false);
        opened.Close();
        if(guide!=null)throw new Exception("ISP guide did not close");
        if(IspPane.ActualHeight>187)throw new Exception("ISP height");
    }
    async partial void RunGuiChecks()
    {
        try{
            App.SetTheme(false);Render(view);PaintLogs();
            wirelessTimer.Stop(); // Smoke runs never initiate pairing.
            await Task.Delay(700);
            if(working||DeviceState.Text=="正在扫描"||LinkE.Probe.Find().Any() && probe==null)throw new Exception("No startup scan: "+string.Join(" / ",history));
            if(probe!=null){
                var current=probe.Read();
                if(SpeedLabel.Text!=(current.HighSpeed?"USB HS":"USB FS")||current.Current.EncodeConfig()!=state[0].ToOutputs().EncodeConfig())
                    throw new Exception("Readback");
                if(current.SupportsLocator && (!Locate.IsOn||Pattern.SelectedIndex!=1))throw new Exception("Locator");
                Write("当前输出及上电配置已读取，PC8 采样"+(current.PinHigh?"高":"低")+"。",Level.Success);
            }
            if(WiredLinkW!=null){
                if(StockMenu.Visibility!=Visibility.Collapsed || !FirmwareName.Text.StartsWith("LinkW-BLE"))
                    throw new Exception("LinkW stock menu");
                if(File.Exists("LinkW/LinkW-BLE.bin")){
                    Firmware.ReadLinkW(out var version);
                    if(VersionNext.Text!=version || !WriteButton.IsEnabled)throw new Exception("LinkW version");
                }
            }
            for(int i=0;i<12;i++)if(await Task.Run(()=>GuiChannel.Ask("runtime"))==null)throw new Exception("IPC repeated read");
            var snapshot=await Task.Run(()=>GuiChannel.Ask("runtime"));
            if(snapshot==null||!snapshot.Contains("Selected"))throw new Exception("CLI management unavailable");
            await Task.Run(()=>GuiChannel.Ask("options","auto-pair","on"));
            if(!AutoPair.IsOn)throw new Exception("CLI > GUI auto-pair");
            await Task.Run(()=>GuiChannel.Ask("options","auto-pair","off"));
            if(AutoPair.IsOn)throw new Exception("CLI > GUI settings");
            await CheckWheel();
            await Snapshot("Connected");
            if(probe!=null){
                OpenProbeLog(ProbeLogButton,null);
                await Task.Delay(800);
                var logWindow=logWindows[probe.Serial];
                var contents=(DockPanel)logWindow.Content;
                var textBox=contents.Children.OfType<TextBox>().Single();
                if(!textBox.Text.Contains("MI_04")&&report!=null&&WiredLinkW!=null)
                    throw new Exception("Missing device log: "+textBox.Text);
                OpenProbeLog(ProbeLogButton,null);
                if(logWindows.Count!=1)throw new Exception("Duplicate device log");
                logWindow.Close();
                if(logWindows.Count!=0)throw new Exception("Device log close");
            }
            MaintenanceTab(BleTab,null);
            await Snapshot("Bluetooth");
            if(!MonitorButton.IsEnabled||BlePane.Visibility!=Visibility.Visible||ManagePane.Visibility!=Visibility.Collapsed||
               !int.TryParse(TcpPort.Text,out int displayed)||displayed<1||BlePane.ActualHeight>185||!AutoServe.IsOn||AutoPair.IsOn)throw new Exception("Bluetooth layout: "+BlePane.ActualHeight+" · "+TcpPort.Text);
            if(WiredLinkW!=null && !Equals(BleDevice.SelectedItem,probe.Serial))throw new Exception("Wrong BLE selection");
            var bleChecks=await CheckBluetooth();
            var logChecks=await CheckHistory();
            await CheckIsp();
            MaintenanceTab(ManageTab,null);
            if(ManagePane.Visibility!=Visibility.Visible||BlePane.Visibility!=Visibility.Collapsed)throw new Exception("Maintenance tabs");
            if(!ChipDetector.Rows().Any())throw new Exception("No IDs");
            Write("日志样式检查 · INFO");
            Write("日志样式检查 · SUCCESS",Level.Success);
            Write("日志样式检查 · WARNING",Level.Warning);
            Write("日志样式检查 · ERROR",Level.Error);
            await Snapshot("LogColors");
            foreach(var pair in filters)pair.Value.IsChecked=pair.Key==Level.Error;
            PaintLogs();
            if(history.Count(VisibleEntry)!=1||Log.Children.Count!=1)throw new Exception("Filter");
            await Snapshot("Filtered");
            foreach(var filter in filters.Values)filter.IsChecked=true;
            PaintLogs();
            SetSpeed(false);
            await Snapshot("FsStyle");
            App.SetTheme(true);Render(view);PaintLogs();
            if(report!=null)SetSpeed(report.HighSpeed);
            await Snapshot("Dark");
            var result=$"PASS IPC · {probe} · {report} · {ChipDetector.Rows().Count()} IDs · filter · {devices.Count} devices · wheel · ISP guide · ISP guard · maintenance · bluetooth · {bleChecks} · {logChecks}";
            await DocumentationExample();
            File.WriteAllText("checks.txt",result);
        }catch(Exception ex){File.WriteAllText("checks.txt",ex.ToString());Environment.ExitCode=1;}
        finally{Close();}
    }
}
