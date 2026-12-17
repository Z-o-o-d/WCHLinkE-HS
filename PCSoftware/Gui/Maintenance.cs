#nullable enable
namespace LinkEGui;

public sealed partial class MainWindow
{
    static readonly string[] Images=["LinkE-HS","原厂 RV / ARM 双模式固件（SWD）","原厂高速 JTAG 固件"];
    static readonly string[] Keys=["hs","stock","jtag"];

    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32")] static extern bool FreeLibrary(IntPtr module);
    void StockClick(object sender,RoutedEventArgs e)
    {
        StockMenu.ContextMenu.PlacementTarget=StockMenu;
        StockMenu.ContextMenu.Placement=PlacementMode.Bottom;
        StockMenu.ContextMenu.IsOpen=true;
    }
    bool Confirm(string title,string text,string primary)
        =>MessageBox.Show(this,text+"\n\n确认"+primary+"？",title,MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,MessageBoxResult.Cancel)==MessageBoxResult.OK;

    async void Iap(object s,RoutedEventArgs e)
    {
        if(!InControl)return;
        var target=probe!;
        await Run(async ()=>{
            if(!Confirm("进入 IAP",target+" 将断开调试连接，目标板可能短暂掉电。","进入 IAP"))return;
            StopLocator();
            try{
                Write("正在进入 IAP · "+target,Level.Warning);
                await Task.Run(()=>EnterFactory(target));
                linkWIap=target.LinkWAddress!=0;
                lastIapSerial=target.Serial;
                Write("进入 IAP 成功。",Level.Success);
            }finally{if(!closed)await Scan(selectIap:true);}
        });
    }
    void QuickFlash(object sender,RoutedEventArgs e)
    {
        int kind=(string)((MenuItem)sender).Tag=="Dual"?1:2;
        Dispatcher.InvokeAsync(()=>ConfirmWrite(kind));
    }
    void UpdateProbe(object s,RoutedEventArgs e)=>ConfirmWrite(0);

    static void EnterFactory(Probe target)
    {
        if(target.LinkWAddress!=0)target.EnterLinkWIap();
        else target.EnterIap();
    }

    static void CheckTarget(Probe? target)
    {
        if(target==null){
            if(IapCount()!=1)throw new IOException("没有唯一的 IAP 下载器，请刷新设备列表。");
        }else{
            if(IapCount()!=0)throw new IOException("另有 IAP 设备。请先断开，或在列表中明确选择 IAP 设备。");
            var match=Probe.Find().Where(p=>p.Serial==target.Serial).ToArray();
            if(match.Length!=1 || match[0].LinkWAddress!=target.LinkWAddress)throw new IOException("待升级的序列号不唯一或已离线，请刷新。");
        }
    }

    async void ConfirmWrite(int kind)
    {
        if(working||(!InControl&&!iapSelected))return;
        var target=probe;
        bool linkW=ManagingLinkW;
        if(linkW&&(kind!=0||!linkWReady))return;
        string key=Keys[kind];
        await Run(async ()=>{
            CheckTarget(target);
            if(!linkW&&!File.Exists(Firmware.Image(key)))
                throw new FileNotFoundException(kind==0?"缺少 LinkE-HS.bin，请完整解压发布包。":"未安装原厂固件。请按 README 运行 package-wch.ps1 导入。");
            string next="未知（原厂）";
            var image=linkW?Firmware.ReadLinkW(out next):Firmware.ReadApp(key);
            if(!linkW&&kind==0)next=Firmware.VersionLabel(Firmware.ImageVersion());
            var sha=Firmware.Hash(image);
            string name=linkW?"LinkW-BLE · CH32V208":Images[kind];
            // Check the x86 transport before interrupting power to a running board.
            var native=LoadLibrary("CH375DLL.dll");
            if(native==IntPtr.Zero)
                throw new IOException("未检测到 32 位 CH375DLL.dll，请安装 WCH CH375 驱动。");
            FreeLibrary(native);
            var identity=target==null?"当前唯一 IAP 设备（无法读取序列号）":target.ToString();
            if(!Confirm(kind==0?"更新探针固件":"恢复原厂固件",
                $"目标　{identity}\n固件　{name}\n当前版本　{VersionNow.Text}\n待写版本　{next}\n\n"+
                (target==null?"请核对 IAP 设备与上方固件型号一致，LinkW 和 LinkE 不可混刷。":"确认后将自动进入 IAP。")+
                "升级可能导致目标板掉电，期间请勿拔插设备。","写入并校验"))return;
            flashing=true;
            if(target!=null){lastIapSerial=target.Serial;linkWIap=linkW;}
            StopLocator();
            var queue=Dispatcher;
            try{
                Write("准备更新 "+identity+" · "+name,Level.Warning);
                await Task.Run(()=>{
                    CheckTarget(target);
                    if(target!=null)EnterFactory(target);
                    if(IapCount()!=1)throw new IOException("未检测到唯一 IAP 设备，已停止。");
                    void LogProgress(string line)=>queue.InvokeAsync(()=>Write(line));
                    if(linkW)LinkIap.UpdateLinkW(LogProgress,sha);
                    else LinkIap.Update(key,LogProgress,sha);
                });
                Write("写入及校验完成，探针已退出 IAP。",Level.Success);
                if(linkW){
                    Write("LinkW 首次启动正在解压固件，请保持连接，无需拔插。正在等待探针 ID 和 COM 口出现。");
                    string? wanted=target?.Serial??lastIapSerial;
                    bool ready=false;
                    for(int i=0;i<45&&!closed;i++){
                        await Task.Delay(1000);
                        try{
                            ready=await Task.Run(()=>Probe.Find().Any(p=>p.LinkWAddress!=0 &&
                                p.Serial==wanted && p.VersionLabel==next && p.Port!="?"));
                        }catch(IOException){continue;}
                        if(ready)break;
                    }
                    if(!ready)Write("尚未确认新版 LinkW 枚举，请稍后刷新并核对版本。",Level.Warning);
                }else await Task.Delay(1700);
            }finally{
                flashing=false;
                if(!closed)await Scan(target?.Serial??lastIapSerial);
            }
        });
    }
}
