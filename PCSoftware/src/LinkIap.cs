using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;

namespace LinkE {
    // Protocol used by the 8 KiB LinkE IAP in both bundled APP-IAP files.
    // EP2 consumes 60 payload bytes per message, committing 64 messages together.
    public static class LinkIap {
        const string Driver="CH375DLL.dll";
        [DllImport(Driver)] static extern IntPtr CH375OpenDevice(int index);
        [DllImport(Driver)] static extern void CH375CloseDevice(int index);
        [DllImport(Driver)] static extern IntPtr CH375GetDeviceName(int index);

        [DllImport(Driver)] static extern bool CH375WriteEndP(int index,int ep,byte[] data,ref int n);
        [DllImport(Driver)] static extern bool CH375ReadEndP(int index,int ep,[Out] byte[] data,ref int n);
        [DllImport(Driver)] static extern bool CH375SetTimeout(int index,int wr,int rd);

        static void Transfer(int i,byte command,byte[] data,int offset,int count) {
            var buf=new byte[64];
            buf[0]=command;
            buf[1]=(byte)count;
            if(count!=0) Buffer.BlockCopy(data,offset,buf,4,count);
            int n=64;
            if(!CH375WriteEndP(i,2,buf,ref n)||n!=64)
                throw new IOException(String.Format("IAP OUT {0:X2} at {1:X} size={2}",command,offset,n));
            if(command==0x83) return; // resets after setting the APP flag
            n=64;
            if(!CH375ReadEndP(i,2,buf,ref n)||n!=2||buf[0]!=0||buf[1]!=0)
                throw new IOException(String.Format("IAP IN {0:X2} at {1:X} size={2} reply={3:X2}{4:X2}",command,offset,n,buf[0],buf[1]));
        }
        static void Stream(int index,byte cmd,byte[] app,Action<string> report) {
            for(int off=0;off<app.Length;off+=60) {
                Transfer(index,cmd,app,off,Math.Min(60,app.Length-off));
                if(off%3840==0) report(String.Format("{0} {1}/{2}",cmd==0x80?"Write":"Verify",off,app.Length));
            }
        }
        static void WithDevice(Action<int> action) {
            using(var gate=new Mutex(false,@"Local\LinkE-HS-IAP")) {
                try {
                    if(!gate.WaitOne(0)) throw new IOException("已有升级任务正在运行。");
                } catch(AbandonedMutexException) {}
                try { OpenDevice(action); }
                finally { gate.ReleaseMutex(); }
            }
        }
        static void OpenDevice(Action<int> action) {
            if(Process.GetProcessesByName("WCHLinkEJtagUpdTool").Length!=0)
                throw new IOException("请先关闭原厂升级工具。");
            if(Firmware.Count(0x4348,0x55e0)!=1) throw new IOException("仅允许一只下载器进入 IAP。");
            for(int i=0;i<16;i++) {
                if(CH375OpenDevice(i)==new IntPtr(-1)) continue;
                try {
                    string path=Marshal.PtrToStringAnsi(CH375GetDeviceName(i));
                    if(path==null || path.IndexOf(@"#vid_4348&pid_55e0#",StringComparison.OrdinalIgnoreCase)<0) continue;
                    if(!CH375SetTimeout(i,3000,3000)) throw new IOException("CH375 timeout setup failed");
                    // CH375 exposes the updater on EP2. Initialize the RAM buffer
                    // and require the two-byte ACK before sending image data.
                    Transfer(i,0x81,null,0,0);
                    action(i);
                    return;
                } finally { CH375CloseDevice(i); }
            }
            throw new IOException("未打开 4348:55E0，请确认 WCH 驱动并关闭原厂升级工具。");
        }
        public static void Identify() { WithDevice(i=>Console.WriteLine("4348:55E0 IAP EP2 ACK 00 00 index "+i)); }
        public static void Update(string kind,Action<string> report) { Update(kind,report,null); }
        public static void Update(string kind,Action<string> report,string expectedHash) {
            WriteVerified(Firmware.ReadApp(kind),report,expectedHash);
        }
        internal static void UpdateLinkW(Action<string> report,string expectedHash) {
            string version;
            WriteVerified(Firmware.ReadLinkW(out version),report,expectedHash);
        }
        static void WriteVerified(byte[] data,Action<string> report,string expectedHash) {
            string hash=Firmware.Hash(data);
            if(expectedHash!=null && hash!=expectedHash) throw new InvalidDataException("确认后固件发生变化，请重新选择。");
            report("SHA256 "+hash);
            WithDevice(i=>{
                Stream(i,0x80,data,report);
                Stream(i,0x82,data,report);
                report("IAP write + verify OK");
                Transfer(i,0x83,null,0,0);
            });
            for(int j=0;j<50;j++) {
                Thread.Sleep(100);
                if(Firmware.Count(0x4348,0x55e0)==0) return;
            }
            throw new IOException("IAP 仍在线，请检查设备。");
        }
    }
}
