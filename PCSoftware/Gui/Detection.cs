#nullable enable
namespace LinkEGui;

public sealed partial class MainWindow
{

    int BleReadPort
    {
        get{
            var s=SelectedSession;
            if(s?.Online!=true||s.Blocked||s.NeedsPair||!s.Target.Verified||probe!=null&&state[0].DebugZ)return 0;
            if(s.External!=null)return s.External.TcpMode==1?s.External.Port:0;
            return s.Server?.IsCancellationRequested==false&&s.TcpMode==1?s.Port:0;
        }
    }
    void Blank()
    {
        IdTitle.Text=Mode=="JTAG"?"JTAG TAP ID":"Chip ID";
        Ids.Text="—";
        Candidate.Text=BleReadPort>0?"可通过蓝牙读取 ID":report==null?"请先选择探针":state[0].DebugZ?"下载口高阻，请先恢复。":"等待读取";
        ToolTipService.SetToolTip(Candidate,null);
        ToolTipService.SetToolTip(Ids,null);
    }
    void BusChanged(object s,SelectionChangedEventArgs e)
    {
        if(!busy&&Bus.SelectedIndex>=0){Blank();DrawPins(view);}
    }
    async void Detect(object s,RoutedEventArgs e)
    {
        bool wireless=s==ReadBle;
        int port=wireless?BleReadPort:0;
        if(wireless?port==0:!InControl||state[0].DebugZ)return;
        var p=probe;var bus=Mode;
        string id=wireless?selectedWireless!:p!.Serial;
        string path=wireless?$"{id} · 蓝牙 127.0.0.1:{port}":$"{p} · USB";
        await Run(async ()=>{
            Blank();
            Write($"{path} · {bus} 读取目标芯片 ID");
            var messages=new List<string>();
            try{
                await Task.Run(()=>{
                    if(wireless)ChipDetector.DetectTcp(id,port,bus,messages.Add);
                    else ChipDetector.Detect(p!,bus,messages.Add);
                });
                if(!closed&&connectionLog.RememberInterface(id,bus))SaveConnections();
            }catch{if(!closed)Candidate.Text="读取失败，请查看日志。";throw;}
            finally{
                if(!closed)foreach(string line in messages){
                    int offset=line.IndexOf(" ID  ",StringComparison.Ordinal);
                    if(offset>=0){
                        Ids.Text=line.Substring(offset+5).Trim();
                        ToolTipService.SetToolTip(Ids,Ids.Text);
                        Write(line,Level.Success);
                    }else if(line.StartsWith("推测型号")||line.StartsWith("未收录")||line.StartsWith("无有效")){
                        Candidate.Text=line;
                        ToolTipService.SetToolTip(Candidate,line);
                        Write(line,line.StartsWith("推测型号")?Level.Success:Level.Warning);
                    }else Write(line,line.Contains("失败")?Level.Warning:Level.Info);
                }
            }
        });
    }
    Window Popup(string title,UIElement content)
    {
        var window=new Window{Owner=this,Title=title,Width=670,Height=590,MinWidth=420,MinHeight=280,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=content,
            FontFamily=FontFamily,FontSize=14,Background=Background,Foreground=Foreground};
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)window.Close();};
        return window;
    }
    TextBox Document()=>new(){IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Background=Brushes.Transparent,
        Foreground=Foreground,BorderThickness=new Thickness(0),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        Padding=new Thickness(4)};
    void Lookup(object s,RoutedEventArgs e)
    {
        try{
            var rows=ChipDetector.Rows().ToArray();
            var search=new TextBox{Padding=new Thickness(8,6,8,6),Margin=new Thickness(0,7,0,12)};
            var result=Document();
            var content=new DockPanel{Margin=new Thickness(20)};
            var hint=new TextBlock();
            DockPanel.SetDock(hint,Dock.Top);DockPanel.SetDock(search,Dock.Top);
            content.Children.Add(hint);content.Children.Add(search);content.Children.Add(result);
            void Filter(){
                var text=search.Text.Trim();
                var found=rows.Where(r=>r.Any(field=>field.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
                hint.Text=$"搜索型号、接口、ID 或寄存器地址　　{found.Count} / {rows.Length}";
                result.Text=string.Join("\n\n",found.Select(row=>$"{row[0]}   {row[1]}   掩码 {row[2]}   {row[5]}\n{row[3]} · {row[4]} · {row[6]}"));
                result.ScrollToHome();
            }
            Filter();search.TextChanged+=(_,_)=>Filter();
            var dialog=Popup("芯片 ID 对照表",content);
            dialog.Loaded+=(_,_)=>search.Focus();
            dialog.ShowDialog();
        }catch(Exception ex){Write(ex.Message,Level.Error);}
    }
    void Dialog(string title,string body)
    {
        var doc=Document();doc.Margin=new Thickness(18);doc.Text=body;
        Popup(title,doc).ShowDialog();
    }
    const string Wiring="点击针脚或信号名立即切换当前输出，并回到当前视图。8、10 脚分别切换供电。1 和 3 脚共用串口高阻，2、4、5、7 脚共用下载口高阻。9 脚切换拉低，跟随高阻时不能单独操作。6 脚只读。\n\n正对针尖，USB 在远端，Mode 键朝上。左上 1 脚 RX，右上 2 脚 SWCLK/TCK。连接前请核对实物丝印。所有接口共用 6 脚 GND。\n\nJTAG　2 TCK、4 TMS、5 TDO、7 TDI，同名相接。\nARM-SWD　2 SWCLK、4 SWDIO。\nWCH-SDI　4 SWIO，CH32H417 接 PB9，2 脚留空。\nRV-SWD　2 CLK、4 IO，实验性接口。\n串口　1 RX 接目标 TX，3 TX 接目标 RX。\n9 脚按实际接线选择 RST 路由。\n\n方向以探针为准。未用表示协议不使用该脚。信号定义随接口变化，不表示总线正在工作。目标板自供电时，8 脚 3.3 V 和 10 脚 5 V 留空。";
    void WireHelp(object s,RoutedEventArgs e)=>Dialog("JP1 · WCH-LinkE 接线",Wiring);
    void Help(object s,RoutedEventArgs e)=>Dialog("LinkE-GUI 使用说明","探针 ID、RST 路由、驱动方式、定位次数和调试接口可悬停滚轮切换。当前行立即生效。\n\n选择探针　顶部下拉框上方为在线下载器，虚线下灰色为离线记录。点“管理历史”可单删或清空，不影响 Windows 蓝牙配对。USB 和蓝牙断开时各自变灰，蓝牙连上后为绿色。新选中的在线探针默认双闪。可选择单闪、双闪或三闪。切换探针时原探针恢复调试指示。\n\n当前状态　点击直接生效。开关向右即开启该列功能，包括高阻。\n设置状态　先预览，再点立即应用。\n上电状态　保存后下次上电生效。\n\nRST　手动路由独立控制。MCU 和 JTAG 路由随下载口高阻，关闭驱动和内置上拉，禁止复位。PC8 采样独立显示。\n\n先停止调试和串口传输，按需开启高阻并确认，再断开目标板电源。恢复供电后再退出高阻。\n\n点 JP1 下方链接查看接线。读取 ID 可能短暂停核，型号仅供参考。\n\n设备监视　点击右上角“设备监视”打开 LinkE-Monitor，批量查看 USB、蓝牙、TCP 和供电状态。\n\n下载器日志　选中有线探针，点击右上角的“下载器日志”。日志通过独立 HID 接收，不占用串口。窗口固定到打开时的探针 ID，支持暂停滚动、复制和清空。\n\n探针维护 → 下载器管理　核对板型和版本后写入，程序会自动进入 IAP。仅 LinkE 提供原厂恢复。\n探针维护 → USB ISP　点“LinkW 烧录指引”查看完整步骤。保留读保护请用原厂 IAP。两个版本都先点“一键烧录”。仅在提示读保护时按指引处理。解除保护会整片擦除，解除成功后按住 BOOT 重插，核对同一 UID 再试。下载校验成功后无需拔插，保持供电，等待 LinkW 首次解压完成并显示 ID 和 COM 口。\n探针维护 → 蓝牙　配对状态以 Windows 为准。首次配对和重新配对需要 USB。选中 LinkW，核对 ID 和地址后确认配对。自动配对默认关闭，打开后选择未配对的 USB 设备会提示确认。已配对的设备离线也可选。GUI 启动后逐只连接，掉线自动重连。点“断开”可暂停该设备的自动重连，点“连接”恢复。点“遗忘”可取消 Windows 配对并移除本机绑定，保留历史和端口。\n\nUSB 和蓝牙 TCP 同时在线。端口按 ID 保留，蓝牙连上后默认自动监听。调试方式由 OpenOCD 的连接参数选择。同一只下载器一次只允许一个调试会话使用引脚。拔 USB 时需保持独立供电。\n\nLinkE-Monitor 可同时查看所有设备。信号强度单位 dBm，横线表示没有近期读数。\n\n点击 INFO、SUCCESS、WARNING、ERROR 标签筛选。彩色显示，灰色隐藏，数字保留。复制只包含可见日志。");
}
