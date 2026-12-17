using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using LinkE.Wireless;
using LinkEGui;
namespace LinkE;

internal static class CliManagement
{
    public const string Help=@"linkectl status [ID,ID|all]               USB / BLE / TCP / 当前状态 / 上电状态 (JSON)
linkectl history [delete ID | clear --yes]
linkectl options [auto-pair|auto-serve on|off]
linkectl port ID [1-65535]
linkectl select ID    | locator ID 0|1|2|3    (控制已开的 GUI)
linkectl ble verify                           离线校验 LinkW 应用、版本与 SHA-256
linkectl ble status [ID,ID|all] | pair ID | connect ID | disconnect ID,ID
linkectl ble detect ID JTAG|ARM-SWD|WCH-SDI|RV-SWD
linkectl ble forget ID --yes                 移除该设备的 Windows 配对与本机绑定
linkectl ble start|stop ID,ID|all             GUI 管理的后台服务
linkectl ble serve ID[,ID...] [port]          前台运行，Ctrl+C 结束
linkectl batch read|apply|save|hiz|save-hiz|rst-drive|save-rst-drive|pulse|detect ID,ID [参数]
linkectl batch detect ID1,ID2 JTAG,ARM-SWD   按 ID 顺序指定各自的接口
linkectl isp read | isp write UID --yes      完整 HEX，拒绝受保护的设备
linkectl upgrade ID --yes                     自动进入 IAP、写入匹配板型应用并校验";
    static readonly JavaScriptSerializer Json=new();
    internal static string[] Ids(string input)
    {
        var ids=input.ToUpperInvariant().Split(',').Distinct().ToArray();
        if(ids.Length==0||ids.Any(id=>id.Length<4||id.Length>32||!id.All(char.IsLetterOrDigit)))
            throw new ArgumentException("请指定下载器 ID，多个 ID 用英文逗号分隔。");
        return ids;
    }
    static object Pins(Outputs p)=>new{p.V33,p.V5,p.ResetLow,p.ResetHighZ,p.UartHighZ,p.DebugHighZ,
        Route=p.Route.ToString(),Drive=p.Drive.ToString()};
    static string Next(bool isW){
        try{
            if(isW){Firmware.ReadLinkW(out string version);return Firmware.VersionLabel(version);}
            return Firmware.VersionLabel(Firmware.ImageVersion());
        }catch(Exception){return null;}
    }
    static async Task<int> Status(string filter)
    {
        string live=GuiChannel.Ask("runtime");
        var runtime=live==null?new RuntimeState():Json.Deserialize<RuntimeState>(live);
        var usb=Probe.Find().ToArray();
        var log=ConnectionLog.Read(c=>{if(live==null)c.Observe(usb);});
        string bleError=null;
        Binding[] paired;
        try{paired=await Binding.Known(usb);}catch(Exception ex){bleError=ex.Message;paired=Array.Empty<Binding>();}
        var rows=new List<object>();
        var nextE=Next(false);var nextW=Next(true);
        var ids=usb.Select(p=>p.Serial).Concat(paired.Select(p=>p.Id)).Concat(runtime.Radios.Select(p=>p.Id))
            .Concat(log.All.Select(p=>p.Id)).Distinct().ToArray();
        var wanted=filter=="all"?ids:Ids(filter);
        foreach(string id in wanted){
            var prev=log.All.FirstOrDefault(x=>x.Id==id);
            var wired=usb.Where(x=>x.Serial==id).ToArray();
            var u=wired.FirstOrDefault();
            var b=paired.FirstOrDefault(x=>x.Id==id);
            var agent=GuiChannel.Radio(id);
            var r=agent??runtime.Radios.FirstOrDefault(x=>x.Id==id);
            bool w=u!=null?u.LinkWAddress!=0:b!=null||r!=null||prev?.IsW==true;
            ProbeState st=null;
            string error=!ids.Contains(id)?"未知 ID":wired.Length>1?"序列号重复，请按 COM 口指定":null;
            if(u!=null&&error==null)try{st=u.Read();}catch(Exception ex){error=ex.Message;}
            string tcp=r?.TcpMode switch {1=>"监听中",2=>"已连接",4 when r.Serving=>"服务重试中",_=>r?.Serving==true?"等待蓝牙":"已停止"};
            ulong mac=u?.LinkWAddress??b?.Address??0;
            rows.Add(new{Id=id,Model=!ids.Contains(id)?"未知":w?"LinkW":"LinkE",Selected=runtime.Selected==id,
                Usb=u==null?"离线":st==null?"读取失败":st.HighSpeed?"HS":"FS",Com=u?.Port,
                Firmware=u?.VersionLabel??prev?.Version,NextFirmware=w?nextW:nextE,
                LastSeen=prev?.Seen>DateTime.MinValue?prev.Seen.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"):null,
                LastInterface=prev?.LastInterface,LastVia=prev?.Transport,Address=mac==0?null:mac.ToString("X12"),
                Paired=b!=null,Verified=b?.Verified==true,BleOnline=r?.Online==true,Rssi=r?.Online==true?r.Rssi:null,Retries=r?.Retries??0,
                Ble=!w?"—":r?.State??(bleError!=null?"状态未知":b==null?"未配对":b.Verified?"已配对":"待 USB 核对"),
                Port=r?.Port??prev?.Port??0,Tcp=w?tcp:"—",TcpInfo=r?.TcpStatus,Serving=r?.Serving==true,
                Owner=agent!=null?"CLI":r!=null?"GUI":null,Current=st==null?null:Pins(st.Current),
                Boot=st==null?null:Pins(st.Defaults),PC8=st?.PinHigh,
                Capabilities=st==null?null:new{st.SupportsHighZ,st.SupportsLocator,st.SupportsResetDrive,st.SupportsResetPullUp},Error=error});
        }
        Console.WriteLine(GuiChannel.Json(new{Gui=live!=null,runtime.Selected,runtime.Interface,runtime.Locator,
            log.AutoPair,log.AutoServe,BluetoothError=bleError,Iap=Firmware.Count(0x4348,0x55e0),Isp=Firmware.Count(0x1a86,0x55e0),
            Stock=Program.Devices(),Devices=rows}));
        return wanted.All(id=>ids.Contains(id))?0:1;
    }

    static int Settings(string[] a)
    {
        bool history=a[0]=="history",port=a[0]=="port";
        string[] cmd=null;
        if(history){
            if(a.Length==3&&a[1]=="delete")cmd=new[]{"forget",Ids(a[2]).Single()};
            else if(a.Length==3&&a[1]=="clear"&&a[2]=="--yes")cmd=new[]{"clear","--yes"};
            else if(a.Length!=1)throw new ArgumentException(Help);
        }else if(port){
            if(a.Length<2||a.Length>3)throw new ArgumentException(Help);
            a[1]=Ids(a[1]).Single();
            if(a.Length==3){
                if(GuiChannel.Request("-"+a[1],"runtime")!=null)throw new IOException("请先停止前台会话。");
                cmd=a;
            }
        }else if(a.Length==3)cmd=a;
        else if(a.Length!=1)throw new ArgumentException(Help);
        bool local=cmd!=null&&GuiChannel.Ask(cmd)==null;
        var log=ConnectionLog.Read(c=>{
            if(!local)return;
            if(history){
                if(cmd[0]=="forget"&&!c.Contains(cmd[1]))throw new IOException("没有该历史记录。");
                c.Forget(cmd[0]=="clear"?null:cmd[1]);c.Save();
            }else if(port)c.ChoosePort(cmd[1],int.Parse(cmd[2]));
            else c.SetOption(cmd[1],cmd[2]);
        });
        if(port&&log.SavedPort(a[1])==0)throw new IOException("没有该 LinkW 的端口记录。");
        Console.WriteLine(history?GuiChannel.Json(log.All.Select(x=>new{x.Id,x.IsW,x.Version,x.Transport,x.LastInterface,x.Port,Seen=x.Seen.ToString("o")})):
            port?log.SavedPort(a[1]).ToString():GuiChannel.Json(new{log.AutoPair,log.AutoServe}));
        return 0;
    }

    static async Task<int> Ble(string[] a)
    {
        if(a.Length<2)return await WirelessCommands.Run(a);
        string op=a[1];
        if(op=="detect"&&a.Length==4){
            var id=a[2].ToUpperInvariant();
            if(id.Length!=10||!id.All(Uri.IsHexDigit))throw new ArgumentException("请指定一只 LinkW 的 ID。");
            var binding=await Binding.Find(id)??throw new IOException("请先通过 USB 核对这只 LinkW 的配对。");
            var radio=GuiChannel.Radio(binding.Id);
            if(radio==null && GuiChannel.Ask("runtime") is string runtime)
                radio=Json.Deserialize<RuntimeState>(runtime).Radios.SingleOrDefault(r=>r.Id==id);
            if(radio?.Online!=true||radio.TcpMode!=1||!radio.Serving)
                throw new IOException("请确认该设备的蓝牙 TCP 服务已监听且未被占用。");
            string mode=ChipDetector.MapInterfaces(a[3],1).Single();
            Console.WriteLine($"{id} · 蓝牙 127.0.0.1:{radio.Port} · {mode}");
            ChipDetector.DetectTcp(id,radio.Port,mode,Console.WriteLine);
            if(GuiChannel.Ask("detected",id,mode)==null)ConnectionLog.Read(c=>{
                if(c.RememberInterface(id,mode))c.Save();
            });
            return 0;
        }
        if(op=="verify"&&a.Length==2){
            byte[] app=Firmware.ReadLinkW(out string version);
            Console.WriteLine($"LinkW-BLE {Firmware.VersionLabel(version)} · {app.Length} bytes · SHA256 {Firmware.Hash(app)}");
            return 0;
        }
        if(op=="status"&&a.Length<=3)return await Status(a.Length==3?a[2]:"all");
        if(op=="serve"&&a.Length==4&&GuiChannel.Ask("runtime")!=null){
            Settings(new[]{"port",a[2],a[3]});
            a=new[]{"ble","start",a[2]};op="start";
        }
        if(a.Length!=3||op is not ("start" or "stop" or "connect" or "disconnect" or "serve"))
            return await WirelessCommands.Run(a);
        var ids=a[2]=="all"?(await Binding.Known(Probe.Find().ToArray())).Where(b=>b.Verified).Select(b=>b.Id).ToArray():Ids(a[2]);
        if(ids.Length==0)throw new IOException("未找到已核对的 LinkW。");
        var tasks=ids.Select(async id=>{
            try{
                string result=null;
                if(op is "stop" or "disconnect")result=GuiChannel.Request("-"+id,op);
                if(result==null)result=GuiChannel.Ask(op=="serve"?"start":op,id);
                if(result!=null){Console.WriteLine(id+" "+op+" OK");return 0;}
                if(op is "start" or "serve" or "connect")
                    return await WirelessCommands.Run(new[]{"ble",op=="connect"?op:"serve",id});
                throw new IOException("没有运行中的服务。");
            }catch(Exception ex){Console.Error.WriteLine(id+" "+ex.Message);return 1;}
        });
        return (await Task.WhenAll(tasks)).Max();
    }
    static int Maintenance(string[] a)
    {
        if(a[0]=="upgrade"&&a.Length==3&&a[2]=="--yes"){
            var p=Probe.Find().Single(x=>string.Equals(x.Serial,a[1],StringComparison.OrdinalIgnoreCase));
            bool w=p.LinkWAddress!=0;
            var bytes=w?Firmware.ReadLinkW(out _):Firmware.ReadApp("hs");
            string hash=Firmware.Hash(bytes);
            if(Firmware.Count(0x4348,0x55e0)!=0)throw new IOException("请先断开其他 IAP。");
            Console.WriteLine($"更新 {p.Serial} · {(w?"LinkW":"LinkE")} · {hash}");
            if(w)p.EnterLinkWIap();else p.EnterIap();
            if(w)LinkIap.UpdateLinkW(Console.WriteLine,hash);else LinkIap.Update("hs",Console.WriteLine,hash);
            if(w)Console.WriteLine("保持供电，等待首次解压完成。");
            return 0;
        }
        if(a[0]!="isp"||!(a.Length==2&&a[1]=="read"||a.Length==4&&a[1]=="write"&&a[3]=="--yes"))
            throw new ArgumentException(Help);
        var target=LinkWIsp.Single();
        Console.WriteLine(target.Identity);
        var pkg=new IspPackage(target);
        Console.WriteLine(pkg.Filename+" "+pkg.Version+" "+pkg.Checksum);
        if(a[1]=="read")return 0;
        if(!string.Equals(a[2],target.Uid,StringComparison.OrdinalIgnoreCase))throw new IOException("UID 不匹配。");
        IspPackage.Guard(target,target);
        pkg.Program(Console.WriteLine);
        Console.WriteLine("校验完成，无需拔插，等待首次启动。");
        return 0;
    }
    internal static int Detect(Probe[] probes,string buses)
    {
        var modes=ChipDetector.MapInterfaces(buses,probes.Length);
        // Stagger libusb discovery: each process briefly opens every matching
        // VID/PID before it can read the desired serial. Target reads overlap.
        var jobs=probes.Select((probe,i)=>Task.Run(async ()=>{
            if(i>0)await Task.Delay(180*i);
            var lines=new List<string>();
            try{
                ChipDetector.Detect(probe,modes[i],lines.Add);
                return (ok:true,lines);
            }catch(Exception ex){lines.Add(ex.Message);return (ok:false,lines);}
        })).ToArray();
        var results=Task.WhenAll(jobs).GetAwaiter().GetResult();
        for(int i=0;i<results.Length;i++){
            var r=results[i];
            var p=probes[i];
            if(results.Length>1)Console.WriteLine($"{p} · {modes[i]} · {(r.ok?"OK":"ERROR")}");
            foreach(var line in r.lines)(r.ok?Console.Out:Console.Error).WriteLine(line);
            if(!r.ok)continue;
            try{
                if(GuiChannel.Ask("detected",p.Serial,modes[i])==null)ConnectionLog.Read(c=>{
                    if(!c.Contains(p.Serial))c.Observe(new[]{p});
                    if(c.RememberInterface(p.Serial,modes[i]))c.Save();
                });
            }catch(Exception ex){Console.Error.WriteLine(p.Serial+" 接口记录未保存 · "+ex.Message);}
        }
        return results.All(r=>r.ok)?0:1;
    }
    public static int Run(string[] a)
    {
        switch(a[0]){
            case "status" when a.Length<3:return Status(a.Length==2?a[1]:"all").GetAwaiter().GetResult();
            case "options":case "history":case "port":return Settings(a);
            case "isp":case "upgrade":return Maintenance(a);
            case "ble":return Ble(a).GetAwaiter().GetResult();
            case "select" when a.Length==2:case "locator" when a.Length==3:
                Console.WriteLine(GuiChannel.Ask(a)??throw new IOException("请先打开 LinkE-GUI。"));return 0;
            case "batch" when a.Length>=3:
                if(a[1] is not ("read" or "apply" or "save" or "hiz" or "save-hiz" or "pulse" or "detect" or "rst-drive" or "save-rst-drive"))
                    throw new ArgumentException(Help);
                var ids=Ids(a[2]);
                var connected=Probe.Find().ToArray();
                if(!ids.All(id=>connected.Count(p=>p.Serial==id)==1))throw new IOException("请检查 USB ID，未执行批量操作。");
                if(a[1]=="detect"){
                    if(a.Length!=4||a[2].Split(',').Length!=ids.Length)throw new ArgumentException("batch detect 需要唯一的 ID 列表和对应接口。");
                    return Detect(ids.Select(id=>connected.Single(p=>p.Serial==id)).ToArray(),a[3]);
                }
                var jobs=ids.Select(id=>Task.Run(()=>{
                    var args=new[]{a[1],id}.Concat(a.Skip(3)).ToArray();
                    int code=Program.Main(args);
                    Console.WriteLine(id+" "+a[1]+" "+(code==0?"OK":"ERROR"));return code;
                })).ToArray();
                return Task.WhenAll(jobs).GetAwaiter().GetResult().Max();
            default:throw new ArgumentException(Help);
        }
    }
}
