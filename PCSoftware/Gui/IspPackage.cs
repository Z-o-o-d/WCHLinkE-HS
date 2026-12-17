#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using LinkE;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using LinkE.Wireless;
using Chip=LinkE.Wireless.LinkWIsp.Chip;
namespace LinkEGui;

internal sealed class IspRecovery(string message,bool reinsert) : IOException(message)
{
    internal bool Reinsert=>reinsert;
}

// WCHISPStudio 4.1, CH32V command-line interface (manual 2.2).
// The tool has no UID selector. Keep only one ROM ISP connected and check its
// identity again after confirmation, immediately before handing it the HEX.
internal sealed class IspPackage
{
    static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    internal static readonly string Tools=Path.Combine(Root,"WCH","WCHISPTool");
    internal static readonly string Studio=Path.Combine(Tools,"WchIspStudio.exe");
    static readonly string Launcher=Path.Combine(Tools,"WCHISPTool_CH32Vxxx","WCHISPTool_CH32Vxxx.exe");
    internal const string LinkWHexName="LinkW-BLE-CH32V208-WCHISP.hex";
    internal static string LinkWHexPath=>Path.Combine(Root,"LinkW",LinkWHexName);
    public readonly Chip Device;
    public readonly string Version,Filename,Checksum;
    readonly byte[] hex;

    public IspPackage(Chip device)
    {
        Device=device;
        string version;
        byte[] app;
        if(device.IsW){
            Filename=LinkWHexName;
            app=Firmware.ReadLinkW(out version);
        }else{
            if(device.Name!="CH32V305FBP")throw new InvalidDataException("不支持的 ISP 芯片。");
            Filename="LinkE-HS-CH32V305-WCHISP.hex";
            app=Firmware.ReadApp("hs");
            version=Firmware.ImageVersion()??throw new InvalidDataException("找不到 LinkE 版本。");
        }
        Version=Firmware.VersionLabel(version);
        string file=Path.Combine(Root,device.IsW?"LinkW":"",Filename);
        if(!File.Exists(file)||new FileInfo(file).Length>512*1024)throw new InvalidDataException("请检查完整 HEX · "+Filename);
        hex=File.ReadAllBytes(file);
        CheckImage(hex,app,device.IsW);
        Checksum=Firmware.Hash(hex);
    }

    internal static void CheckImage(byte[] input,byte[] app,bool linkW)
    {
        var image=new List<byte>();
        int page=-1;
        bool eof=false;
        using var lines=new StringReader(Encoding.ASCII.GetString(input));
        string? line;
        while((line=lines.ReadLine())!=null){
            if(eof||line.Length<11||line.Length>43||line[0]!=':'||line.Length%2!=1||!line.Skip(1).All(Uri.IsHexDigit))
                throw new InvalidDataException("Intel HEX 格式错误。");
            var b=new byte[line.Length/2];
            for(int i=0;i<b.Length;i++)b[i]=Convert.ToByte(line.Substring(1+2*i,2),16);
            int n=b[0],addr=b[1]*256+b[2];
            if(b.Length!=n+5||(b.Sum(v=>(int)v)&255)!=0)throw new InvalidDataException("HEX 记录校验失败。");
            if(b[3]==4&&n==2&&addr==0&&b[4]==0&&b[5]<=1)page=b[5];
            else if(b[3]==1&&n==0&&addr==0)eof=true;
            else if(b[3]==0&&n>0&&page*65536+addr==image.Count&&addr+n<=65536&&image.Count+n<=0x1e000)
                image.AddRange(b.Skip(4).Take(n));
            else throw new InvalidDataException("HEX 地址有间断、重叠或越界。");
        }
        string expected=linkW?"B329938BE7C91D0BD30FE5CD1A685E3BA5B45DA38E10196FB695E06DAD5BDB93":
            "E9153594705B1F6AF8D66FBB222746648FCDB4FA6D91808C0116EA53B3F3E0E9";
        if(!eof||image.Count!=8192+app.Length||Firmware.Hash(image.Take(8192).ToArray())!=expected||
            !image.Skip(8192).SequenceEqual(app))throw new InvalidDataException("HEX 内的原厂引导或应用与板型、BIN 不匹配。");
    }

    string Config(string file)
    {
        byte[] option=Device.Options;
        // The CH32V 4.1 utility additionally requires the three switches after PD7Multiplexing.
        var values=new[]{
            "[Public]","MCUName="+Device.Name,"bMCULine="+(Device.IsW?9:7),"bMCUType="+(Device.IsW?131:82),
            "swzUserFile1="+file,"swzUserFile2=.","swzUserFile3=.","swzUserFile4=.","swzUserFile5=.",
            "IsUserFile1Sel=1","IsUserFile2Sel=0","IsUserFile3Sel=0","IsUserFile4Sel=0","IsUserFile5Sel=0",
            "[CH32VUICfg]","bDnInterType=0","IsStopRst="+((option[2]>>1)&1),"IsStandbyRst="+((option[2]>>2)&1),
            "IsEnableLongRest=0","IsIwdgSw="+(option[2]&1),"IsCodeProtect=0","IsEraseAllCFlash=0","IsAfterDownRest=0",
            $"DATA0=0x{option[4]:X2}",$"DATA1=0x{option[6]:X2}",$"WRP0=0x{option[8]:X2}",$"WRP1=0x{option[9]:X2}",
            $"WRP2=0x{option[10]:X2}",$"WRP3=0x{option[11]:X2}","Baud=115200",
            Device.IsW?"UserMem=ROM 128KB + RAMX 64KB":"UserMem=ROM 128KB + RAMX 32KB",
            "PD7Multiplexing=0","CANOfflineRecovery=0","IsSerialNoBtnDwnld=0","IsUSBFSDwnld=1"
        };
        return string.Join("\r\n",values)+"\r\n";
    }

    internal static string Result(string output,int exit,string operation)
    {
        // Failures from the 4.1 tool also return process exit code 0.
        var code=Regex.Match(output,@"""Code""\s*:\s*(\d+)");
        var fail=Regex.IsMatch(output,@"""Status""\s*:\s*""Fail",RegexOptions.IgnoreCase);
        if(exit!=0||fail||code.Success&&code.Groups[1].Value!="0"){
            string value=code.Success?code.Groups[1].Value:exit.ToString();
            if(value=="5" && output.Contains("Deprotect succeed"))
                throw new IspRecovery("解除保护后未找到设备（代码 5）。请按住 BOOT 重插，重新选中同一 UID 后用原厂工具下载。",true);
            if(operation=="下载"&&value=="12")
                throw new IspRecovery("解除读保护失败（代码 12）。请在原厂工具核对读保护状态。",false);
            string why=value switch {
                "1"=>"参数错误","2"=>"配置文件无效","3"=>"设置 ISP 参数失败","4"=>"串口无效","5"=>"未找到 USB 设备",
                "6"=>"芯片不匹配","7"=>"无法读取芯片信息","8"=>"HEX 路径无效","9"=>"文件长度错误","10"=>"文件读取失败",
                "11"=>"HEX 转换失败","12"=>"解除读保护失败","13"=>"写入失败","14"=>"校验失败",_=>"请检查原厂工具输出"
            };
            throw new IOException($"WCH ISP {operation} · {value} · {why}");
        }
        if(operation=="UID"){
            var match=Regex.Match(output,@"Device\s+UID\s*:\s*((?:[0-9a-fA-F]{2}-){7}[0-9a-fA-F]{2})\b");
            if(match.Success)return match.Groups[1].Value.Replace("-","").ToUpperInvariant();
        }else if(code.Success && Regex.IsMatch(output,@"""Status""\s*:\s*""Finished""",RegexOptions.IgnoreCase))
            return "OK";
        throw new IOException("WCH ISP 未确认"+operation+"结果，请查看日志。");
    }

    public void CheckUid(Action<string> log)=>Invoke(log,false);
    public void Program(Action<string> log)=>Invoke(log,true);
    internal static void Guard(Chip expected,Chip current)
    {
        if(!expected.Matches(current))throw new IOException("ISP 设备或保护状态已变化，请重新识别。");
        if(!current.Unlocked)throw new IOException("读保护开启或状态未知。保留保护请用 IAP，完整写入请先核对保护状态。");
        if(current.WriteProtected)throw new IOException("存在写保护，停止操作。");
    }

    void Invoke(Action<string> log,bool write)
    {
        Guard(Device,LinkWIsp.Single());
        if(!File.Exists(Launcher))throw new FileNotFoundException("缺少 WCHISPStudio，请用 package-wch.ps1 -IspOnly 导入。");
        using var mutex=new Mutex(false,@"Local\LinkE-WCHISP-USB",out bool created);
        if(!created)throw new IOException("其他窗口正在使用 USB ISP。");
        string dir=Path.Combine(Path.GetTempPath(),"LinkE-ISP-"+Guid.NewGuid().ToString("N"));
        string file=Path.Combine(dir,Filename),ini=Path.Combine(dir,"probe.ini");
        Directory.CreateDirectory(dir);
        try{
            File.WriteAllBytes(file,hex);
            File.WriteAllText(ini,Config(file),Encoding.Default);
            using var lockHex=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            using var lockConfig=new FileStream(ini,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(Firmware.Hash(File.ReadAllBytes(file))!=Checksum)throw new InvalidDataException("临时 HEX 校验失败。");
            string RunTool(string op,string args)
            {
                var info=new ProcessStartInfo(Launcher,$"-c \"{ini}\" "+args){
                    WorkingDirectory=Path.GetDirectoryName(Launcher),CreateNoWindow=true,
                    WindowStyle=ProcessWindowStyle.Hidden,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true
                };
                using var proc=Process.Start(info)??throw new IOException("无法启动 WCH ISP。");
                var std=proc.StandardOutput.ReadToEndAsync();
                var errors=proc.StandardError.ReadToEndAsync();
                if(!proc.WaitForExit(45000)){
                    log("仍在等待 WCH ISP，勿拔线或断电。");
                    proc.WaitForExit();
                }
                string output=std.GetAwaiter().GetResult()+"\n"+errors.GetAwaiter().GetResult();
                foreach(string line in output.Split('\n').Select(v=>v.Trim()).Where(v=>v.StartsWith("{")&&
                    (!v.Contains("Progress")||v.Contains("100%"))))log(line);
                return Result(output,proc.ExitCode,op);
            }
            if(Firmware.Count(0x1a86,0x55e0)!=1||RunTool("UID","-u get")!=Device.Uid)
                throw new IOException("官方工具识别的 UID 与所选 ISP 设备不一致。");
            log("WCH ISP 已核对 UID · "+Device.Uid);
            if(!write)return;
            Guard(Device,LinkWIsp.Single());
            log("WCH ISP 正在写入 · "+Filename);
            RunTool("下载",$"-o download -f \"{file}\"");
            log("原厂工具报告写入结束，正在单独校验。");
            if(Firmware.Count(0x1a86,0x55e0)!=1||RunTool("UID","-u get")!=Device.Uid)
                throw new IOException("写入后设备已离开 ISP 或 UID 已变化，未完成校验。");
            RunTool("校验",$"-o verify -f \"{file}\"");
        }finally{
            try{File.Delete(ini);File.Delete(file);Directory.Delete(dir);}
            catch(IOException){log("ISP 临时目录仍被占用 · "+dir);}
            catch(UnauthorizedAccessException){log("无法清理 ISP 临时目录 · "+dir);}
        }
    }
}
