using System;
using System.Linq;
using LinkE;
using System.IO.Ports;
// Run only on an idle LinkW. Opens CDC at 115200 8N1 without sending UART data.
class LinkWiredTest {
 static void Main(string[] args){
    if(args.Length!=1)throw new ArgumentException("Pass one USB LinkW probe ID.");
    var probe=Probe.Find().Single(x=>x.Serial.Equals(args[0],StringComparison.OrdinalIgnoreCase) && x.LinkWAddress!=0 && !String.IsNullOrEmpty(x.Port));
    var rates=new int[]{1200,9600,38400,57600,115200,230400,460800,921600,1000000,2000000,3000000};
    using(var port=new SerialPort(probe.Port,115200,Parity.None,8,StopBits.One)){
        port.Open();
        var reader=System.Threading.Tasks.Task.Run(()=>{for(int i=0;i<300;i++){
            var status=probe.Read();
            if(status.HighSpeed)throw new Exception("Invalid link speed");
        }});
        try{
            for(int j=0;j<10;j++)foreach(var rate in rates){port.BaudRate=rate;if(port.BaudRate!=rate)throw new Exception("set failed");}
        }finally{port.BaudRate=115200;}
        reader.Wait();
        Console.WriteLine("PASS "+probe+" 300 HID reads and 110 CDC line changes; 115200 8N1 restored. No UART payload.");
    }
 }
}
