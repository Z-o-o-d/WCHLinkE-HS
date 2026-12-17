#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml.Linq;
using Microsoft.Win32;
namespace LinkE.Wireless;

sealed class RecentProbe
{
    public string Id {get;}
    public bool IsW {get;}
    public string Transport {get;}
    public string Version {get;}
    public DateTime Seen {get;}
    public int Port {get;set;}
    public string? LastInterface {get;set;}
    public RecentProbe(string id,bool isW,string transport,string version,DateTime seen,int port=0)
    {
        Id=id;IsW=isW;Transport=transport;Version=version;Seen=seen;Port=port;
    }
}

// Store preferences and port assignments separately from Windows pairing credentials. A history entry never grants BLE or USB access.
sealed class ConnectionLog
{
    readonly string file;
    readonly Dictionary<string,RecentProbe> rows=new(StringComparer.OrdinalIgnoreCase);
    public IEnumerable<RecentProbe> All=>rows.Values.OrderByDescending(r=>r.Seen).ThenBy(r=>r.Id);
    public ConnectionLog(string? path=null)=>file=path??Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LinkE-HS","connections.xml");

    // The CLI only holds this lock for a synchronous load / update / save.
    sealed class Gate:IDisposable
    {
        readonly Mutex mutex=new(false,@"Local\LinkE-HS-Profiles-"+System.Security.Principal.WindowsIdentity.GetCurrent().User);
        public Gate(){
            try{if(!mutex.WaitOne(4000))throw new IOException("连接历史正在更新。");}
            catch(AbandonedMutexException){}
        }
        public void Dispose(){mutex.ReleaseMutex();mutex.Dispose();}
    }
    public static ConnectionLog Read(Action<ConnectionLog>? update=null)
    {
        using var gate=new Gate();
        var result=new ConnectionLog();
        result.Load();
        update?.Invoke(result);
        return result;
    }
    public void Observe(IEnumerable<Probe> usb)
    {
        bool changed=false;
        // Deleting an entry must survive polling. Re-add it on a later physical arrival.
        var written=File.GetLastWriteTimeUtc(file);
        var arrivals=WindowsUsbHistory().ToDictionary(r=>r.Id,StringComparer.OrdinalIgnoreCase);
        foreach(var p in usb){
            if(!rows.TryGetValue(p.Serial,out var prev)&&
               arrivals.TryGetValue(p.Serial,out var r)&&r.Seen<=written)continue;
            if(prev!=null&&prev.Version==p.VersionLabel&&prev.Transport.Contains(p.Port)&&
                (!arrivals.TryGetValue(p.Serial,out var now)||now.Seen<=prev.Seen))continue;
            bool isW=p.LinkWAddress!=0;
            Add(p.Serial,isW,"USB · "+p.Port,p.VersionLabel,isW?Allocate(p.Serial,Array.Empty<int>()):0);
            changed=true;
        }
        if(changed)Save();
    }
    public bool AutoPair { get; set; }
    public bool AutoServe { get; set; }=true;
    public bool Contains(string id)=>rows.ContainsKey(id);
    public void Forget(string? id){if(id==null)rows.Clear();else rows.Remove(id);}
    public void Restore(IEnumerable<RecentProbe> items){foreach(var item in items)rows[item.Id]=item;}
    public int SavedPort(string? id)=>id!=null&&rows.TryGetValue(id,out var item)?item.Port:0;
    public bool Reserved(string id,int port)=>rows.Values.Any(r=>r.Id!=id&&r.Port==port);
    public int Allocate(string id,IEnumerable<int> sessionPorts)
    {
        int saved=SavedPort(id);
        if(saved!=0)return saved;
        // An offline probe keeps its port. A running process cannot claim a new probe's first port.
        var used=new HashSet<int>(rows.Values.Select(r=>r.Port));
        used.UnionWith(sessionPorts);
        try{
            var tcp=System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties();
            used.UnionWith(tcp.GetActiveTcpListeners().Select(l=>l.Port));
        }catch(System.Net.NetworkInformation.NetworkInformationException){}
        for(int port=4441;port<=65535;port++)if(!used.Contains(port))return port;
        throw new IOException("没有可用的本机 TCP 端口。");
    }
    public void SetOption(string name,string value)
    {
        if(value!="on"&&value!="off")throw new ArgumentException("选项值只能为 on 或 off。");
        switch(name){
            case "auto-pair":AutoPair=value=="on";break;
            case "auto-serve":AutoServe=value=="on";break;
            default:throw new ArgumentException("options auto-pair|auto-serve on|off");
        }
        Save();
    }
    public void ChoosePort(string id,int port)
    {
        if(port<1||port>65535)throw new ArgumentException("端口范围 1-65535。");
        if(!rows.TryGetValue(id,out var row)||!row.IsW)throw new IOException("未找到该 LinkW 历史，请先用 USB 连接。");
        if(Reserved(id,port))throw new IOException("端口由另一只下载器保留。");
        row.Port=port;Save();
    }
    public string? InterfaceFor(string id)=>rows.TryGetValue(id,out var r)?r.LastInterface:null;
    public bool RememberInterface(string id,string bus)
    {
        if(!rows.TryGetValue(id,out var r)||r.LastInterface==bus)return false;
        r.LastInterface=bus;return true;
    }
    public void ChangePort(string id,int port)
    {
        if(rows.TryGetValue(id,out var r))r.Port=port;
    }
    public void Add(string id,bool isW,string transport,string? version,int port)
    {
        rows.TryGetValue(id,out var prev);
        rows[id]=new RecentProbe(id,isW,transport,version??prev?.Version??"",DateTime.UtcNow,port){LastInterface=prev?.LastInterface};
    }

    public void Load()
    {
        rows.Clear();
        if(!File.Exists(file)){
            foreach(var item in WindowsUsbHistory().OrderBy(r=>r.Seen).ThenBy(r=>r.Id)){
                if(item.IsW)item.Port=Allocate(item.Id,Array.Empty<int>());
                rows[item.Id]=item;
            }
            Save(); // Even an empty file marks the one-time import as complete.
            return;
        }
        var root=XElement.Load(file);
        AutoPair=(bool?)root.Attribute("autoPair")??false;
        AutoServe=(bool?)root.Attribute("autoServe")??true;
        foreach(var e in root.Elements("probe")){
            var id=(string?)e.Attribute("id");
            if(string.IsNullOrWhiteSpace(id))continue;
            bool isW=(bool?)e.Attribute("linkW")??false;
            int port=(int?)e.Attribute("port")??0;
            if(!isW||port<1||port>65535||Reserved(id!,port))port=0;
            rows[id!]=new RecentProbe(id!,isW,
                (string?)e.Attribute("via")??"USB",(string?)e.Attribute("version")??"",
                (DateTime?)e.Attribute("seen")??DateTime.MinValue,port){LastInterface=(string?)e.Attribute("interface")};
        }
        foreach(var r in All.Where(r=>r.IsW&&r.Port==0).Reverse().ToArray())
            ChangePort(r.Id,Allocate(r.Id,Array.Empty<int>()));
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var doc=new XElement("connections",new XAttribute("autoPair",AutoPair),
            new XAttribute("autoServe",AutoServe),All.Select(r=>new XElement("probe",
            new XAttribute("id",r.Id),new XAttribute("linkW",r.IsW),new XAttribute("via",r.Transport),
            r.LastInterface!=null?new XAttribute("interface",r.LastInterface):null,
            new XAttribute("version",r.Version),new XAttribute("seen",r.Seen),
            r.Port>0?new XAttribute("port",r.Port):null)));
        var tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            doc.Save(tmp);
            if(File.Exists(file))File.Replace(tmp,file,null);
            else File.Move(tmp,file);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { public Guid Format; public uint Id; }
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int CM_Locate_DevNodeW(out uint node,string instance,uint flags);
    [DllImport("cfgmgr32.dll",ExactSpelling=true)]
    static extern int CM_Get_DevNode_PropertyW(uint node,ref PropertyKey key,out uint type,[Out] byte[] data,ref uint size,uint flags);

    // CM_LOCATE_DEVNODE_PHANTOM also covers previously attached USB probes.
    static IEnumerable<RecentProbe> WindowsUsbHistory()
    {
        const string prefix=@"USB\VID_1209&PID_0001";
        using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+prefix);
        foreach(var id in key?.GetSubKeyNames()??Array.Empty<string>()){
            if(id.Length is not (8 or 10)||!id.All(Uri.IsHexDigit))continue;
            if(CM_Locate_DevNodeW(out var node,prefix+@"\"+id,1)!=0)continue;
            var desc=new PropertyKey{Format=new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"),Id=4};
            var arrival=new PropertyKey{Format=new Guid("83da6326-97a6-4088-9453-a1923f573b29"),Id=102};
            var buffer=new byte[512];
            uint len=(uint)buffer.Length;
            if(CM_Get_DevNode_PropertyW(node,ref desc,out _,buffer,ref len,0)!=0)continue;
            string name=Encoding.Unicode.GetString(buffer,0,(int)len).TrimEnd('\0');
            bool linkW=name.StartsWith("LinkW-BLE ",StringComparison.Ordinal);
            if(!linkW&&!name.StartsWith("LinkE-HS ",StringComparison.Ordinal))continue;
            len=(uint)buffer.Length;
            var seen=DateTime.MinValue;
            if(CM_Get_DevNode_PropertyW(node,ref arrival,out _,buffer,ref len,0)==0&&len==8)
                seen=DateTime.FromFileTimeUtc(BitConverter.ToInt64(buffer,0));
            yield return new RecentProbe(id,linkW,"USB","",seen);
        }
    }
}
