using System;
using System.Collections.Generic;
using LinkE;

class DetectorTests {
    static void Check(bool ok) { if(!ok) throw new Exception("Unexpected ID result"); }
    public static void Main() {
        Check(new Outputs().Drive==ResetDrive.OpenDrain);
        var decode=typeof(Probe).GetMethod("DecodeState",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        for(int bits=0;bits<16;bits++) {
            bool hs=(bits&1)!=0, support=(bits&2)!=0;
            byte[] report={0,76,69,72,83,2,19,(byte)(19|(hs?128:0)),(byte)(7|((bits&14)<<2))};
            var state=(ProbeState)decode.Invoke(null,new object[]{report});
            Check(state.HighSpeed==hs && state.SupportsResetDrive==support);
            Check((state.Current.Drive==ResetDrive.PushPull)==(support && (bits&4)!=0));
            Check((state.Defaults.Drive==ResetDrive.PushPull)==(support && (bits&8)!=0));
        }
        for(int current=0;current<3;current++) for(int boot=0;boot<3;boot++) {
            byte flags=(byte)(15|(current==1?16:current==2?64:0)|(boot==1?32:boot==2?128:0));
            byte[] report={0,76,69,72,83,2,147,147,flags};
            var state=(ProbeState)decode.Invoke(null,new object[]{report});
            Check(state.SupportsResetPullUp && state.HighSpeed && state.PinHigh);
            Check((int)state.Current.Drive==current && (int)state.Defaults.Drive==boot);
        }
        for(int bits=0;bits<512;bits++) {
            var o=Outputs.DecodeConfig(bits);
            bool valid=(bits&384)!=384 && (bits&24)!=24 && !(o.ResetHighZ && o.ResetLow);
            try {Check(o.EncodeConfig()==bits && valid && o.Encode()==(bits&127));}
            catch(ArgumentException) {Check(!valid);}
        }
        Console.WriteLine("RST drive and USB speed flags passed");
        var results=new List<string>();
        ChipDetector.Decode("swd","Info : SWD DPIDR 0x2ba01477\n0xe000ed00: 410fc241 \n0xe0042000: 22020419 \n",results.Add);
        Check(results[0].Contains("0x22020419") && results[1].Contains("0x410FC241"));
        Check(results[2].Contains("GD32F4") && results[2].Contains("STM32F42"));
        results.Clear();
        ChipDetector.Decode("jtag","Info : JTAG tap: detect.cpu tap/device found: 0x1000563d (mfg: 0x31e)",results.Add);
        Check(results[0].Contains("0x1000563D") && results[1].Contains("HPM5E31"));
        Check(!ChipDetector.Lookup("swd","0x1000563D").Contains("HPM5E31"));
        const string armTap="Info : JTAG tap: auto0.tap tap/device found: 0x07926447\n";
        results.Clear();
        ChipDetector.Decode("JTAG",armTap,results.Add);
        Check(!results[1].Contains("ERTEC"));
        results.Clear();
        ChipDetector.Decode("JTAG",armTap+"Info : JTAG tap: auto1.tap tap/device found: 0x2b900f0f\n",results.Add);
        Check(results[0].Contains("0x07926447") && results[0].Contains("0x2B900F0F") && results[1].Contains("ERTEC 200P-3"));
        results.Clear();
        ChipDetector.Decode("rv","0x1ffff704: 4172052d",results.Add);
        Check(results[0].Contains("0x4172052D") && results[1].Contains("CH32H417WEU"));
        Check(ChipDetector.Lookup("ARM-SWD","0x10016410").Contains("GD32F103"));
        Check(ChipDetector.Lookup("ARM-SWD","0x70084540").Contains("AT32F435"));
        Check(ChipDetector.Lookup("ARM-SWD","0x10010005").Contains("SAMD21G18A"));
        Check(ChipDetector.Lookup("JTAG","0x00005c25").Contains("ESP32-C3"));
        Check(ChipDetector.Lookup("RV-SWD","0x30700528").Contains("CH32V307"));
        Check(ChipDetector.Lookup("WCH-SDI","0x4172057d").Contains("CH32H417WEU"));
        Check(!ChipDetector.Lookup("ARM-SWD","0xffffffff").Contains("STM32"));
        results.Clear();
        ChipDetector.Decode("ARM-SWD","0x40015800: 10000410",results.Add);
        Check(results[1].Contains("GD32E230") && !results[1].Contains("GD32F103"));
        results.Clear();
        ChipDetector.Decode("ARM-SWD","0x10000100: 00052840",results.Add);
        Check(results[1].Contains("nRF52840"));
        string[] buses=ChipDetector.MapInterfaces("JTAG, ARM-SWD",2);
        Check(buses.Length==2 && buses[0]=="JTAG" && buses[1]=="ARM-SWD");
        Check(ChipDetector.MapInterfaces("swd",2)[1]=="ARM-SWD");
        bool badPair=false;
        try { ChipDetector.MapInterfaces("JTAG,ARM-SWD",3); } catch(ArgumentException) {badPair=true;}
        Check(badPair);
        int rules=0;
        foreach(var row in ChipDetector.Rows()) {
            Check(ChipDetector.Lookup(row[0],row[1]).Contains(row[3]));
            rules++;
        }
        Console.WriteLine("Table rows tested: "+rules);
        bool rejected=false;
        try { ChipDetector.Decode("swd","0xe0042000: ffffffff",results.Add); }
        catch(System.IO.IOException) { rejected=true; }
        Check(rejected);
        Console.WriteLine("Chip ID tests passed");
    }
}
