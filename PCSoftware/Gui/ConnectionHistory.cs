#nullable enable
using LinkE.Wireless;
namespace LinkEGui;

public sealed partial class MainWindow
{
    ConnectionLog connectionLog=new();
    readonly List<RecentProbe> offline=new();
    RecentProbe? past;
    int OfflineStart=>WirelessStart+wirelessOnly.Count;
    bool historyLoaded;
    void RememberUsb(Probe[] current)
    {
        if(!historyLoaded){
            historyLoaded=true;
            try{connectionLog.Load();}
            catch(Exception ex){Write("读取连接历史失败 · "+ex.Message,Level.Warning);}
        }
        foreach(var p in current){
            if(devices.Any(old=>old.Serial==p.Serial&&old.Port==p.Port&&old.VersionLabel==p.VersionLabel))continue;
            Remember(p.Serial,p.LinkWAddress!=0,string.IsNullOrEmpty(p.Port)?"USB":"USB · "+p.Port,p.VersionLabel);
        }
    }
    void Remember(string id,bool isW,string transport,string? version)
    {
        int port=!isW?0:sessions.TryGetValue(id,out var s)?s.Port:PortFor(id);
        connectionLog.Add(id,isW,transport,version,port);
        SaveConnections();
    }
    void SaveConnections()
    {
        try{connectionLog.Save();}
        catch(Exception ex){Write("保存连接历史失败 · "+ex.Message,Level.Warning);}
    }

    void ShowOffline(RecentProbe item)
    {
        Disconnect();
        past=item;
        ShowFirmware();
        DeviceState.Text="●  离线";DeviceState.Foreground=Ink(0xc3cedb);
        HeaderVersion.Text=item.Version.Length==0?"固件 —":"上次 "+item.Version;
        string date=item.Seen==DateTime.MinValue?"":"     |     "+item.Seen.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        Meta.Text=(item.IsW?"LinkW":"LinkE-HS")+"     |     上次 "+item.Transport+date;
        Actual.Text="历史设备离线";
        UpgradeTip.Text="请连接这只下载器后再操作。";
        Write("已选择历史下载器 "+item.Id+" · 离线");
    }

    void OpenRecent(object sender,RoutedEventArgs e)
    {
        string? id=probe?.Serial??selectedWireless??past?.Id;
        var menu=new ContextMenu{PlacementTarget=RecentButton,Placement=PlacementMode.Bottom};
        var one=new MenuItem{Header="删除所选历史"+(id!=null?" · "+id:""),IsEnabled=id!=null&&connectionLog.Contains(id)};
        var all=new MenuItem{Header=$"清空全部历史（{connectionLog.All.Count()}）",IsEnabled=connectionLog.All.Any()};
        one.Click+=(_,_)=>{if(id!=null)RemoveHistory(id);};
        all.Click+=(_,_)=>{
            if(Confirm("清空连接历史","将删除本机保存的全部下载器历史。在线设备和 Windows 已配对设备仍可选择。","清空历史"))RemoveHistory(null);
        };
        menu.Items.Add(one);menu.Items.Add(all);
        menu.IsOpen=true;
    }

    void RemoveHistory(string? id)
    {
        if(working||closed)return;
        string? selection=selectedWireless??past?.Id;
        int index=Device.SelectedIndex;
        var before=connectionLog.All.ToArray();
        connectionLog.Forget(id);
        try{connectionLog.Save();}
        catch(Exception ex){
            connectionLog.Restore(before);
            Write("删除历史未能保存 · "+ex.Message,Level.Error);
            return;
        }
        if(past!=null&&(id==null||id==past.Id))Disconnect();
        RebuildNames();
        busy=true;
        Device.SelectedIndex=index<WirelessStart?index:IndexFor(selection);
        busy=false;
        LockUi(false);
        Write((id==null?"已清空连接历史":"已删除历史 · "+id)+"。在线设备和 Windows 配对不受影响。");
    }
}
