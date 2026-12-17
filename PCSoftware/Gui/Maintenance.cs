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
                await Task.Run(target.EnterIap);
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

    static void CheckTarget(Probe? target)
    {
        if(target==null){
            if(IapCount()!=1)throw new IOException("没有唯一的 IAP 下载器，请刷新设备列表。");
        }else{
            if(IapCount()!=0)throw new IOException("另有 IAP 设备。请先断开，或在列表中明确选择 IAP 设备。");
            if(Probe.Find().Count(p=>p.Serial==target.Serial)!=1)throw new IOException("待升级的序列号不唯一或已离线，请刷新。");
        }
    }

    async void ConfirmWrite(int kind)
    {
        if(working||(!InControl&&!iapSelected))return;
        var target=probe;
        string key=Keys[kind];
        await Run(async ()=>{
            CheckTarget(target);
            if(!File.Exists(Firmware.Image(key)))
                throw new FileNotFoundException(kind==0?"缺少 LinkE-HS.bin，请完整解压发布包。":"未安装原厂固件。请按 README 运行 package-wch.ps1 导入。");
            var image=Firmware.ReadApp(key);
            var sha=Firmware.Hash(image);
            string next=kind==0?Firmware.VersionLabel(Firmware.ImageVersion()):"未知（原厂）";
            // Check the x86 transport before interrupting power to a running board.
            var native=LoadLibrary("CH375DLL.dll");
            if(native==IntPtr.Zero)
                throw new IOException("未检测到 32 位 CH375DLL.dll，请安装 WCH CH375 驱动。");
            FreeLibrary(native);
            var identity=target==null?"当前唯一 IAP 设备（无法读取序列号）":target.ToString();
            if(!Confirm(kind==0?"更新探针固件":"恢复原厂固件",
                $"目标　{identity}\n固件　{Images[kind]}\n当前版本　{VersionNow.Text}\n待写版本　{next}\n\n"+
                (target==null?"请确认该 IAP 设备就是待升级的探针。":"确认后将自动进入 IAP。")+
                "升级可能导致目标板掉电，期间请勿拔插设备。","写入并校验"))return;
            flashing=true;
            StopLocator();
            var queue=Dispatcher;
            try{
                Write("准备更新 "+identity+" · "+Images[kind],Level.Warning);
                await Task.Run(()=>{
                    CheckTarget(target);
                    if(target!=null)target.EnterIap();
                    if(IapCount()!=1)throw new IOException("未检测到唯一 IAP 设备，已停止。");
                    LinkIap.Update(key,line=>queue.InvokeAsync(()=>Write(line)),sha);
                });
                Write("写入及校验完成，探针已退出 IAP。",Level.Success);
                await Task.Delay(1700);
            }finally{
                flashing=false;
                if(!closed)await Scan(target?.Serial??lastIapSerial);
            }
        });
    }
}
