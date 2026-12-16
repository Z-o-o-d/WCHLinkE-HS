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
        bool rejected=false;
        try { ChipDetector.Decode("swd","0xe0042000: ffffffff",results.Add); }
        catch(System.IO.IOException) { rejected=true; }
        Check(rejected);
        Console.WriteLine("Chip ID tests passed");
    }
}
