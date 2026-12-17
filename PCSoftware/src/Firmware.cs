using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("linkectl")]

namespace LinkE {
    public static class Firmware {
        static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Wch = Path.Combine(Root,"WCH","WCHLinkEJtagUpdTool");
        static readonly string Utility = Path.Combine(Root,"WCH","WCH-LinkUtility");
        const string Tool = "WCHLinkEJtagUpdTool.exe";
        const string Bin = "FIRMWARE_USB_JTAG_CH32V305.bin";

        internal static string ParseVersion(string text) {
            if(text.StartsWith("LinkW-BLE ",StringComparison.Ordinal))
                return System.Text.RegularExpressions.Regex.Match(text,@"^LinkW-BLE (local\d{14}|v\d+\.\d+\.\d+)").Groups[1].Value.TrimStart('v');
            var match=System.Text.RegularExpressions.Regex.Match(text,@"LinkE-HS (v[0-9]+\.[0-9]+\.[0-9]+|local[0-9]{14}) \| Docs: ");
            return match.Success ? match.Groups[1].Value.TrimStart('v') : null;
        }
        public static string VersionLabel(string version) {
            return version==null?"版本未知":version.StartsWith("local",StringComparison.Ordinal)?version:"v"+version;
        }
        public static string ImageVersion() {
            try {return ParseVersion(Encoding.ASCII.GetString(ReadApp("hs")));}
            catch(IOException) {return null;}
            catch(InvalidDataException) {return null;}
            catch(UnauthorizedAccessException) {return null;}
        }

        public static string Hash(byte[] data) {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");
        }
        public static string Image(string kind) {
            if(kind=="hs") return Path.Combine(Root,"LinkE-HS.bin");
            if(kind=="stock") return Path.Combine(Utility,"Firmware_Link","FIRMWARE_CH32V305.bin");
            if(kind=="jtag") return Path.Combine(Wch,"FirmwareList",Bin);
            throw new ArgumentException("hs | stock | jtag");
        }
        internal static byte[] ReadApp(string kind) {
            byte[] data=File.ReadAllBytes(Image(kind));
            if(Encoding.ASCII.GetString(data).Contains("LinkW-BLE")) throw new InvalidDataException("拒绝把 LinkW 固件写入 LinkE。");
            if(data.Length<128 || data.Length>112*1024 || ((data.Length+3839)/3840)*3840>112*1024 ||
               data[0]!=0x6f || BitConverter.ToUInt32(data,56)!=0x2000 ||
               BitConverter.ToUInt32(data,80)!=0x12345678 || BitConverter.ToUInt32(data,84)!=0x39373533)
                throw new InvalidDataException("需要从 0x2000 启动的 WCH-LinkE 应用，已拒绝整包或无效镜像。");
            return data;
        }
        // Keep LinkW separate from the LinkE CLI and the CH32V305 stock tool.
        internal static byte[] ReadLinkW(out string version) {
            string dir=Path.Combine(Root,"LinkW");
            version=File.ReadAllText(Path.Combine(dir,"VERSION")).Trim();
            byte[] app=File.ReadAllBytes(Path.Combine(dir,"LinkW-BLE.bin"));
            string sum=File.ReadAllText(Path.Combine(dir,"SHA256SUMS")).Trim();
            if(!System.Text.RegularExpressions.Regex.IsMatch(version,@"^(?:local[0-9]{14}|2\.1\.(?:0|[1-9][0-9]*))$") ||
               !string.Equals(sum, Hash(app)+"  LinkW-BLE.bin",StringComparison.OrdinalIgnoreCase) ||
               app.Length<1028 || app.Length>112*1024 || ((app.Length+3839)/3840)*3840>112*1024 ||
               app[0]!=0x6f || BitConverter.ToUInt32(app,56)!=0x2000 ||
               BitConverter.ToUInt32(app,80)!=0x12345678 || BitConverter.ToUInt32(app,84)!=0x39373533 ||
               BitConverter.ToUInt32(app,1024)!=0x2000 ||
               !Encoding.ASCII.GetString(app,0,256).Contains("LinkW-BLE "+VersionLabel(version)+"\0"))
                throw new InvalidDataException("LinkW 应用、版本或 SHA256 校验不一致。");
            return app;
        }
        public static string Stage(string kind) {
            byte[] data=ReadApp(kind);
            string hash=Hash(data);
            string dir=Path.Combine(Root,"stage",kind+"-"+hash.Substring(0,12));
            Directory.CreateDirectory(Path.Combine(dir,"FirmwareList"));
            foreach(string name in new[]{Tool,"libusb-1.0.dll","McuCompilerDll.dll"}) {
                string src=Path.Combine(Wch,name), dst=Path.Combine(dir,name);
                if(!File.Exists(dst) || Hash(File.ReadAllBytes(dst))!=Hash(File.ReadAllBytes(src))) File.Copy(src,dst,true);
            }
            string target=Path.Combine(dir,"FirmwareList",Bin);
            File.WriteAllBytes(target,data);
            if(Hash(File.ReadAllBytes(target))!=hash) throw new IOException("固件校验失败");
            return Path.Combine(dir,Tool);
        }
        static void Launch(string path) {
            Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=true});
        }
        public static void OpenUpdater(string kind) {
            if(Count(0x4348,0x55e0)!=1) throw new IOException("请只连接一只进入 IAP 的 LinkE。按住 IAP 插入 USB，蓝灯闪烁后松开。");
            if(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Tool)).Length!=0)
                throw new IOException("请先关闭已有升级窗口，再选择固件。");
            Launch(Stage(kind));
        }
        public static void OpenUtility() {Launch(Path.Combine(Utility,"WCH-LinkUtility.exe"));}
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int size,string filter,int flags);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter,[Out] char[] data,int count,int flags);
        public static int Count(int vid,int pid) {
            const int flags=0x101; // enumerator, present
            int size;
            if(CM_Get_Device_ID_List_SizeW(out size,"USB",flags)!=0) throw new IOException("USB 枚举失败");
            char[] b=new char[size];
            if(CM_Get_Device_ID_ListW("USB",b,size,flags)!=0) throw new IOException("请刷新 USB 列表");
            string prefix=String.Format(@"USB\VID_{0:X4}&PID_{1:X4}\",vid,pid);
            return new string(b).Split('\0').Count(s=>s.StartsWith(prefix,StringComparison.OrdinalIgnoreCase));
        }
        [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibrary(string name);
        [DllImport("WCHLinkDLL.dll")] static extern IntPtr CH375OpenDevice(int index);
        [DllImport("WCHLinkDLL.dll")] static extern void CH375CloseDevice(int index);
        [DllImport("WCHLinkDLL.dll")] static extern uint CH375GetUsbID(int index);
        [DllImport("WCHLinkDLL.dll")] static extern bool CH375WriteEndP(int index,int ep,byte[] data,ref int n);
        [DllImport("libusb-1.0.dll")] static extern int libusb_init(out IntPtr ctx);
        [DllImport("libusb-1.0.dll")] static extern void libusb_exit(IntPtr ctx);
        [DllImport("libusb-1.0.dll")] static extern IntPtr libusb_open_device_with_vid_pid(IntPtr ctx,ushort vid,ushort pid);
        [DllImport("libusb-1.0.dll")] static extern int libusb_claim_interface(IntPtr handle,int n);
        [DllImport("libusb-1.0.dll")] static extern int libusb_release_interface(IntPtr handle,int n);
        [DllImport("libusb-1.0.dll")] static extern void libusb_close(IntPtr handle);
        [DllImport("libusb-1.0.dll")] static extern int libusb_bulk_transfer(IntPtr handle,byte ep,byte[] b,int n,out int sent,int timeout);
        static bool Native(byte[] cmd) {
            if(LoadLibrary(Path.Combine(Utility,@"Drv_Link\WCHLinkDrv_WHQL_S\WCHLinkDll.dll"))==IntPtr.Zero) return false;
            for(int i=0;i<16;i++) {
                if(CH375OpenDevice(i)==new IntPtr(-1)) continue;
                try {
                    if(CH375GetUsbID(i)!=0x80101a86) continue;
                    int count=4;
                    return CH375WriteEndP(i,1,cmd,ref count) && count==4;
                } finally { CH375CloseDevice(i); }
            }
            return false;
        }
        static void Bulk(ushort pid,byte ep,byte[] msg) {
            IntPtr ctx;
            if(LoadLibrary(Path.Combine(Utility,"libusb-1.0.dll"))==IntPtr.Zero || libusb_init(out ctx)!=0)
                throw new IOException("未找到 WCH 工具的 libusb");
            try {
                IntPtr h=libusb_open_device_with_vid_pid(ctx,0x1a86,pid);
                if(h==IntPtr.Zero) throw new IOException("无法打开原厂接口，请关闭其他工具或使用 ModeS 键。");
                try {
                    if(libusb_claim_interface(h,0)!=0) throw new IOException("接口已占用");
                    int sent;
                    try { libusb_bulk_transfer(h,ep,msg,4,out sent,1000); }
                    finally { libusb_release_interface(h,0); }
                } finally { libusb_close(h); }
            } finally {libusb_exit(ctx);}
        }
        public static void Mode(bool rv) {
            int a=Count(0x1a86,0x8010), b=Count(0x1a86,0x8012);
            if(a+b!=1) throw new IOException("请只连接一只使用原厂 RV/ARM 固件的下载器。");
            if(rv==(a==1)) return;
            byte[] cmd={0x81,0xff,1,(byte)(rv?0x52:0x41)};
            if(rv) Bulk(0x8012,2,cmd);
            else if(!Native(cmd) && Count(0x1a86,0x8010)==1) Bulk(0x8010,1,cmd);
            for(int i=0;i<25;i++) {
                Thread.Sleep(250);
                if(Count(0x1a86,rv?0x8010:0x8012)==1) return;
            }
            throw new IOException("未确认新模式，请检查枚举状态或使用 WCH-LinkUtility。");
        }
    }
}
