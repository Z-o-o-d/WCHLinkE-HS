using System.Windows.Media.Imaging;

namespace LinkEGui;

// Included only with -p:GuiSmoke=true. No output, reset, flash or IAP commands.
public sealed partial class MainWindow
{
    async Task Snapshot(string name)
    {
        await Task.Delay(400);
        Layout.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(Layout.ActualWidth),(int)Math.Ceiling(Layout.ActualHeight),
            96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var drawing=visual.RenderOpen())
            drawing.DrawRectangle(new VisualBrush(Layout),null,new Rect(0,0,Layout.ActualWidth,Layout.ActualHeight));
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
        Device.ItemsSource=new[]{"A1B2C3D4E5"};Device.SelectedIndex=0;
        Locate.IsOn=true;Led.Opacity=1;DeviceState.Text="●  已连接";
        HeaderVersion.Text="固件 v2.1.0";Meta.Text="LinkE-HS     |     COM7";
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
    async partial void RunGuiChecks()
    {
        try{
            App.SetTheme(false);Render(view);PaintLogs();
            await Task.Delay(700);
            if(working||DeviceState.Text=="正在扫描"||LinkE.Probe.Find().Any() && probe==null)throw new Exception("No startup scan: "+string.Join(" / ",history));
            if(probe!=null){
                var current=probe.Read();
                if(SpeedLabel.Text!=(current.HighSpeed?"USB HS":"USB FS")||current.Current.EncodeConfig()!=state[0].ToOutputs().EncodeConfig())
                    throw new Exception("Readback");
                if(current.SupportsLocator && (!Locate.IsOn||Pattern.SelectedIndex!=1))throw new Exception("Locator");
                Write("当前输出及上电配置已读取，PC8 采样"+(current.PinHigh?"高":"低")+"。",Level.Success);
            }
            await CheckWheel();
            await Snapshot("Connected");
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
            var result=$"PASS · {probe} · {report} · {ChipDetector.Rows().Count()} IDs · filter · {devices.Count} devices · wheel";
            await DocumentationExample();
            File.WriteAllText("checks.txt",result);
        }catch(Exception ex){File.WriteAllText("checks.txt",ex.ToString());Environment.ExitCode=1;}
        finally{Close();}
    }
}
