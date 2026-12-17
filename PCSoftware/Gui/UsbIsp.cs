#nullable enable
using LinkE.Wireless;
namespace LinkEGui;

public sealed partial class MainWindow
{
    LinkWGuide? guide;
    void ShowIspGuide(object sender,RoutedEventArgs e)
        =>OpenGuide();
    void OpenGuide(string? uid=null,bool reinsert=false)
    {
        if(guide==null){
            guide=new LinkWGuide{Owner=this};
            guide.Closed+=(_,_)=>guide=null;
            guide.Show();
        }else{
            if(guide.WindowState==WindowState.Minimized)guide.WindowState=WindowState.Normal;
            guide.Activate();
        }
        if(uid!=null)guide.ShowRecovery(uid,reinsert);
    }

    void SetIspReady()
    {
        bool ready=!working&&!closed;
        IspReadButton.IsEnabled=IspWriteButton.IsEnabled=ready;
        IspLaunch.IsEnabled=ready&&File.Exists(IspPackage.Studio);
        IspTab.IsEnabled=ManageTab.IsEnabled=BleTab.IsEnabled=!flashing;
    }
    void LaunchIsp(object sender,RoutedEventArgs args)
    {
        if(working)return;
        try{
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(IspPackage.Studio){
                UseShellExecute=false,WorkingDirectory=IspPackage.Tools
            });
        }catch(Exception ex){Write(ex.Message,Level.Error);}
    }
    async void IspAction(object sender,RoutedEventArgs args)=>await InspectIsp(sender==IspWriteButton);

    async Task InspectIsp(bool write)
    {
        await Run(async ()=>{
            IspChip.Text="正在识别…";IspUid.Text="—";IspFile.Text="—";
            IspTip.Text="正在读取芯片和保护状态，请保持 USB 连接。";
            void Log(string line)=>Dispatcher.InvokeAsync(()=>{if(!closed)Write(line);});
            string? linkWUid=null;
            try{
                var device=await Task.Run(LinkWIsp.Single);
                if(closed)return;
                if(device.IsW)linkWUid=device.Uid;
                IspChip.Text=device.Board+" · "+device.Name+" · "+device.Protection;
                IspUid.Text=device.Uid;
                Write("USB ISP · "+device.Identity);
                var package=await Task.Run(()=>new IspPackage(device));
                if(closed)return;
                IspFile.Text=package.Version+"  ·  完整 HEX";
                IspFile.ToolTip=package.Filename+"\nSHA256  "+package.Checksum;
                if(!write||!device.Unlocked||device.WriteProtected){
                    if(!device.Unlocked||device.WriteProtected){
                        IspTip.Text=device.WriteProtected?"存在写保护，已停止。请先核对芯片的保护设置。":
                            device.IsW?"保留读保护请用 IAP。要写完整 HEX，请按「LinkW 烧录指引」解除保护后重插。":"已阻止 ISP 写入，保留读保护请用 IAP。";
                        Write(IspTip.Text,Level.Warning);
                        if(write&&device.IsW&&!device.WriteProtected)OpenGuide(device.Uid);
                        return;
                    }
                    await Task.Run(()=>package.CheckUid(Log));
                    IspTip.Text=device.IsW?"未开启读保护。点「一键烧录」，成功后请保持连接，等待首次解压。":"请确认这是下载器本身，写入将覆盖引导与应用。";
                    Write("只读核对通过 · "+package.Filename,Level.Success);
                    return;
                }
                IspPackage.Guard(device,device);
                if(!Confirm("写入完整 HEX",
                    $"仅适用于 {device.Board} 下载器。请确认不是同型号的目标板。\n{device.Identity}\n{package.Filename}\n{package.Version}\n\n将覆盖引导和应用。原厂工具会执行解除保护流程。请只连接这一只 BOOT 设备，勿拔线或断电。",
                    "写入并校验")){
                    IspTip.Text="已取消，未调用下载命令。";return;
                }
                flashing=true;SetIspReady();
                IspTip.Text="正在写入并校验，请勿拔线或断电。";
                await Task.Run(()=>package.Program(Log));
                IspTip.Text=device.IsW?"校验成功，无需拔插。首次启动正在解压固件，请等待探针 ID 和 COM 口出现。":
                    "校验成功。松开 BOOT，等待下载器连接。";
                if(device.IsW)Write(IspTip.Text);
                Write("USB ISP 完整 HEX 已写入并校验 · "+device.Uid,Level.Success);
            }catch(Exception ex){
                if(IspChip.Text=="正在识别…")IspChip.Text="未识别";
                IspTip.Text=ex.Message;
                if(write&&linkWUid!=null&&ex is IspRecovery recovery)OpenGuide(linkWUid,recovery.Reinsert);
                throw;
            }finally{flashing=false;}
        });
    }
}
