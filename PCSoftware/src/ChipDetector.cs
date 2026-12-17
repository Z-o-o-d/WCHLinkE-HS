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
        static string Normalize(string bus) {
            switch(bus.ToUpperInvariant()) {
                case "SWD": case "ARM-SWD": return "ARM-SWD";
                case "RV": case "SDI": case "WCH-SDI": return "WCH-SDI";
                case "RV-SWD": return "RV-SWD";
                case "JTAG": return "JTAG";
                default: throw new ArgumentException("WCH-SDI | JTAG | ARM-SWD | RV-SWD");
            }
        }
        public static IEnumerable<string[]> Rows() {
            int lineNo=1;
            foreach(string line in File.ReadLines(Table,Encoding.UTF8).Skip(1)) {
                lineNo++;
                if(String.IsNullOrWhiteSpace(line)) continue;
                string[] c=line.Split(',');
                if(c.Length==5) c=c.Concat(new[]{"","参考"}).ToArray();
                if(c.Length!=7 || (Hex(c[1]) & Hex(c[2]))!=Hex(c[1]) || Hex(c[2])==0)
                    throw new FormatException("chip-id.csv 第 "+lineNo+" 行无效");
                c[0]=Normalize(c[0]);
                yield return c;
            }
        }
        public static string Lookup(string bus,string value) {return Guess(bus,value,null);}
        static string Guess(string bus,string value,string source) {
            string key=Normalize(bus);
            uint id=Hex(value);
            if(id==0 || id==uint.MaxValue) return "无有效 ID。";
            var choices=Rows().Where(c=>(c[0]==key || (key=="RV-SWD" && c[0]=="WCH-SDI"))
                && (source==null || (c[6]!="离线" && (c[5]=="" || c[5].Equals(source,StringComparison.OrdinalIgnoreCase)
                    || (c[5]=="TAP" && source.StartsWith("TAP+",StringComparison.Ordinal)))))
                && (id & Hex(c[2]))==Hex(c[1]))
                .OrderByDescending(c=>Hex(c[2])).Select(c=>c[3]).Distinct().ToArray();
            if(choices.Length==0) return "未收录此 ID，暂时无法判断系列。";
            return "推测型号  "+String.Join("  /  ",choices);
        }
        static string Field(string s,string pat) {
            return Regex.Match(s,pat,RegexOptions.IgnoreCase).Groups[1].Value;
        }
        public static string[] MapInterfaces(string modes,int count) {
            var buses=modes.Split(',').Select(s=>Normalize(s.Trim())).ToArray();
            if(buses.Length==1) return Enumerable.Repeat(buses[0],count).ToArray();
            if(buses.Length!=count)throw new ArgumentException("请提供一个通用接口或为每只下载器依次指定一个接口。");
            return buses;
        }
        public static void Detect(Probe probe,string bus,Action<string> report) {
            if(!Regex.IsMatch(probe.Serial,@"\A[0-9A-Fa-f]{8,10}\z") || Probe.Find().Count(p=>p.Serial==probe.Serial)!=1)
                throw new IOException("需要唯一的下载器序列号。");
            if(probe.Read().Current.DebugHighZ)throw new IOException("下载口已高阻，请先恢复下载口。");
            DetectCore(probe.Serial,0,bus,report);
        }
        public static void DetectTcp(string serial,int port,string bus,Action<string> report) {
            if(serial==null||!Regex.IsMatch(serial,@"\A[0-9A-Fa-f]{10}\z")||port<1||port>65535)
                throw new ArgumentException("无效的 LinkW ID 或 TCP 端口。");
            DetectCore(serial,port,bus,report);
        }
        static void DetectCore(string serial,int port,string bus,Action<string> report) {
            bus=Normalize(bus);
            bool swd=bus=="ARM-SWD", rv=bus=="RV-SWD", sdi=bus=="WCH-SDI" || rv;
            // Let OpenOCD discover each TAP and its IR length. Do not retry with a hardware reset.
            string cmd=sdi?"init; wch_chip_id; echo [targets]":swd?"init; arm_ids":
                "proc jtag_init {} {jtag arp_init}; init; scan_chain";
            string config=sdi?"wch-id.cfg":swd?"arm-id.cfg":"linke.cfg";
            var start=new ProcessStartInfo {
                WorkingDirectory=Root,FileName=Path.Combine(Root,"OpenOCD","openocd.exe"),
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true,
                Arguments=(port==0?"":"-c \"set LINKW_PORT "+port+"\" ")+(sdi?"-c \"set wch_mode "+(rv?"5":"4")+"\" ":"")+"-f "+config+" -c \""+
                    (port==0?"adapter serial "+serial:"adapter speed 1000")+
                    "; gdb port disabled; tcl port disabled; telnet port disabled; "+cmd+"; shutdown\""
            };
            string log=Run(start,port==0?12000:30000,port==0);
            string opened=port==0?@"\bserial=":@"\bSerial#\s*=\s*";
            if(!Regex.IsMatch(log,opened+Regex.Escape(serial)+@"\b",RegexOptions.IgnoreCase))
                throw new IOException("未打开指定探针，请关闭其他调试工具并刷新。");
            if(sdi && log.IndexOf("Returned data 00",StringComparison.OrdinalIgnoreCase)<0)
                throw new IOException("探针未建立 "+bus+" 连接，请检查固件版本和目标接线。");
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
        static string Run(ProcessStartInfo start,int timeout=12000,bool retryOpen=false) {
            using(var p=Process.Start(start)) {
                var stdout=p.StandardOutput.ReadToEndAsync();
                var stderr=p.StandardError.ReadToEndAsync();
                if(!p.WaitForExit(timeout)) {p.Kill(); throw new TimeoutException("识别超时，请检查供电和接线。");}
                string log=stdout.Result+"\n"+stderr.Result;
                if(p.ExitCode!=0) {
                    // WinUSB may be briefly busy while a parallel process enumerates
                    // serial numbers. Never reissue a command once an adapter opened.
                    if(retryOpen && log.IndexOf("could not open device 0x1209:0x0001: Access denied",StringComparison.OrdinalIgnoreCase)>=0
                        && log.IndexOf("Using CMSIS-DAP",StringComparison.OrdinalIgnoreCase)<0
                        && log.IndexOf("CMSIS-DAP: Serial#",StringComparison.OrdinalIgnoreCase)<0){
                        System.Threading.Thread.Sleep(250);
                        return Run(start,timeout,false);
                    }
                    string reason=log.Split('\n').FirstOrDefault(l=>l.StartsWith("Error:"));
                    if (log.IndexOf("Returned data ff",StringComparison.OrdinalIgnoreCase)>=0)
                        throw new IOException("探针未建立连接，请核对接口、目标接线和探针固件版本。");
                    throw new IOException("OpenOCD 识别失败 "+p.ExitCode+" "+reason);
                }
                return log;
            }
        }
        static void DecodeJtag(string log,Action<string> report) {
            var ids=Regex.Matches(log,@"tap/device found:\s*0x([0-9a-f]{8})\b",RegexOptions.IgnoreCase)
                .Cast<Match>().Select(m=>"0x"+m.Groups[1].Value.ToUpperInvariant()).ToArray();
            if(ids.Length==0 || ids.Any(id=>id=="0x00000000" || id=="0xFFFFFFFF") ||
               log.Contains("JTAG scan chain interrogation failed"))
                throw new IOException("未读到有效 JTAG 链，请检查接线、供电和 nTRST 电平。");
            report("JTAG TAP ID  "+String.Join("  /  ",ids));
            if(log.Contains("IR capture error")) report("指令寄存器检查失败，请核对 JTAG 链。");
            // A shared ARM core or ETB alone does not identify the board.
            string source=ids.Length==1?"TAP":"TAP+"+String.Join("+",ids.Skip(1));
            report(Guess("JTAG",ids[0],source));
        }
        public static void Decode(string bus,string log,Action<string> report) {
            bus=Normalize(bus);
            if(bus=="JTAG") {DecodeJtag(log,report);return;}
            bool arm=bus=="ARM-SWD";
            string address="0x1FFFF704";
            string id="";
            if(arm) {
                var match=Regex.Match(log,@"(0x(?:e0042000|e0044000|40015800|40013400|40007080|5c001000|10000100|41002018)):\s*([0-9a-f]{8})\b",RegexOptions.IgnoreCase);
                address=match.Groups[1].Value;
                id=match.Groups[2].Value;
            } else id=Field(log,@"0x1ffff704:\s*([0-9a-f]{8})");
            string cpu=Field(log,@"0xe000ed00:\s*([0-9a-f]{8})");
            string dp=Field(log,@"SWD DPIDR\s+0x([0-9a-f]{8})");
            if(id.Length!=8 || id=="00000000" || id.ToUpperInvariant()=="FFFFFFFF") {
                if(dp.Length==8) report("SWD DPIDR 0x"+dp);
                if(cpu.Length==8) report("CPUID 0x"+cpu);
                throw new IOException("未读到有效 Chip ID，请核对接口选择、接线和供电。");
            }
            string raw="0x"+id.ToUpperInvariant();
            report(bus+" Chip ID  "+raw);
            if(log.Contains("found 2 harts") || (log.Contains("[ch32h417.cpu0] Examination succeed") &&
                log.Contains("[ch32h417.cpu1] Examination succeed"))) report("RISC-V  ·  2 harts");
            if(arm && cpu.Length==8) report("CPUID 0x"+cpu.ToUpperInvariant()+"   "+address+
                (dp.Length==8?"    DPIDR 0x"+dp.ToUpperInvariant():""));
            report(Guess(bus,raw,address));
        }
    }
}
