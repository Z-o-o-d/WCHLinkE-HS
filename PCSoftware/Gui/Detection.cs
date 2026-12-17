#nullable enable
namespace LinkEGui;

public sealed partial class MainWindow
{

    void Blank()
    {
        IdTitle.Text=Mode=="JTAG"?"JTAG TAP ID":"Chip ID";
        Ids.Text="—";
        Candidate.Text=report==null?"请先选择探针":state[0].DebugZ?"下载口高阻，请先恢复。":"等待读取";
        ToolTipService.SetToolTip(Candidate,null);
        ToolTipService.SetToolTip(Ids,null);
    }
    void BusChanged(object s,SelectionChangedEventArgs e)
    {
        if(!busy&&Bus.SelectedIndex>=0){Blank();DrawPins(view);}
    }
    async void Detect(object s,RoutedEventArgs e)
    {
        if(!InControl||state[0].DebugZ)return;
        var p=probe!;var bus=Mode;
        await Run(async ()=>{
            Blank();
            Write($"{p} · {bus} 读取目标芯片 ID");
            var messages=new List<string>();
            try{
                await Task.Run(()=>{
                    if(p.Read().Current.DebugHighZ)throw new IOException("请先关闭下载口高阻。");
                    ChipDetector.Detect(p,bus,messages.Add);
                });
            }catch{if(!closed)Candidate.Text="读取失败，请查看日志。";throw;}
            finally{
                if(!closed)foreach(string line in messages){
                    int id=line.IndexOf(" ID  ",StringComparison.Ordinal);
                    if(id>=0){
                        Ids.Text=line.Substring(id+5).Trim();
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
    void Help(object s,RoutedEventArgs e)=>Dialog("LinkE-GUI 使用说明","探针 ID、RST 路由、驱动方式、定位次数和调试接口可悬停滚轮切换。当前行立即生效。\n\n选择探针　默认开启双闪，切换后新探针自动双闪。可选择单闪、双闪或三闪。切换探针时原探针恢复调试指示。\n\n当前状态　点击直接生效。开关向右即开启该列功能，包括高阻。\n设置状态　先预览，再点立即应用。\n上电状态　保存后下次上电生效。\n\nRST　手动路由独立控制。MCU 和 JTAG 路由随下载口高阻，关闭驱动和内置上拉，禁止复位。PC8 采样独立显示。\n\n先停止调试和串口传输，按需开启高阻并确认，再断开目标板电源。恢复供电后再退出高阻。\n\n点 JP1 下方链接查看接线。读取 ID 可能短暂停核，型号仅供参考。确认写入会自动进入 IAP。“恢复原厂”仅提供双模式和高速 JTAG 两种固件。点击 INFO、SUCCESS、WARNING、ERROR 标签筛选。彩色显示，灰色隐藏，数字保留。复制只包含可见日志。");
}
