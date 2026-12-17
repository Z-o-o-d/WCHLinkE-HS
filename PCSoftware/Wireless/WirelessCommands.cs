using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace LinkE.Wireless;

internal static class WirelessCommands
{
    public static async Task<int> Run(string[] args)
    {
        string op=args.Length>1?args[1]:"select";
        string id=args.Length>2?args[2]:"";
        if(op=="isp"&&args.Length==2)return LinkWIsp.Identify();
        if(op=="iap" && args.Length==3){
            var device=Binding.Usb(id)??throw new IOException("未找到指定的有线 LinkW。");
            device.EnterLinkWIap();
            Console.WriteLine("LinkW 已进入原厂 IAP，请勿写入 LinkE 镜像。");
            return 0;
        }
        if(op=="forget"){
            if(args.Length!=4||args[3]!="--yes"||!(id.Length==10||id.Length==12)||!id.All(Uri.IsHexDigit))
                throw new ArgumentException("遗忘会停止所选下载器的服务并移除 Windows 配对。确认后使用 linkectl ble forget ID --yes。");
            id=id.ToUpperInvariant();
            if(GuiChannel.Ask("forget-ble",id,"--yes")==null){
                using var guard=new Mutex(false,@"Local\LinkW-BLE-"+id,out bool free);
                if(!free)throw new IOException("请先停止该设备的 CLI 服务。");
                var chosen=(await Binding.Known(Probe.Find().ToArray())).SingleOrDefault(b=>b.Id==id)??Binding.Remembered(id);
                if(chosen==null)throw new IOException("没有该 LinkW 的蓝牙绑定。");
                await chosen.Forget();
            }
            Console.WriteLine("已遗忘蓝牙设备 "+id+"，保留历史和端口。");
            return 0;
        }
        if(op=="pair" && args.Length==3){
            var usb=Binding.Usb(id)??throw new IOException("未找到匹配的 USB LinkW-BLE。");
            var paired=await Binding.Pair(usb);
            Console.WriteLine("已配对 "+paired.Id);
            return 0;
        }
        if(op=="locate" && args.Length==5 && byte.TryParse(args[3],out byte flashes) && flashes>=1 && flashes<=3 &&
           int.TryParse(args[4],out int seconds) && seconds>=1 && seconds<=300){
            var binding=await Binding.Find(id)??throw new IOException("未绑定该设备。");
            using var light=await LinkW.Open(binding,true);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(clock.ElapsedMilliseconds<seconds*1000){await light.Locate(flashes);await Task.Delay(200);}
            await light.Locate(0);
            return 0;
        }
        if(op=="list"||op=="select"){
            var usb=Probe.Find().Where(p=>p.LinkWAddress!=0).ToList();
            var known=(await Binding.Known(usb)).OrderBy(b=>b.Id).ToList();
            foreach(var u in usb)Console.WriteLine($"USB  {u.Serial}  {u.Port}");
            for(int i=0;i<known.Count;i++)Console.WriteLine($"{i+1}. {known[i].Id}  BLE "+(known[i].Verified?"已配对":"已配对，需接入 USB 核对 ID"));
            if(known.Count==0)Console.WriteLine("Windows 尚未配对 LinkW，请接入 USB 后运行 linkectl ble pair ID。");
            if(op=="list")return 0;
            if(known.Count==0)return 1;
            Console.Write("选择设备序号或 ID > ");
            var choice=Console.ReadLine()?.Trim()??"";
            id=choice.Length<10 && int.TryParse(choice,out int n)&&n>0&&n<=known.Count ? known[n-1].Id : choice;
            op="serve";
            if(GuiChannel.Ask("start",id.ToUpperInvariant())!=null){Console.WriteLine(id+" start OK");return 0;}
        }
        int port=0;
        if((op!="serve"&&op!="connect")||id.Length!=10||args.Length>4||
           (args.Length==4 && (op!="serve"||!int.TryParse(args[3],out port)||port<1||port>65535)))
            throw new ArgumentException("linkectl ble [list | isp | iap ID | pair ID | forget ID --yes | locate ID 1|2|3 seconds | connect ID | serve ID [port]]");
        var target=await Binding.Find(id)??throw new IOException("未绑定该 LinkW，请先用 USB 配对。");
        using var owner=new Mutex(false,@"Local\LinkW-BLE-"+target.Id,out var created);
        if(!created)throw new IOException("这只 LinkW 已由另一个 CLI 会话占用。");
        ConnectionLog.Read(c=>{
            int chosen=port==0?c.Allocate(target.Id,Array.Empty<int>()):port;
            if(c.Reserved(target.Id,chosen))throw new IOException("该端口已由其他下载器保留。");
            port=chosen;
            if(c.Contains(target.Id)&&c.SavedPort(target.Id)!=port)c.ChoosePort(target.Id,port);
        });
        using var stop=new CancellationTokenSource();
        var state=new RadioState{Id=target.Id,Port=port,Serving=op=="serve"};
        var endpoint=GuiChannel.Listen(cmd=>{
            if(cmd.Length==1&&cmd[0]=="runtime")return Task.FromResult(GuiChannel.Json(state));
            if(cmd.Length==1&&(cmd[0]=="stop"||cmd[0]=="disconnect")){
                stop.CancelAfter(200);return Task.FromResult("OK");
            }
            throw new ArgumentException("未知 CLI 操作。");
        },stop.Token,"-"+target.Id);
        ConsoleCancelEventHandler cancel=(_,e)=>{e.Cancel=true;stop.Cancel();};
        Console.CancelKeyPress+=cancel;
        try{
            bool remembered=false;
            await Watch(target,op=="connect"?0:port,stop.Token,line=>{
                state.TcpStatus=line;
                Console.WriteLine(line);
            },mode:m=>{
                state.TcpMode=m;state.Online=m==1||m==2||m==4;
                state.State=state.Online?"已连接":"等待连接";
                if(state.Online&&!remembered){
                    remembered=true;
                    if(GuiChannel.Ask("runtime")==null)ConnectionLog.Read(c=>{
                        c.Add(target.Id,true,"蓝牙",null,port);c.Save();
                    });
                }
            },metrics:(r,count)=>{state.Rssi=r;state.Retries=count;});
        }catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        finally{Console.CancelKeyPress-=cancel;stop.Cancel();await endpoint;}
        return 0;
    }

    public static async Task Watch(Binding target,int port,CancellationToken stop,Action<string> log,Func<LinkW> borrowed=null,Action<int> mode=null,Action<int?,int> metrics=null)
    {
        string last="";
        void Status(string msg){if(msg!=last){last=msg;log(target.Id+"  "+msg);}}
        // USB arrival and removal never change the lifetime of GATT or TCP.
        // The CLI owns one session per ID. The GUI lends its persistent link.
        LinkW owned=null;
        try{
            while(!stop.IsCancellationRequested){
                try{
                    if(borrowed==null && owned?.Online!=true){
                        owned?.Dispose();owned=null;
                        owned=await LinkW.Open(target,true,stop);
                    }
                    var w=borrowed==null?owned:borrowed();
                    if(w?.Online!=true){
                        mode?.Invoke(0);
                        Status("正在等待蓝牙连接…");
                        await Task.Delay(600,stop);
                        continue;
                    }
                    if(port!=0)await w.EnableDap(stop);
                    stop.ThrowIfCancellationRequested();
                    var check=System.Diagnostics.Stopwatch.StartNew();
                    async Task Sample(){
                        await w.ReadSignal();
                        if(w.Online)metrics(w.Rssi,w.Retries);
                    }
                    if(metrics!=null)_=Sample();
                    bool Online(){
                        if(!w.Online)return false;
                        if(metrics!=null && check.ElapsedMilliseconds>=1500){
                            check.Restart();
                            _=Sample();
                        }
                        return true;
                    }
                    await DapServer.Run(port,w.Exchange,w.Signal,Online,stop,Status,mode);
                }catch(System.Net.Sockets.SocketException){throw;}
                catch(Exception ex) when(!stop.IsCancellationRequested){
                    bool connected=(borrowed==null?owned:borrowed())?.Online==true;
                    mode?.Invoke(connected?4:0);
                    Status((connected?"蓝牙在线，服务重试中，请核对固件版本 · ":"无线暂不可用，等待重连 · ")+ex.Message);
                    await Task.Delay(1600,stop);
                }
            }
        }finally{owned?.Dispose();}
    }
}
