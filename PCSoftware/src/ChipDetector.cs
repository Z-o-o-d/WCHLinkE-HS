using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;

namespace LinkE {
    public static class ChipDetector {
        static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string Table=Path.Combine(Root,"chip-id.csv");
        static uint Hex(string s) {
            if(!Regex.IsMatch(s,@"^0x[0-9a-fA-F]{1,8}$")) throw new FormatException("需要 0x 开头的 32 位十六进制 ID");
            return UInt32.Parse(s.Substring(2),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
        }
        public static string Lookup(string bus,string value) {
            if(String.Equals(bus,"sdi",StringComparison.OrdinalIgnoreCase)) bus="rv";
            uint id=Hex(value);
            var rows=new List<string>();
            foreach(string line in File.ReadLines(Table,Encoding.UTF8).Skip(1)) {
                if(String.IsNullOrWhiteSpace(line)) continue;
                string[] c=line.Split(',');
                if(c.Length!=5) throw new FormatException("chip-id.csv 需要五列");
                if(!bus.Equals(c[0],StringComparison.OrdinalIgnoreCase)) continue;
                uint mask=Hex(c[2]);
                if((id&mask)==Hex(c[1])) rows.Add(c[3]+"  ·  "+c[4]);
            }
            return rows.Count==0 ? "未收录该 ID，请核对芯片手册。":"候选型号（可能共用 ID）"+Environment.NewLine+String.Join(Environment.NewLine,rows);
        }
        static string Field(string s,string pat) {
            return Regex.Match(s,pat,RegexOptions.IgnoreCase).Groups[1].Value;
        }
        public static void Detect(Probe probe,string bus,Action<string> report) {
            bool swd=String.Equals(bus,"swd",StringComparison.OrdinalIgnoreCase);
            bool sdi=String.Equals(bus,"sdi",StringComparison.OrdinalIgnoreCase);
            if(!swd && !sdi && !String.Equals(bus,"jtag",StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("swd | jtag | sdi");
            if(!Regex.IsMatch(probe.Serial,@"\A[0-9A-Fa-f]{8,10}\z") || Probe.Find().Count(p=>p.Serial==probe.Serial)!=1)
                throw new IOException("需要唯一的下载器序列号。");
            string cmd=sdi?"init; wch_chip_id; echo [targets]":swd?
                "swd newdap detect cpu -irlen 4; dap create detect.dap -chain-position detect.cpu; target create detect.cpu cortex_m -dap detect.dap; init; echo [mdw 0xe000ed00]; echo [mdw 0xe0042000]":
                "jtag newtap detect cpu -irlen 5; init; scan_chain";
            var start=new ProcessStartInfo {
                WorkingDirectory=Root,FileName=Path.Combine(Root,"OpenOCD","openocd.exe"),
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true,
                Arguments="-f "+(sdi?"wch-sdi.cfg":swd?"swd.cfg":"linke.cfg")+" -c \"adapter serial "+probe.Serial+
                    "; gdb port disabled; tcl port disabled; telnet port disabled; "+cmd+"; shutdown\""
            };
            string log=Run(start);
            if(log.IndexOf("serial="+probe.Serial,StringComparison.OrdinalIgnoreCase)<0)
                throw new IOException("未打开指定探针，请关闭其他调试工具并刷新。");
            Decode(bus,log,report);
        }
        public static void DetectRv(Action<string> report) {
            if(Firmware.Count(0x1a86,0x8010)!=1) throw new IOException("请仅连接一只原厂 RV 模式的 WCH-LinkE。");
            string dir=Path.Combine(Root,"OpenOCD-RV");
            string log=Run(new ProcessStartInfo {
                WorkingDirectory=dir,FileName=Path.Combine(dir,"openocd.exe"),
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true,
                Arguments="-f wch-dual-core.cfg -c \"wch_riscv.cpu.0 configure -gdb-port disabled; "+
                    "wch_riscv.cpu.1 configure -gdb-port disabled; gdb_port disabled; tcl_port disabled; "+
                    "telnet_port disabled; init; echo [mdw 0x1ffff704]; shutdown\""
            });
            Decode("rv",log,report);
        }
        static string Run(ProcessStartInfo start) {
            using(var p=Process.Start(start)) {
                var stdout=p.StandardOutput.ReadToEndAsync();
                var stderr=p.StandardError.ReadToEndAsync();
                if(!p.WaitForExit(12000)) {p.Kill(); throw new TimeoutException("识别超时，请检查供电和接线。");}
                string log=stdout.Result+"\n"+stderr.Result;
                if(p.ExitCode!=0) {
                    string reason=log.Split('\n').FirstOrDefault(l=>l.StartsWith("Error:"));
                    throw new IOException("OpenOCD 识别失败 "+p.ExitCode+" "+reason);
                }
                return log;
            }
        }
        public static void Decode(string bus,string log,Action<string> report) {
            bool swd=String.Equals(bus,"swd",StringComparison.OrdinalIgnoreCase);
            bool rv=String.Equals(bus,"rv",StringComparison.OrdinalIgnoreCase) || String.Equals(bus,"sdi",StringComparison.OrdinalIgnoreCase);
            string id=rv?Field(log,@"0x1ffff704:\s*([0-9a-f]{8})"):
                swd?Field(log,@"0xe0042000:\s*([0-9a-f]{8})"):Field(log,@"tap/device found:\s*0x([0-9a-f]{8})");
            string cpu=Field(log,@"0xe000ed00:\s*([0-9a-f]{8})");
            string dp=Field(log,@"SWD DPIDR\s+0x([0-9a-f]{8})");
            if(id.Length!=8 || id=="00000000" || id.ToUpperInvariant()=="FFFFFFFF") {
                if(dp.Length==8) report("SWD DPIDR 0x"+dp);
                if(cpu.Length==8) report("CPUID 0x"+cpu);
                throw new IOException("无有效 Chip ID。请检查接口选择、目标板供电、接线和芯片是否支持此地址。");
            }
            string raw="0x"+id.ToUpperInvariant();
            report((rv?"RV SDI Chip ID  ":swd?"SWD Chip ID (DBG_ID)  ":"JTAG IDCODE  ")+raw);
            if(rv && (log.Contains("found 2 harts") ||
               (log.Contains("[ch32h417.cpu0] Examination succeed") && log.Contains("[ch32h417.cpu1] Examination succeed"))))
                report("RISC-V  ·  2 harts");
            if(swd && cpu.Length==8 && dp.Length==8) report("CPUID 0x"+cpu.ToUpperInvariant()+"    DPIDR 0x"+dp.ToUpperInvariant());
            report(Lookup(bus,raw));
        }
    }
}
