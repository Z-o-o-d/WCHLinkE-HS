#nullable enable
using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace LinkE.Wireless;

// Management stays on the current user's Windows session. No firmware, shell or
// filesystem operations are dispatched through this channel.
internal static class GuiChannel
{
    static readonly SecurityIdentifier User=WindowsIdentity.GetCurrent().User!;
    static readonly string Name="LinkE-HS-"+User+"-"+System.Diagnostics.Process.GetCurrentProcess().SessionId;
    static readonly Encoding Utf8=new UTF8Encoding(false);
    public static string Json(object value)=>new JavaScriptSerializer().Serialize(value);

    public static async Task Listen(Func<string[],Task<string>> handler,CancellationToken token,string suffix="")
    {
        using var owner=new Mutex(false,@"Local\"+Name+suffix,out bool created);
        if(!created)throw new IOException("同一用户会话已有控制窗口。");
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new PipeAccessRule(User,PipeAccessRights.FullControl,AccessControlType.Allow));
        while(!token.IsCancellationRequested){
            // EOF marks a .NET Framework pipe as broken. A new instance also
            // isolates any pending read left behind by a client timeout.
            using var server=new NamedPipeServerStream(Name+suffix,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,512,8192,acl);
            using var shutdown=token.Register(()=>server.Dispose());
            try{
                await server.WaitForConnectionAsync(token);
                using var input=new StreamReader(server,Utf8,false,512,true);
                using var output=new StreamWriter(server,Utf8,1024,true){AutoFlush=true};
                var line=input.ReadLineAsync();
                if(await Task.WhenAny(line,Task.Delay(2000,token))!=line)continue;
                string? request=await line;
                if(string.IsNullOrEmpty(request)||request!.Length>160)continue;
                string response;
                try{response="OK "+await handler(request.Split(' '));}
                catch(Exception ex){response="ERR "+ex.Message.Replace('\r',' ').Replace('\n',' ');}
                await output.WriteLineAsync(response);
                // Disconnect discards unread bytes. Let the client consume the
                // reply and close its end first. Bound the wait for dead peers.
                var close=input.ReadLineAsync();
                if(await Task.WhenAny(close,Task.Delay(1000,token))==close)await close;
            }catch(Exception) when(token.IsCancellationRequested){return;}
            catch(IOException){/* Client exited. */}
        }
    }

    public static RadioState? Radio(string id)
    {
        var value=Request("-"+id,"runtime");
        return value==null?null:new JavaScriptSerializer().Deserialize<RadioState>(value);
    }

    public static string? Ask(params string[] command)=>Request("",command);
    public static string? Request(string suffix,params string[] command)
    {
        if(!Mutex.TryOpenExisting(@"Local\"+Name+suffix,out var owner))return null;
        owner.Dispose();
        using var client=new NamedPipeClientStream(".",Name+suffix,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
        client.Connect(3500);
        string line=string.Join(" ",command);
        if(line.Length>160||command.Any(x=>x.Length==0||x.Any(char.IsWhiteSpace)))throw new ArgumentException("命令参数无效。");
        using var input=new StreamReader(client,Utf8,false,1024,true);
        using var output=new StreamWriter(client,Utf8,512,true){AutoFlush=true};
        output.WriteLine(line);
        var read=input.ReadLineAsync();
        if(!read.Wait(35000))throw new IOException("等待 GUI 超时，请检查当前状态。");
        var response=read.Result??throw new IOException("GUI 已退出。");
        if(!response.StartsWith("OK ",StringComparison.Ordinal))throw new IOException(response);
        return response.Substring(3);
    }
}

internal sealed class RuntimeState
{
    public string? Selected=null,Interface=null;
    public int Locator=0;
    public RadioState[] Radios=Array.Empty<RadioState>();
}
internal sealed class RadioState
{
    public string Id="",State="",TcpStatus="";
    public bool Online,Serving,Paused=false;
    public int? Rssi;
    public int Retries;
    public int Port,TcpMode;
}
