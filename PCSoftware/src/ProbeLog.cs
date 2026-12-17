using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace LinkE {
    // The log HID is a separate interface. Its 8-byte payload never contains
    // UART data, target memory or Bluetooth key material.
    public sealed partial class Probe {
        SafeFileHandle OpenLog() {
            Guid g; HidD_GetHidGuid(out g);
            int n;
            if(CM_Get_Device_Interface_List_SizeW(out n,ref g,null,0)!=0)throw new IOException("无法枚举 HID 日志接口。");
            var all=new char[n];
            if(CM_Get_Device_Interface_ListW(ref g,null,all,n,0)!=0)throw new IOException("HID 列表已变化，请重试。");
            foreach(string p in new string(all).Split('\0')){
                if(p.IndexOf("VID_1209&PID_0001&MI_04",StringComparison.OrdinalIgnoreCase)<0)continue;
                var h=CreateFile(p,0x80000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
                byte[] serial=new byte[128];
                if(!h.IsInvalid && HidD_GetSerialNumberString(h,serial,serial.Length) &&
                   String.Equals(Encoding.Unicode.GetString(serial).TrimEnd('\0'),Serial,StringComparison.OrdinalIgnoreCase))
                    return h;
                h.Dispose();
            }
            throw new IOException("未找到 "+Serial+" 的日志 HID。请接入 USB 并确认固件支持下载器日志。");
        }

        static string EventText(byte[] r) {
            int kind=r[3], d=r[4];
            uint v=BitConverter.ToUInt32(r,5);
            switch(kind){
                case 1:return "USB "+(v==512?"HS":"FS")+(d==0?" 已断开":" 已配置");
                case 2:return d==3?"DAP 断开":v==1?"DAP 连接 SWD":v==2?"DAP 连接 JTAG":"DAP 连接失败";
                case 3:return d==3?"复位脉冲 "+v+" ms":(d==2||d==5||d==8||d==10?"保存上电配置":"应用配置")+
                    " · 3.3V "+((v&1)!=0?"开":"关")+" · 5V "+((v&2)!=0?"开":"关")+" · 0x"+v.ToString("X3");
                case 4:return "UART · 波特率 "+v;
                case 5:return d==0?"蓝灯定位结束":"蓝灯定位 · 每组闪 "+d+" 次";
                case 16:return "BLE 连接 · 状态 0x"+d.ToString("X2")+" · 间隔 "+(v*1.25)+" ms";
                case 17:return "BLE 断开 · 原因 0x"+d.ToString("X2")+" · 状态 0x"+v.ToString("X2");
                case 18:return "BLE "+(d==0?"开始配对":d==1?"配对结束":d==2?"恢复绑定":d==3?"保存绑定":"配对阶段 "+d)+" · 状态 0x"+v.ToString("X2");
                case 19:return "BLE · "+(d==1?"允许配对":"停止新配对")+" · 已绑定 "+(v&255)+" · 状态 0x"+(v>>8).ToString("X2");
                case 20:return "BLE Secure Connections · 配置状态 0x"+d.ToString("X2");
                case 21:return "BLE · TCP "+(d==2?"已连接":d==1?"监听":"关闭");
                case 22:return "BLE 配对交互 · 输入 "+d+" · 显示 "+v;
                default:return "事件 0x"+kind.ToString("X2")+" · "+d+" / "+v;
            }
        }

        public async Task ReadLogs(Action<string> log,CancellationToken stop) {
            using(var h=OpenLog())
            using(var stream=new FileStream(h,FileAccess.Read,9,true)){
                var r=new byte[9]; // Win32 includes report ID 0
                log("HID MI_04 已打开 · "+Serial+" · "+VersionLabel);
                if(HidD_GetFeature(h,r,r.Length)&&r[1]==0x4c)log("当前状态 · "+EventText(r));
                int last=-1;
                while(!stop.IsCancellationRequested){
                    int n=await stream.ReadAsync(r,0,9,stop).ConfigureAwait(false);
                    if(n==0)throw new EndOfStreamException("日志 HID 已断开。");
                    if(n!=9||r[0]!=0||r[1]!=0x4c)throw new InvalidDataException("未知的 HID 日志格式。");
                    int gap=(r[2]-last-1)&255;
                    if(last>=0 && gap!=0)log("日志序号不连续 · 跳过 "+gap+" 条");
                    last=r[2];
                    log("#"+last.ToString("D3")+"  "+EventText(r));
                }
            }
        }
    }
}
