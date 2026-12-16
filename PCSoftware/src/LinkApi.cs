using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LinkE {
    public enum ResetRoute { Manual, MCU, JTAG }
    public enum LocatorMode : byte { Off, Single, Double, Triple }
    public struct Outputs {
        public bool V33, V5, ResetLow, UartHighZ, DebugHighZ;
        public ResetRoute Route;
        public bool ResetHighZ {get {return DebugHighZ && Route!=ResetRoute.Manual;}}
        public byte Encode() {
            if ((uint)Route>2) throw new ArgumentException("未知的复位来源");
            if (ResetHighZ && ResetLow) throw new ArgumentException("跟随下载口高阻时不能拉低 RST，请先切到手动路由。");
            return (byte)((V33?1:0)|(V5?2:0)|(ResetLow?4:0)|((int)Route<<3)|
                          (UartHighZ?32:0)|(DebugHighZ?64:0));
        }
        public static Outputs Decode(int b) {
            return new Outputs {V33=(b&1)!=0, V5=(b&2)!=0, ResetLow=(b&4)!=0, Route=(ResetRoute)((b>>3)&3),
                UartHighZ=(b&32)!=0, DebugHighZ=(b&64)!=0};
        }
        public override string ToString() {
            return String.Format("3.3V={0} 5V={1} RST={2} Route={3} UART={4} Debug={5}", V33,V5,
                ResetHighZ?"Hi-Z":ResetLow?"Low":"Released",Route,UartHighZ?"Hi-Z":"Enabled",DebugHighZ?"Hi-Z":"Enabled");
        }
    }
    public class ProbeState {
        public Outputs Current, Defaults;
        public bool HighSpeed, PinHigh, SupportsHighZ, SupportsLocator;
        public override string ToString() {
            return (HighSpeed?"USB HS":"USB FS")+" | "+Current+" | PC8="+(PinHigh?"1":"0")+" | Boot: "+Defaults;
        }
    }
    public sealed class Probe {
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] static extern bool HidD_GetSerialNumberString(SafeFileHandle h, [Out] byte[] b, int n);
        [DllImport("hid.dll")] static extern bool HidD_GetManufacturerString(SafeFileHandle h, [Out] byte[] b, int n);
        [DllImport("hid.dll")] static extern bool HidD_GetFeature(SafeFileHandle h, [In,Out] byte[] b,int n);
        [DllImport("hid.dll")] static extern bool HidD_SetFeature(SafeFileHandle h,byte[] b,int n);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int size,ref Guid g,string id,int flags);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid g,string id,[Out] char[] data,int count,int flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string p,uint access,int share,IntPtr sa,int create,int flags,IntPtr t);
        readonly string path;
        public string Serial {get; private set;}
        public string FirmwareVersion {get; private set;}
        public string VersionLabel {get {return FirmwareVersion==null?"版本未知":"v"+FirmwareVersion;}}
        public string Port {get; private set;}
        public override string ToString() {return Serial+" / "+Port;}
        static string FindPort(string hidPath) {
            var parts=hidPath.Split('#');
            if(parts.Length<3) return "?";
            const string root=@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\";
            string cid=Microsoft.Win32.Registry.GetValue(root+@"HID\"+parts[1]+@"\"+parts[2],"ContainerID",null) as string;
            const string usb=@"SYSTEM\CurrentControlSet\Enum\USB\VID_1209&PID_0001&MI_02";
            using(var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(usb)) {
                if(key!=null && !String.IsNullOrEmpty(cid))
                    foreach(var name in key.GetSubKeyNames()) {
                        string path=key.Name+@"\"+name;
                        if(!cid.Equals(Microsoft.Win32.Registry.GetValue(path,"ContainerID",null) as string,StringComparison.OrdinalIgnoreCase)) continue;
                        string port=Microsoft.Win32.Registry.GetValue(path+@"\Device Parameters","PortName",null) as string;
                        if(!String.IsNullOrEmpty(port)) return port;
                    }
            }
            return "?";
        }
        Probe(string p) {path=p;}
        SafeFileHandle Open() {
            var h=CreateFile(path,0xc0000000,3,IntPtr.Zero,3,0,IntPtr.Zero);
            if (h.IsInvalid) throw new IOException("无法打开控制接口，请刷新设备。");
            return h;
        }
        public static IEnumerable<Probe> Find() {
            Guid g; HidD_GetHidGuid(out g);
            int n;
            if(CM_Get_Device_Interface_List_SizeW(out n,ref g,null,0)!=0) throw new IOException("读取 HID 列表失败");
            char[] buf=new char[n];
            if(CM_Get_Device_Interface_ListW(ref g,null,buf,n,0)!=0) throw new IOException("HID 列表变化，请刷新");
            foreach(string path in new string(buf).Split('\0')) {
                if(path.IndexOf("VID_1209&PID_0001&MI_01",StringComparison.OrdinalIgnoreCase)<0) continue;
                Probe p=new Probe(path);
                p.Port=FindPort(path);
                using(var h=p.Open()) {
                    byte[] b=new byte[128];
                    if(!HidD_GetSerialNumberString(h,b,b.Length)) continue;
                    p.Serial=Encoding.Unicode.GetString(b).TrimEnd('\0');
                    byte[] maker=new byte[256];
                    if(HidD_GetManufacturerString(h,maker,maker.Length))
                        p.FirmwareVersion=Firmware.ParseVersion(Encoding.Unicode.GetString(maker));
                }
                yield return p;
            }
        }
        static ProbeState Read(SafeFileHandle h) {
            byte[] r=new byte[9];
            if(!HidD_GetFeature(h,r,9) || Encoding.ASCII.GetString(r,1,4)!="LEHS" || r[5]!=2)
                throw new IOException("需要 LinkE-HS 控制协议 v2，请先升级探针。");
            return new ProbeState {Current=Outputs.Decode(r[6]), Defaults=Outputs.Decode(r[7]),
                HighSpeed=(r[7]&128)!=0, PinHigh=(r[8]&1)!=0, SupportsHighZ=(r[8]&2)!=0,
                SupportsLocator=(r[8]&4)!=0};
        }
        // One heartbeat. The probe restores its normal indicator after one second.
        public void Locate(LocatorMode mode) {
            byte value=(byte)mode;
            if(value>3) throw new ArgumentOutOfRangeException("mode");
            const byte cmd=6;
            byte[] frame={0,76,69,72,83,2,value,cmd,(byte)(90^cmd^value)};
            using(var h=Open()) {
                if(!HidD_SetFeature(h,frame,frame.Length)) throw new IOException("蓝灯定位命令发送失败。");
            }
        }
        public void EnterIap() {
            if(Firmware.Count(0x4348,0x55e0)!=0) throw new IOException("请先断开其他 IAP 设备。");
            using(var h=Open()) {
                Read(h);
                byte[] frame={0,76,69,72,83,2,0xa5,0x49,0xb6};
                if(!HidD_SetFeature(h,frame,9)) throw new IOException("软件进入 IAP 失败，请使用 IAP 键。");
            }
            for(int i=0;i<40;i++) {
                System.Threading.Thread.Sleep(200);
                if(Firmware.Count(0x4348,0x55e0)==1 && !Find().Any(p=>p.path==path)) return;
            }
            throw new IOException("未确认 IAP 重新枚举，请检查设备。");
        }
        public ProbeState Read() {using(var h=Open()) return Read(h);}
        ProbeState Write(byte cmd,byte value) {
            using(var h=Open()) {
                var before=Read(h);
                if(cmd==3 && before.Current.ResetHighZ) throw new IOException("RST 跟随下载口高阻，请先切到手动路由。");
                if(cmd!=3 && !before.SupportsHighZ && (value&96)!=0)
                    throw new IOException("请先升级探针固件以支持高阻控制。");
                byte wire=(byte)(before.SupportsHighZ && cmd!=3 ? cmd+3 : cmd);
                byte[] frame={0,76,69,72,83,2,value,wire,(byte)(90^wire^value)};
                if(!HidD_SetFeature(h,frame,9)) throw new IOException("HID 写入失败");
                ProbeState s=Read(h);
                if((cmd==1 && s.Current.Encode()!=value)||(cmd==2 && s.Defaults.Encode()!=value)||(cmd==3 && s.Current.ResetLow))
                    throw new IOException("输出回读不一致，请检查调试器是否同时操作 RST。");
                return s;
            }
        }
        public ProbeState Apply(Outputs value) {return Write(1,value.Encode());}
        public ProbeState SaveDefaults(Outputs value) {return Write(2,value.Encode());}
        public ProbeState SetPower(bool v33,bool v5) {var o=Read().Current;o.V33=v33;o.V5=v5;return Apply(o);}
        public ProbeState SetUartHighZ(bool enabled) {var o=Read().Current;o.UartHighZ=enabled;return Apply(o);}
        public ProbeState SetDebugHighZ(bool enabled) {
            var o=Read().Current;
            o.DebugHighZ=enabled;
            if(o.ResetHighZ) o.ResetLow=false;
            return Apply(o);
        }
        public ProbeState SetReset(bool low) {var o=Read().Current;o.ResetLow=low;return Apply(o);}
        public ProbeState SetRoute(ResetRoute route) {var o=Read().Current;o.Route=route;if(o.ResetHighZ) o.ResetLow=false;return Apply(o);}
        public ProbeState Pulse(int ms=10) {
            if(ms<1 || ms>50) throw new ArgumentOutOfRangeException("ms");
            return Write(3,(byte)ms);
        }
    }
}
