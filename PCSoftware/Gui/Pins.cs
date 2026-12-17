#nullable enable
namespace LinkEGui;

public sealed partial class MainWindow
{
    void BuildTable()
    {
        for(int i=-1;i<3;i++)
        {
            int row=i;
            Grid g=new(){Height=i<0?35:48,Margin=new Thickness(8,0,8,0)};
            foreach(double weight in new double[]{1.16,.86,.84,.98,1.06,.92,1.34,1.12,1.39})
                g.ColumnDefinitions.Add(new(){Width=new GridLength(weight,GridUnitType.Star)});
            if(i<1)g.Background=Ink(i<0?0x7c8996u:0x1282e0u,i<0?(byte)18:(byte)15);
            foreach(int c in new[]{1,3,5,8})Cell(g,new Border{Width=1,HorizontalAlignment=H.Left,Background=Ink(0x8092a9,70),Margin=new Thickness(0,8,0,8)},c);
            if(i<0)
            {
                for(int c=0;c<names.Length;c++)Cell(g,Text(names[c],13,true),c);
            }else{
                var title=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=H.Center};
                title.Children.Add(Text(titles[i],14,true));
                if(row==0){var now=Text("即时",12);now.Margin=new Thickness(6,0,0,0);now.Foreground=Ink(0x248BD7);title.Children.Add(now);}
                Cell(g,title,0);
                for(int c=1;c<=5;c++)
                {
                    int col=c;
                    if(i==0){
                        var t=new ToggleSwitch{MinWidth=0,HorizontalAlignment=H.Center,VerticalAlignment=V.Center};
                        t.Toggled+=(_,_)=>{if(!busy)Change(row,col,t.IsOn);};live[c-1]=t;
                        ToolTipService.SetToolTip(t,names[c]+" · 点击即生效");Cell(g,t,c);
                    }else{
                        var cb=new CheckBox{MinWidth=0,Width=24,HorizontalAlignment=H.Center,VerticalAlignment=V.Center,Padding=new Thickness(0)};
                        cb.Click+=(_,_)=>Change(row,col,cb.IsChecked==true); settings[i-1,c-1]=cb;Cell(g,cb,c);
                        ToolTipService.SetToolTip(cb,titles[i]+" · "+names[c]);
                    }
                }
                var z=Text(i==0?"高阻":"跟随高阻",13,true);z.Foreground=Ink(0x7285df);floating[i]=z;Cell(g,z,5);
                routeBoxes[row]=BuildSelector(row,true);
                driveBoxes[row]=BuildSelector(row,false);
                Cell(g,routeBoxes[row],6);
                Cell(g,driveBoxes[row],7);
                var btn=new Button{Content=new[]{"重新读取","立即应用","保存上电状态"}[i],HorizontalAlignment=H.Stretch,Margin=new Thickness(13,0,9,0)};
                if(i==1)btn.Style=StyleOf("AccentButtonStyle");
                actionButtons.Add(btn);btn.Click+=(_,_)=>Commit(row);Cell(g,btn,8);
            }
            Rows.Children.Add(new Border{BorderThickness=new Thickness(0,1,0,0),BorderBrush=Ink(0x899AB2,40),Child=g});
        }
    }
    WheelComboBox BuildSelector(int row,bool route)
    {
        var box=new WheelComboBox {
            HorizontalAlignment=H.Stretch,VerticalAlignment=V.Center,MinWidth=0,
            Margin=new Thickness(3,0,5,0),FontSize=13,Padding=new Thickness(8,4,24,5)
        };
        var field=route?"RST 路由":"驱动方式";
        AutomationProperties.SetName(box,titles[row]+" "+field);
        if(route)box.ItemsSource=routes;
        box.SelectionChanged+=(_,_)=>{
            int choice=box.SelectedIndex;
            if(busy||!InControl||choice<0||!box.IsEnabled)return;
            if(route){
                if(choice!=state[row].Route)Change(row,c=>c.Route=choice,"RST 路由 · "+routes[choice]);
            }else if(!state[row].Floating && choice!=state[row].Drive){
                Change(row,c=>c.Drive=choice,"RST 驱动 · "+drivers[choice]);
            }
        };
        return box;
    }

    void EnableResetSelectors(bool attached)
    {
        for(int row=0;row<state.Length;row++){
            routeBoxes[row].IsEnabled=attached;
            driveBoxes[row].IsEnabled=attached && !state[row].Floating && report?.SupportsResetDrive==true;
        }
    }

    void RenderResetSelectors(int row)
    {
        var a=state[row];
        var route=routeBoxes[row];var drive=driveBoxes[row];
        int options=report?.SupportsResetPullUp==true?3:report?.SupportsResetDrive==true?2:1;
        if(drive.Items.Count!=options)drive.ItemsSource=drivers.Take(options).ToArray();
        route.SelectedIndex=a.Route;
        drive.SelectedIndex=a.Drive;
        var hint=new[]{"滚轮切换，立即生效","滚轮切换，点立即应用生效","滚轮切换，保存后下次上电生效"}[row];
        ToolTipService.SetToolTip(route,routes[a.Route]+" · "+hint);
        ToolTipService.SetToolTip(drive,a.Floating?"RST 跟随下载口高阻，驱动和内部上拉已关闭。":
            options==1?"该固件仅支持开漏，升级后可选择其他驱动。":drivers[a.Drive]+" · "+hint);
    }

    void Change(int row,int col,bool value)=>Change(row,c=>c.Set(col,value),names[col]+(value?" 开启":" 关闭"));
    async void Change(int row,Action<Config> change,string text)
    {
        if(!InControl){Render(view);return;}
        if(row>0){
            change(state[row]);state[row].Normalize();Render(row);
            return;
        }
        // Read-modify-write just the clicked property. A CLI edit must not be overwritten.
        await Control(p=>{
            var next=Config.From(p.Read().Current);
            change(next);next.Normalize();
            return p.Apply(next.ToOutputs());
        },text);
    }

    async void Commit(int row)
    {
        if(!InControl)return;
        var value=state[row].ToOutputs();
        await Control(p=>row switch{1=>p.Apply(value),2=>p.SaveDefaults(value),_=>p.Read()},
            new[]{"当前状态已更新","已应用设置，上电配置不变","已保存上电配置，下次上电生效"}[row],row);
    }

    async void ResetPulse(object s,RoutedEventArgs e)
    {
        if(InControl&&!state[0].Floating)await Control(p=>p.Pulse(10),"10 ms 复位脉冲完成");
    }

    async Task Control(Func<Probe,ProbeState> command,string text,int row=0)
    {
        if(!InControl)return;
        var p=probe!;
        await Run(async ()=>{
            ProbeState result;
            try{ result=await Task.Run(()=>command(p)); }
            catch(Exception ex){
                Write("操作失败 · "+ex.Message,Level.Error);
                try{result=await Task.Run(p.Read);}
                catch{Disconnect();return;}
                if(!closed)SyncState(result,0);
                return;
            }
            if(closed)return;
            SyncState(result,row);
            Write(text+(result.Current.ResetHighZ?"　RST 已高阻":""),Level.Success);
        });
    }

    void SyncState(ProbeState value,int row,bool initial=false)
    {
        var previous=state[0];var next=Config.From(value.Current);
        report=value;SetSpeed(value.HighSpeed);
        if(initial||row==1)state[1]=next with {};
        else{
            var draft=state[1];
            for(int k=1;k<=5;k++)if(previous.Get(k)==draft.Get(k))draft.Set(k,next.Get(k));
            if(draft.Route==previous.Route)draft.Route=next.Route;
            if(draft.Drive==previous.Drive)draft.Drive=next.Drive;
            draft.Normalize();
        }
        if(initial||row==2)state[2]=Config.From(value.Defaults);
        state[0]=next;
        if(initial||previous.DebugZ!=next.DebugZ||previous.V33!=next.V33||previous.V5!=next.V5)Blank();
        Render(row==2?2:0);
    }
    void Render(int mode)
    {
        busy=true;
        for(int r=0;r<3;r++){
            var a=state[r];
            for(int c=0;c<5;c++){
                var vis=c==4&&a.Floating?Visibility.Collapsed:Visibility.Visible;
                if(r==0){live[c].IsOn=a.Get(c+1);live[c].Visibility=vis;}
                else{settings[r-1,c].IsChecked=a.Get(c+1);settings[r-1,c].Visibility=vis;}
            }
            floating[r].Visibility=a.Floating?Visibility.Visible:Visibility.Collapsed;
            RenderResetSelectors(r);
        }
        var o=state[0];Pulse.IsEnabled=InControl&&!o.Floating;Read.IsEnabled=InControl&&!o.DebugZ;
        Actual.Text=report==null?"未连接":"  RST  "+o.Level+"      |      PC8 采样  "+(report.PinHigh?"高电平":"低电平");
        var v=state[mode];bool pp=v.Drive==1&&!v.Floating;
        MessageBar.Background=Ink(pp?0xeaa11du:0x359cfcu,26); MsgIcon.Text=pp?"\uE7BA":"\uE946";
        Hint.Text=(mode==0?"":titles[mode]+"预览　")+(v.Floating?"RST 随下载口高阻，驱动和内部上拉关闭。":(pp?"推挽会主动输出 3.3 V，请勿与其他输出并接。　":"")+(v.Route==0?"手动路由下，RST 独立于下载口高阻。":"MCU 和 JTAG 路由下，RST 会随下载口一起进入高阻。"));
        EnableResetSelectors(InControl);
        DrawPins(mode);busy=false;
    }
    // JP1 has two shared isolation controls. A pin click always addresses the
    // live output, even if a saved/draft pin map was being previewed.
    static int PinColumn(int n)=> n switch {
        1 or 3=>3,2 or 4 or 5 or 7=>4,8=>1,10=>2,9=>5,_=>0
    };
    void ClickPin(int n)
    {
        int col=PinColumn(n);
        if(working||!InControl||col==0 || (col==5 && state[0].Floating))return;
        Change(0,col,!state[0].Get(col));
    }
    Button PinButton(int n,string name,FrameworkElement content)
    {
        int c=PinColumn(n);
        var enabled=report!=null && (c!=3&&c!=4||report.SupportsHighZ) && c!=0 && !(n==9 && state[0].Floating);
        var target=new Button{Content=content,Style=StyleOf("SubtleButtonStyle"),Padding=new Thickness(0),
            BorderThickness=new Thickness(0),MinWidth=0,MinHeight=0,HorizontalAlignment=H.Stretch,VerticalAlignment=V.Stretch,
            HorizontalContentAlignment=H.Stretch,VerticalContentAlignment=V.Center,IsEnabled=enabled};
        string op=c switch{
            0=>"GND 共地，不能切换",
            1 or 2=>(state[0].Get(c)?"关闭":"开启")+names[c],
            3=>(state[0].UartZ?"恢复串口":"串口进入高阻")+"（1、3 脚）",
            4=>(state[0].DebugZ?"恢复下载口":"下载口进入高阻")+"（2、4、5、7 脚"+(state[0].Route==0?"":"及 9 脚")+"）",
            _=>!enabled?"RST 跟随下载口高阻，不能单独操作":state[0].Low?"取消 RST 拉低":"拉低 RST"
        };
        string label=$"JP1-{n} {name}　"+(enabled?"单击立即":"")+op;
        ToolTipService.SetToolTip(target,label);
        AutomationProperties.SetName(target,label);
        target.Click+=(_,_)=>ClickPin(n);
        return target;
    }
    void BuildPins()
    {
        for(int i=0;i<3;i++)
        {
            int which=i;
            var b=new Button{Content=new[]{"当前","设置","上电"}[i],Padding=new Thickness(8,3,8,4),FontSize=13};
            b.Click+=(_,_)=>Render(which);views[i]=b;Views.Children.Add(b);
        }
        for(int i=0;i<5;i++)Pinout.RowDefinitions.Add(new());
        foreach(int n in new[]{0,31,31,0})Pinout.ColumnDefinitions.Add(new(){Width=n==0?new GridLength(1,GridUnitType.Star):new GridLength(n)});
    }
    void DrawPins(int which)
    {
        view=which;
        for(int i=0;i<3;i++)views[i].Style=StyleOf(i==which?"AccentButtonStyle":"SubtleButtonStyle");
        var a=state[view];Protocol.Text=Mode;
        Pinout.Children.Clear();
        var block=new Border{Background=Ink(0x183149),CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1),BorderBrush=Ink(0x5481a5)};
        Grid.SetRowSpan(block,5);Grid.SetColumnSpan(block,2);Cell(Pinout,block,1);
        void Pin(int n,string signal,string label,uint color)
        {
            if(report==null && n!=6){label="—";color=0x758399;}
            bool left=(n&1)==1, off=label is "未用" or "关闭" or "高阻";int row=(n-1)/2;
            if(label=="高阻")color=0xa56c00;
            if(label is "未用" or "关闭")color=0x6b778a;
            var number=Text(n.ToString(),12,true);number.Foreground=Ink(off?0xe5ecf5u:0x0c2639u);
            var pin=new Border{Width=21,Height=19,CornerRadius=new CornerRadius(3),Child=number,BorderThickness=new Thickness(1),
                BorderBrush=Ink(off?0x738aa3u:0xffe6abu),Background=Ink(off?0x344b63u:n==1?0x85d9ffu:0xffdb8au)};
            Cell(Pinout,PinButton(n,signal,pin),left?1:2,row);
            var line=new Grid();
            for(int i=0;i<3;i++)line.ColumnDefinitions.Add(new(){Width=(left?i==2:i==0)?new GridLength(1,GridUnitType.Star):GridLength.Auto});
            var sig=Text(signal,13,true);sig.Margin=new Thickness(6,0,6,0);sig.FontFamily=new FontFamily("Consolas");
            if(label=="未用")sig.Opacity=.55;
            var tag=Text(label,12);tag.Foreground=Dark?Ink(0xf0f6ff):Ink(color);
            Cell(line,new Border{Child=tag,Background=Ink(color,Dark?(byte)110:(byte)24),CornerRadius=new CornerRadius(4),Width=42,Height=21},left?0:2);
            Cell(line,sig,1);
            Cell(line,new Border{Height=1,Background=Ink(0x889ab0,145)},left?2:0);
            var caption=PinButton(n,signal,line);caption.IsTabStop=false;Cell(Pinout,caption,left?0:3,row);
        }
        void DebugPin(int n,string sig,string dir,bool used=true)=>Pin(n,sig,a.DebugZ?"高阻":used?dir:"未用",0x155cac);
        bool j=Mode=="JTAG",sdi=Mode=="WCH-SDI",rv=Mode=="RV-SWD";
        Pin(1,"RX",a.UartZ?"高阻":"输入",0x007975);
        DebugPin(2,j?"TCK":rv?"CLK":"SWCLK","输出",!sdi);
        Pin(3,"TX",a.UartZ?"高阻":"输出",0x007975);
        DebugPin(4,j?"TMS":sdi?"SWIO":rv?"IO":"SWDIO",j?"输出":"双向");
        DebugPin(5,"TDO","输入",j);Pin(6,"GND","共地",0x566477);DebugPin(7,"TDI","输出",j);
        Pin(8,"3.3 V",a.V33?"输出":"关闭",0xab4511);
        Pin(9,new[]{"RST","nRESET","nTRST"}[a.Route],a.Level,0x6942ac);
        Pin(10,"5 V",a.V5?"输出":"关闭",0xab4511);
    }
}
