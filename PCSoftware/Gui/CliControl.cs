#nullable enable
using System.Threading;
using LinkE.Wireless;
namespace LinkEGui;

public sealed partial class MainWindow
{
    string? pendingReadback;
    async void StartControlChannel()
    {
        using var lifetime=new CancellationTokenSource();
        void Stop(object? sender,EventArgs args)=>lifetime.Cancel();
        Closed+=Stop;
        try{await GuiChannel.Listen(ControlRequest,lifetime.Token);}
        catch(Exception ex){if(!closed)Write("CLI 同步 · "+ex.Message,Level.Warning);}
        finally{Closed-=Stop;}
    }

    string RuntimeJson()=>GuiChannel.Json(new RuntimeState{
        Selected=probe?.Serial??selectedWireless??past?.Id,Interface=Mode,Locator=Locate.IsOn?Pattern.SelectedIndex+1:0,
        Radios=sessions.Values.Select(s=>new RadioState{
            Id=s.Target.Id,State=s.State,Online=s.Online,Paused=s.Paused,Port=s.Port,
            Rssi=s.Link?.Rssi,Retries=s.Link?.Retries??0,Serving=s.Server!=null,TcpMode=s.TcpMode,TcpStatus=s.Server==null?"":s.TcpStatus
        }).ToArray()
    });

    // Listen resumes on the dispatcher. Only management commands are accepted.
    async Task<string> ControlRequest(string[] a)
    {
        if(a.Length==1&&a[0]=="runtime")return RuntimeJson();
        if(a.Length==2&&a[0]=="readback"){
            if(probe?.Serial==a[1])pendingReadback=a[1];
            return "OK";
        }
        if(working||closed||flashing)throw new IOException("GUI 正在执行操作，请稍后重试。");
        if(a.Length<2)throw new ArgumentException("缺少 ID。");
        string id=a[1].ToUpperInvariant();
        switch(a[0]){
            case "detected" when a.Length==3&&buses.Contains(a[2]):
                if(connectionLog.RememberInterface(id,a[2]))SaveConnections();
                if((probe?.Serial??selectedWireless)==id)Bus.SelectedItem=a[2];
                return "OK";
            case "options" when a.Length==3:
                connectionLog.SetOption(a[1],a[2]);
                AutoPair.IsOn=connectionLog.AutoPair;AutoServe.IsOn=connectionLog.AutoServe;
                WirelessOptionsChanged(a[1]=="auto-pair"?AutoPair:AutoServe,new RoutedEventArgs());
                return "OK";
            case "forget-ble" when a.Length==3&&a[2]=="--yes":
                var binding=sessions.TryGetValue(id,out var chosen)?chosen.Target:LinkE.Wireless.Binding.Remembered(id);
                if(binding==null)throw new IOException("没有该 LinkW 的蓝牙绑定。");
                LockUi(true);
                try{await ForgetBle(binding);}
                finally{if(!closed)LockUi(false);}
                return "OK";
            case "forget" when a.Length==2:
                if(!connectionLog.Contains(id))throw new IOException("没有该历史记录。");
                RemoveHistory(id);return "OK";
            case "clear" when a.Length==2&&a[1]=="--yes":
                RemoveHistory(null);return "OK";
            case "select" when a.Length==2:
                int n=IndexFor(id);
                if(n<0)throw new IOException("下载器不在列表中。");
                busy=true;Device.SelectedIndex=n;busy=false;
                await Run(()=>SelectDevice(n));
                if((probe?.Serial??selectedWireless??past?.Id)!=id)throw new IOException("选择失败。");
                return id;
            case "locator" when a.Length==3&&int.TryParse(a[2],out int pattern)&&pattern>=0&&pattern<=3:
                if(!Locate.IsEnabled||(probe?.Serial??selectedWireless)!=id)throw new IOException("请先选中已连接的下载器。");
                if(pattern!=0)Pattern.SelectedIndex=pattern-1;
                Locate.IsOn=pattern!=0;
                return id;
        }
        sessions.TryGetValue(id,out var s);
        if(a[0]=="port"&&a.Length==3&&int.TryParse(a[2],out int port)){
            if(s?.Server!=null)throw new IOException("请先停止该设备的服务。");
            if(sessions.Values.Any(other=>other!=s&&other.Port==port))throw new IOException("该端口已分配。");
            connectionLog.ChoosePort(id,port);
            if(s!=null)s.Port=port;
            portOwner=null;RefreshWireless();
            return port.ToString();
        }
        if(s==null||!s.Target.Verified||s.Blocked||a.Length!=2)throw new IOException("未找到已核对的蓝牙设备。");
        switch(a[0]){
            case "connect":
                if(s.NeedsPair)throw new IOException("请先通过 USB 重新配对。");
                s.Paused=false;_=ConnectBle(s);break;
            case "disconnect":PauseBle(s);break;
            case "start":
                if(!s.AutoConnect)throw new IOException("请先恢复蓝牙连接。");
                if(s.Server==null)s.ServerTask=Serve(s,s.Port);
                if(s.Server==null)throw new IOException("TCP 服务启动失败，请检查端口与 CLI 占用。");
                break;
            case "stop":
                s.TcpPaused=true;s.Server?.Cancel();break;
            default:throw new ArgumentException("未知操作。");
        }
        RefreshWireless();
        return RuntimeJson();
    }
}
