using System;
using System.IO;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace LinkE.Wireless;

// One DAP transaction at a time, also works with the default ATT MTU of 23.
internal sealed class Fragments
{
    ushort token;
    int received;
    byte[] buffer;
    readonly bool[] covered=new bool[64];
    TaskCompletionSource<byte[]> pending;
    readonly object gate=new();
    public Task<byte[]> Begin()
    {
        lock(gate){
            if(++token==0)token=1;
            received=0;
            buffer=null;Array.Clear(covered,0,covered.Length);
            pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
            return pending.Task;
        }
    }
    public void Cancel(){lock(gate)pending?.TrySetCanceled();}
    public IEnumerable<byte[]> Split(byte[] data)
    {
        if(data.Length<1||data.Length>64)throw new InvalidDataException("DAP 长度越界。");
        for(int i=0;i<data.Length;i+=16){
            int n=Math.Min(16,data.Length-i);
            var chunk=new byte[4+n];
            chunk[0]=(byte)token;chunk[1]=(byte)(token>>8);
            chunk[2]=(byte)i;chunk[3]=(byte)data.Length;
            Array.Copy(data,i,chunk,4,n);
            yield return chunk;
        }
    }
    internal static ushort Crc16(byte[] data)
    {
        ushort crc=0xffff;
        foreach(byte b in data){
            crc^=(ushort)(b<<8);
            for(int i=0;i<8;i++)crc=(ushort)((crc<<1)^((crc&0x8000)!=0?0x1021:0));
        }
        return crc;
    }
    public async Task<byte[]> Transfer(byte[] data,Func<byte[],Task> write,bool replay,Action retry,int waitMs=700)
    {
        var reply=Begin();
        foreach(var part in Split(data)){
            for(int attempt=0;;attempt++){
                try{await write(part);break;} // GATT WriteWithResponse
                catch(Exception ex) when(replay&&attempt<2&&
                    ex is IOException or OperationCanceledException or System.Runtime.InteropServices.COMException){
                    if(reply.IsCompleted)return await reply;
                    retry();
                    await Task.Delay(30);
                }
            }
        }
        ushort crc=Crc16(data);
        var requestReply=new byte[]{(byte)token,(byte)(token>>8),(byte)crc,(byte)(crc>>8)};
        for(int attempt=0;attempt<3;attempt++){
            if(await Task.WhenAny(reply,Task.Delay(replay?waitMs:4000))==reply||reply.IsCompleted)
                return await reply;
            if(!replay)throw new TimeoutException("旧固件不支持响应重传，未重复执行 DAP 命令。");
            if(attempt==2)break;
            retry();
            await write(requestReply);
        }
        throw new TimeoutException("BLE 响应重传两次仍不完整，已停止调试。");
    }
    public void Receive(byte[] part)
    {
        lock(gate){
            if(pending==null||pending.Task.IsCompleted)return;
            if(part.Length>=2&&BitConverter.ToUInt16(part,0)!=token)return;
            if(part.Length<5||part.Length>20||part[3]>64||part[2]+part.Length-4>part[3]||
                (buffer!=null&&buffer.Length!=part[3])){
                pending.TrySetException(new InvalidDataException("LinkW 分片长度无效。"));
                return;
            }
            buffer??=new byte[part[3]];
            for(int i=4;i<part.Length;i++){
                int pos=part[2]+i-4;
                if(covered[pos]){
                    if(buffer[pos]!=part[i]){
                        pending.TrySetException(new InvalidDataException("LinkW 重复分片内容冲突。"));
                        return;
                    }
                }else{
                    covered[pos]=true;received++;buffer[pos]=part[i];
                }
            }
            if(received==buffer.Length)pending.TrySetResult(buffer);
        }
    }
}
