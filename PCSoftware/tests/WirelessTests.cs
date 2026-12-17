using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LinkE.Wireless;

internal static class WirelessTests
{
    static void Expect(bool yes,string why){if(!yes)throw new Exception(why);}
    static async Task Main(string[] args)
    {
        var path=Path.GetFullPath(args[0]);
        var dir=Path.GetFullPath(args[1]);
        var bleOnly=new List<byte>();
        await DapServer.Run(0,_=>throw new Exception("BLE-only must never handle DAP"),
            s=>{bleOnly.Add(s);return Task.CompletedTask;},()=>bleOnly.Count<2,new CancellationTokenSource(5000).Token,Console.WriteLine);
        Expect(bleOnly.SequenceEqual(new byte[]{0,0}),"BLE-only must keep single flash");
        Console.WriteLine("PASS BLE only · single flash");
        var frames=new Fragments();
        for(int n=1;n<=64;n++){
            var input=Enumerable.Range(1,n).Select(i=>(byte)i).ToArray();
            var t=frames.Begin();
            foreach(var chunk in frames.Split(input))frames.Receive(chunk);
            Expect((await t).SequenceEqual(input),"fragment");
        }
        var bad=frames.Begin();
        frames.Receive(new byte[]{65,0,32,32,1});
        Expect(bad.IsFaulted,"invalid offset");
        try{await bad;}catch(InvalidDataException){}
        Expect(Fragments.Crc16(System.Text.Encoding.ASCII.GetBytes("123456789"))==0x29b1,"CRC16");
        var request=Enumerable.Range(0,64).Select(i=>(byte)i).ToArray();
        for(int drop=0;drop<4;drop++){
            int replay=0,sent=0;
            var parts=new List<byte[]>();
            Task Send(byte[] part){
                if(part.Length==4){
                    Expect(BitConverter.ToUInt16(part,2)==Fragments.Crc16(request),"replay CRC");
                    foreach(var piece in parts.AsEnumerable().Reverse())frames.Receive(piece);
                }else{
                    parts.Add(part);
                    if(sent++!=drop)frames.Receive(part);
                }
                return Task.CompletedTask;
            }
            var data=await frames.Transfer(request,Send,true,()=>replay++,20);
            Expect(data.SequenceEqual(request)&&sent==4&&replay==1,"missing/duplicate/out of order");
        }
        int attempts=0,acks=0;
        var ack=await frames.Transfer(new byte[]{42},part=>{
            if(attempts++==0)throw new IOException("lost ACK");
            frames.Receive(part);return Task.CompletedTask;
        },true,()=>acks++,20);
        Expect(ack[0]==42&&acks==1&&attempts==2,"write retry");
        int writes=0,retries=0;
        try{
            await frames.Transfer(new byte[]{0},part=>{writes++;return Task.CompletedTask;},true,()=>retries++,10);
            throw new Exception("unbounded replay");
        }catch(TimeoutException){Expect(writes==3&&retries==2,"retry bound");}
        Console.WriteLine("PASS replay / duplicate / reordering / bounded failure");
        // One failed DAP request ends the client only. The same listener
        // must be able to accept the next connection on the same port.
        {
            var temp=new TcpListener(IPAddress.Loopback,0);
            temp.Start();
            int port=((IPEndPoint)temp.LocalEndpoint).Port;
            temp.Stop();
            using var stop=new CancellationTokenSource(5000);
            int calls=0;
            Task<byte[]> Exchange(byte[] request){
                if(++calls==1)throw new TimeoutException("模拟响应超时");
                return Task.FromResult(new byte[]{request[0],0});
            }
            var run=DapServer.Run(port,Exchange,_=>Task.CompletedTask,()=>true,stop.Token,Console.WriteLine);
            for(int i=0;i<2;i++){
                using var client=new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback,port);
                var stream=client.GetStream();
                var frame=new byte[]{68,65,80,0,1,0,1,0,3};
                await stream.WriteAsync(frame,0,frame.Length);
                var bytes=new byte[10];
                int done=0;
                while(done<bytes.Length){
                    int n=await stream.ReadAsync(bytes,done,bytes.Length-done);
                    if(n==0)break;
                    done+=n;
                }
                Expect(i==0?done==0:done==10&&bytes[6]==2&&bytes[8]==3,"recover listener after timeout");
            }
            stop.Cancel();
            try{await run;}catch(OperationCanceledException){}
            Expect(calls==2,"no automatic re-execution after timeout");
            Console.WriteLine("PASS same listener after client timeout");
        }
        foreach(var bus in new[]{"jtag","swd","sdi"}){
            var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            int port=((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            using var stop=new CancellationTokenSource(12000);
            var states=new List<byte>();
            var commands=new List<string>();
            Task<byte[]> Fake(byte[] data){
                commands.Add(BitConverter.ToString(data));
                byte cmd=data[0];
                byte[] result=cmd switch{
                    0=>data[1] switch{
                        0xf0=>new byte[]{0,1,3},0xfe=>new byte[]{0,1,1},0xff=>new byte[]{0,2,64,0},
                        4=>new byte[]{0,4,50,46,49,0},3=>new byte[]{0,4,65,66,67,0},_=>new byte[]{0,0}},
                    2=>new byte[]{cmd,data[1]},16=>new byte[]{cmd,255},_=>new byte[]{cmd,0}};
                var t=frames.Begin();
                foreach(var chunk in frames.Split(result))frames.Receive(chunk);
                return t;
            }
            var server=DapServer.Run(port,Fake,x=>{states.Add(x);return Task.CompletedTask;},()=>true,stop.Token,Console.WriteLine);
            var cfg=bus=="swd"?"swd.cfg":"linke.cfg";
            string vendor=bus=="sdi"?"cmsis-dap cmd 0x81 4; ":"";
            var start=new ProcessStartInfo(path,$"-c \"set LINKW_PORT {port}\" -f {cfg} -c \"gdb port disabled; tcl port disabled; telnet port disabled; proc jtag_init {{}} {{}}; proc swd_init {{}} {{}}; init; {vendor}shutdown\""){
                WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            using var p=Process.Start(start);
            var errors=p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(10000)){p.Kill();throw new TimeoutException();}
            var log=await errors;
            await Task.Delay(250);
            stop.Cancel();
            try{await server;}catch(OperationCanceledException){}
            Expect(p.ExitCode==0&&!log.Contains("10035")&&!log.Contains("Error:"),log);
            Expect(commands.Contains(bus=="swd"?"02-01":"02-02"),"DAP_Connect");
            Expect(commands.Contains("81-04")==(bus=="sdi"),"SDI vendor command");
            Expect(states.Distinct().Count()==3 && states[0]==1 && states.Last()==0 && states[states.Count-2]==1,"LED");
            Console.WriteLine("PASS "+bus+" · "+string.Join(",",states));
        }
    }
}
