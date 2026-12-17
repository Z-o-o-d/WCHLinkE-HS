using System;
using System.Linq;
using System.IO;

namespace LinkE {
    static class Program {
        internal const int LocatorIntervalMs=200;
        static void Locate(Probe p,string[] args) {
            int flashes, seconds=5;
            if(args.Length<3 || args.Length>4 || !int.TryParse(args[2],out flashes) || flashes<1 || flashes>3 ||
               (args.Length==4 && (!int.TryParse(args[3],out seconds) || seconds<1 || seconds>300)))
                throw new ArgumentException("locate ID 1|2|3 [秒数 1-300]");
            if(!p.Read().SupportsLocator) throw new IOException("请先升级探针固件以支持蓝灯定位。");
            Console.WriteLine("{0}  蓝灯每组闪 {1} 次，持续 {2} 秒",p,flashes,seconds);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(clock.ElapsedMilliseconds<seconds*1000) {
                p.Locate((LocatorMode)flashes);
                System.Threading.Thread.Sleep(LocatorIntervalMs);
            }
            p.Locate(LocatorMode.Off);
        }
        public static string Devices() {
            return String.Format("原厂 RV {0}    ARM {1}    JTAG {2}    IAP {3}",Firmware.Count(0x1a86,0x8010),
                Firmware.Count(0x1a86,0x8012),Firmware.Count(0x1a86,0x55dd),Firmware.Count(0x4348,0x55e0));
        }
        [STAThread] internal static int Main(string[] a) {
            Console.OutputEncoding=new System.Text.UTF8Encoding(false);
            if(a.Length==0) a=new[]{"list"};
            try {
                switch(a[0]) {
                    case "help":case "--help": Console.WriteLine(CliManagement.Help);Console.WriteLine("list | log | read | apply | save | detect | lookup | pulse | locate | hiz | rst-drive | iap | identify-iap | flash | stage | update");return 0;
                    case "ble":case "status":case "options":case "history":case "port":case "isp":case "upgrade":
                    case "select":case "locator":case "batch":return CliManagement.Run(a);
                    case "lookup": Console.WriteLine(ChipDetector.Lookup(a[1],a[2])); return 0;
                    case "detect-rv": ChipDetector.DetectRv(Console.WriteLine); return 0;
                    case "list":
                        Console.WriteLine(Devices());
                        int isp=Firmware.Count(0x1a86,0x55e0);
                        if(isp>0)Console.WriteLine("WCH ISP {0} · 用 linkectl ble isp 识别 CH32V208GBU6",isp);
                        foreach(var item in Probe.Find()) Console.WriteLine(item+"  "+item.VersionLabel);
                        return 0;
                    case "identify-iap": LinkIap.Identify(); return 0;
                    case "flash": LinkIap.Update(a[1],Console.WriteLine); return 0;
                    case "stage": Console.WriteLine(Firmware.Stage(a[1])); return 0;
                    case "update": Firmware.OpenUpdater(a[1]); return 0;
                    case "rv": case "arm": Firmware.Mode(a[0]=="rv"); return 0;
                }
                if(a.Length<2)throw new ArgumentException(CliManagement.Help);
                var matches=Probe.Find().Where(x=>String.Equals(a[1],x.Serial,StringComparison.OrdinalIgnoreCase) ||
                    (x.Port!="?" && String.Equals(a[1],x.Port,StringComparison.OrdinalIgnoreCase))).ToArray();
                if(matches.Length!=1) throw new ArgumentException("未找到唯一探针，请用 list 查看并按 COM 口指定。");
                Probe p=matches[0];
                switch(a[0]) {
                    case "log": {
                        using var stop=new System.Threading.CancellationTokenSource();
                        if(a.Length>3||a.Length==3&&(!int.TryParse(a[2],out var seconds)||seconds<1||seconds>86400))
                            throw new ArgumentException("log ID [秒数 1-86400]");
                        if(a.Length==3)stop.CancelAfter(int.Parse(a[2])*1000);
                        ConsoleCancelEventHandler cancel=(_,e)=>{e.Cancel=true;stop.Cancel();};
                        Console.CancelKeyPress+=cancel;
                        try{p.ReadLogs(s=>Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff")+"  "+s),stop.Token).GetAwaiter().GetResult();}
                        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
                        finally{Console.CancelKeyPress-=cancel;}
                        break;
                    }
                    case "locate": Locate(p,a); break;
                    case "detect": return CliManagement.Detect(new[]{p},a[2]);
                    case "iap": if(p.LinkWAddress!=0)p.EnterLinkWIap();else p.EnterIap(); Console.WriteLine("IAP OK"); break;
                    case "read": Console.WriteLine(p+" | "+p.VersionLabel+" | "+p.Read()); break;
                    case "pulse": Console.WriteLine(p.Pulse(int.Parse(a[2]))); break;
                    case "rst-drive": case "save-rst-drive": {
                        if(a.Length!=3 || (a[2]!="od" && a[2]!="pp" && a[2]!="pu"))
                            throw new ArgumentException("rst-drive/save-rst-drive ID od/pp/pu");
                        var state=p.Read();
                        if(!state.SupportsResetDrive) throw new IOException("请先升级探针固件以支持 RST 输出模式。");
                        bool save=a[0]=="save-rst-drive";
                        var pins=save?state.Defaults:state.Current;
                        pins.Drive=a[2]=="pp"?ResetDrive.PushPull:a[2]=="pu"?ResetDrive.PullUp:ResetDrive.OpenDrain;
                        Console.WriteLine(save?p.SaveDefaults(pins):p.Apply(pins));
                        break;
                    }
                    case "hiz": case "save-hiz": {
                        if(a.Length!=4 || (a[2]!="uart" && a[2]!="debug") || (a[3]!="0" && a[3]!="1"))
                            throw new ArgumentException("hiz/save-hiz ID uart/debug 0/1");
                        var state=p.Read();
                        if(!state.SupportsHighZ) throw new IOException("请先升级探针固件。");
                        var pins=a[0]=="hiz"?state.Current:state.Defaults;
                        if(a[2]=="uart") pins.UartHighZ=a[3]=="1";
                        else pins.DebugHighZ=a[3]=="1";
                        if(pins.ResetHighZ) pins.ResetLow=false;
                        Console.WriteLine(a[0]=="hiz"?p.Apply(pins):p.SaveDefaults(pins));
                        break;
                    }
                    case "apply": case "save":
                        if((a.Length!=6 && a.Length!=8) || !a.Skip(2).Where((v,i)=>i!=3).All(x=>x=="0"||x=="1"))
                            throw new ArgumentException("V33 V5 RST_LOW ROUTE [UART_HIZ DEBUG_HIZ]");
                        var o=a[0]=="apply"?p.Read().Current:p.Read().Defaults;
                        o.V33=a[2]=="1";o.V5=a[3]=="1";o.ResetLow=a[4]=="1";
                        o.Route=(ResetRoute)Enum.Parse(typeof(ResetRoute),a[5],true);
                        if(a.Length==8){o.UartHighZ=a[6]=="1";o.DebugHighZ=a[7]=="1";}
                        Console.WriteLine(a[0]=="apply" ? p.Apply(o) : p.SaveDefaults(o));
                        break;
                    default: throw new ArgumentException("ble [list | isp | iap ID | pair ID | forget ID --yes | locate ID 1|2|3 seconds | connect ID | serve ID [port]] | list | log ID [seconds] | locate ID 1|2|3 [seconds] | detect ID WCH-SDI/JTAG/ARM-SWD/RV-SWD | lookup MODE 0xID | read ID | apply/save ID V33 V5 RST_LOW Manual/MCU/JTAG [UART_HIZ DEBUG_HIZ] | rst-drive/save-rst-drive ID od/pp/pu | hiz/save-hiz ID uart/debug 0/1 | pulse ID ms | iap ID | identify-iap | rv | arm | stage/update/flash hs/stock/jtag");
                }
                if(a[0] is "apply" or "save" or "rst-drive" or "save-rst-drive" or "hiz" or "save-hiz" or "pulse"){
                    try{Wireless.GuiChannel.Ask("readback",p.Serial);}
                    catch(Exception ex){Console.Error.WriteLine("设置已回读，通知 GUI 失败 · "+ex.Message);}
                }
                return 0;
            } catch(Exception ex) {Console.Error.WriteLine(ex.Message);return 1;}
        }
    }

}
