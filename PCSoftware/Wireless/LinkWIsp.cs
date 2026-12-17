using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace LinkE.Wireless;

// The V208 ROM ISP and LinkE IAP have different vendors despite sharing PID 55E0.
// Only IDENTIFY and READ_CONFIG are sent. Never infer board type from the USB PID.
internal static class LinkWIsp
{
    const string Lib="CH375DLL.dll";
    [DllImport(Lib)] static extern IntPtr CH375OpenDevice(int i);
    [DllImport(Lib)] static extern void CH375CloseDevice(int i);
    [DllImport(Lib)] static extern IntPtr CH375GetDeviceName(int i);
    [DllImport(Lib)] static extern bool CH375SetTimeout(int i,int wr,int rd);
    [DllImport(Lib)] static extern bool CH375WriteEndP(int i,int ep,byte[] data,ref int n);
    [DllImport(Lib)] static extern bool CH375ReadEndP(int i,int ep,[Out] byte[] data,ref int n);

    static byte[] Query(int i,byte[] message,int size)
    {
        int n=message.Length;
        if(!CH375WriteEndP(i,2,message,ref n)||n!=message.Length)throw new IOException("ISP 查询发送失败");
        var data=new byte[64];
        n=data.Length;
        if(!CH375ReadEndP(i,2,data,ref n)||n!=size||data[0]!=message[0]||data[1]!=0||data[2]!=size-4||data[3]!=0)
            throw new IOException("ISP 识别响应异常");
        return data;
    }

    internal sealed class Chip
    {
        public string Name,Uid,Path;
        public byte[] Options;
        public bool IsW=>Name=="CH32V208GBU";
        public bool Unlocked=>Options[0]==0xa5 && Options[1]==0x5a;
        public bool WriteProtected=>Options.Skip(8).Any(v=>v!=0xff);
        public string Board=>IsW?"LinkW":"LinkE";
        public string Protection=>!Unlocked?"读保护开启":WriteProtected?"存在写保护":"未保护";
        public string Identity=>Name+" · "+Uid+" · "+Protection;
        public bool Matches(Chip other)=>Name==other.Name && Uid==other.Uid && Path==other.Path && Options.SequenceEqual(other.Options);
    }
    internal static Chip Single()
    {
        if(Firmware.Count(0x1a86,0x55e0)!=1)throw new IOException("请只接一只 BOOT 设备（1A86:55E0），不要使用 IAP 模式。");
        var list=Read();
        if(list.Count!=1||Firmware.Count(0x1a86,0x55e0)!=1)throw new IOException("无法唯一识别 LinkW / LinkE 的 ISP 芯片。");
        return list[0];
    }
    static List<Chip> Read()
    {
        var found=new List<Chip>();
        for(int i=0;i<16;++i){
            IntPtr h=CH375OpenDevice(i);
            if(h==IntPtr.Zero||h==new IntPtr(-1))continue;
            try{
                var path=Marshal.PtrToStringAnsi(CH375GetDeviceName(i));
                if(path==null||path.IndexOf("#vid_1a86&pid_55e0#",StringComparison.OrdinalIgnoreCase)<0)continue;
                if(!CH375SetTimeout(i,1500,1500))throw new IOException("ISP 超时设置失败");
                byte[] cmd=new byte[21];cmd[0]=0xa1;cmd[1]=18;
                Encoding.ASCII.GetBytes("MCU ISP & WCH.CN").CopyTo(cmd,5);
                var chip=Query(i,cmd,6);
                string name=(chip[5]<<8|chip[4]) switch{
                    0x1983=>"CH32V208GBU", 0x1752=>"CH32V305FBP", _=>null
                };
                if(name==null)continue;
                var meta=Query(i,new byte[]{0xa7,2,0,0x1f,0},30);
                if(meta[4]!=0x1f||meta[5]!=0)throw new IOException("ISP 配置掩码不匹配");
                var uid=BitConverter.ToString(meta,22,8).Replace("-","");
                if(uid.All(c=>c=='0')||uid.All(c=>c=='F'))throw new IOException("ISP UID 无效。");
                found.Add(new Chip{Name=name,Uid=uid,Path=path,Options=meta.Skip(6).Take(12).ToArray()});
            }finally{CH375CloseDevice(i);}
        }
        return found;
    }
    public static int Identify()
    {
        var found=Read();
        foreach(var device in found)Console.WriteLine("USB ISP · "+device.Identity);
        if(found.Count==0)Console.WriteLine("未找到 ISP 模式的 CH32V208GBU 或 CH32V305FBP。");
        return found.Count==0?1:0;
    }
}
