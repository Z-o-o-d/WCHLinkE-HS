using System;
using System.Collections.Generic;
using LinkE;

class DetectorTests {
    static void Check(bool ok) { if(!ok) throw new Exception("Unexpected ID result"); }
    public static void Main() {
        var results=new List<string>();
        ChipDetector.Decode("swd","Info : SWD DPIDR 0x2ba01477\n0xe000ed00: 410fc241 \n0xe0042000: 22020419 \n",results.Add);
        Check(results[0].Contains("0x22020419") && results[1].Contains("0x410FC241"));
        Check(results[2].Contains("GD32F4") && results[2].Contains("STM32F42"));
        results.Clear();
        ChipDetector.Decode("jtag","Info : JTAG tap: detect.cpu tap/device found: 0x1000563d (mfg: 0x31e)",results.Add);
        Check(results[0].Contains("0x1000563D") && results[1].Contains("HPM5E31"));
        Check(!ChipDetector.Lookup("swd","0x1000563D").Contains("HPM5E31"));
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
