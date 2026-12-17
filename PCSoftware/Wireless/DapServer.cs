using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace LinkE.Wireless;

internal static class DapServer
{
    static async Task<bool> Fill(Stream stream,byte[] data)
    {
        int done=0;
        while(done<data.Length){
            int n=await stream.ReadAsync(data,done,data.Length-done);
            if(n==0){
                if(done==0)return false;
                throw new EndOfStreamException();
            }
            done+=n;
        }
        return true;
    }

    // OpenOCD cmsis_dap_tcp.c: DAP\0, little-endian length, request/response, reserved.
    public static async Task Session(Stream stream,Func<byte[],Task<byte[]>> exchange)
    {
        var header=new byte[8];
        while(await Fill(stream,header)){
            int length=header[4]|(header[5]<<8);
            if(header[0]!=68||header[1]!=65||header[2]!=80||header[3]!=0||header[6]!=1||
                header[7]!=0||length<1||length>64)throw new InvalidDataException("CMSIS-DAP TCP 帧错误。");
            var request=new byte[length];
            if(!await Fill(stream,request))throw new EndOfStreamException();
            var reply=await exchange(request);
            if(reply.Length<1||reply.Length>64||(reply[0]!=request[0]&&reply[0]!=0xff))
                throw new InvalidDataException("CMSIS-DAP 响应错误。");
            header[4]=(byte)reply.Length;
            header[6]=2;
            var frame=new byte[8+reply.Length];
            header.CopyTo(frame,0);
            reply.CopyTo(frame,8);
            await stream.WriteAsync(frame,0,frame.Length);
        }
    }

    // A single BLE transaction owner. Drop other local connections while in use.
    public static async Task Run(int port,Func<byte[],Task<byte[]>> exchange,Func<byte,Task> signal,
        Func<bool> online,CancellationToken stop,Action<string> log,Action<int> mode=null)
    {
        var server=new TcpListener(IPAddress.Loopback,port){ExclusiveAddressUse=true};
        TcpClient client=null;
        Task active=null;
        byte state=port==0 ? (byte)0 : (byte)1;
        if(port!=0)server.Start(1);
        try{
            await signal(state);
            mode?.Invoke(port==0?4:1);
            log(port==0?"BLE 已连接 · 绿灯单闪":$"TCP 127.0.0.1:{port} 监听 · 绿灯双闪");
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(!stop.IsCancellationRequested && online()){
                if(active!=null&&active.IsCompleted){
                    try{await active;}
                    catch(Exception ex) when(ex is IOException or TimeoutException or OperationCanceledException or System.Runtime.InteropServices.COMException){
                        log("调试请求中断 · "+ex.Message);
                    }
                    client.Dispose();client=null;active=null;
                    if(!online())break;
                    await signal(state=1);
                    mode?.Invoke(1);
                    log($"客户端已退出，TCP {port} 继续监听 · 绿灯双闪");
                }
                if(port!=0 && server.Pending()){
                    var next=await server.AcceptTcpClientAsync();
                    if(client!=null){next.Dispose();continue;}
                    client=next;client.NoDelay=true;
                    await signal(state=2);
                    mode?.Invoke(2);
                    log("TCP 已连接 · 绿灯常亮");
                    active=Session(client.GetStream(),exchange);
                }
                if(clock.ElapsedMilliseconds>=900){
                    await signal(state);
                    clock.Restart();
                }
                await Task.Delay(50,stop);
            }
        }finally{
            client?.Dispose();
            server.Stop();
            mode?.Invoke(0);
            if(active!=null){try{await active;}catch(Exception ex){log(ex.Message);}}
            if(online())await signal(0);
        }
    }
}
