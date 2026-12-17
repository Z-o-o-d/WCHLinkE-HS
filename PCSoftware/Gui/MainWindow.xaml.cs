#nullable enable
namespace LinkEGui;

public sealed partial class MainWindow : Window
{
    sealed record Config
    {
        public bool V33, V5, UartZ, DebugZ, Low;
        public int Route=2, Drive;
        public bool Floating => DebugZ && Route!=0;
        public void Normalize(){if(Floating)Low=false;}
        public bool Get(int col)=>col switch {1=>V33,2=>V5,3=>UartZ,4=>DebugZ,5=>Low,_=>false};
        public void Set(int col,bool value)
        {
            switch(col){case 1: V33=value;break;case 2:V5=value;break;case 3:UartZ=value;break;case 4:DebugZ=value;break;case 5:Low=value;break;}
            Normalize();
        }
        public static Config From(Outputs o)=>new(){V33=o.V33,V5=o.V5,Low=o.ResetLow,Route=(int)o.Route,
            Drive=(int)o.Drive,UartZ=o.UartHighZ,DebugZ=o.DebugHighZ};
        public Outputs ToOutputs()=>new(){V33=V33,V5=V5,ResetLow=Low,Route=(ResetRoute)Route,
            Drive=(ResetDrive)Drive,UartHighZ=UartZ,DebugHighZ=DebugZ};
        public string Level => Floating?"高阻":Low?"拉低":Drive switch{1=>"拉高",2=>"弱上拉",_=>"释放"};
    }
    readonly string[] titles=["当前状态","设置状态","上电状态"], routes=["手动","MCU · nRESET","JTAG · nTRST"],drivers=["开漏","推挽","内置上拉"];
    readonly string[] names=["状态","3.3 V 输出","5 V 输出","串口高阻","下载口高阻","RST 拉低","RST 路由","驱动方式","操作"];
    readonly Config[] state=[new(),new(),new()];
    readonly DispatcherTimer heartbeat=new(){Interval=TimeSpan.FromMilliseconds(100)};
    readonly ToggleSwitch[] live=new ToggleSwitch[5];
    readonly CheckBox[,] settings=new CheckBox[2,5];
    readonly TextBlock[] floating=new TextBlock[3];
    readonly Button[] views=new Button[3];
    readonly WheelComboBox[] routeBoxes=new WheelComboBox[3],driveBoxes=new WheelComboBox[3];
    readonly string[] buses=["JTAG","ARM-SWD","WCH-SDI","RV-SWD"];

    int view,phase;
    bool busy=true,working,closed,flashing;
    Probe? probe;
    ProbeState? report;
    bool InControl=>probe!=null && report!=null && !working && !closed;
    bool Dark=>App.Dark;
    string Mode=>buses[Math.Max(Bus.SelectedIndex,0)];
    static SolidColorBrush Ink(uint rgb,byte alpha=255)=>new(Color.FromArgb(alpha,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
    static Style StyleOf(string key)=>(Style)Application.Current.Resources[key];
    static TextBlock Text(string s,double size=14,bool bold=false)
        =>new(){Text=s,VerticalAlignment=V.Center,HorizontalAlignment=H.Center,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal};
    static void Cell(Grid host,FrameworkElement e,int col,int row=0)
    {
        Grid.SetColumn(e,col); Grid.SetRow(e,row); host.Children.Add(e);
    }
    public MainWindow()
    {
        InitializeComponent();
        Width=Math.Min(1240,SystemParameters.WorkArea.Width);
        Height=Math.Min(904,SystemParameters.WorkArea.Height);
        Pattern.ItemsSource=new[]{"单闪","双闪","三闪"};Pattern.SelectedIndex=1;
        Bus.ItemsSource=buses;Bus.SelectedIndex=0;
        InitLogs();BuildTable();BuildPins();

        heartbeat.Tick+=Heartbeat;
        Closing+=(_,e)=>{if(flashing){e.Cancel=true;Write("升级过程中请勿退出或断电。",Level.Warning);}};
        Closed+=(_,_)=>{closed=true;heartbeat.Stop();StopLocator();};
        LockUi(true);
        Loaded+=OnLoaded;
    }

    void OpenMonitor(object sender,RoutedEventArgs args)
    {
        try{
            string dir=AppDomain.CurrentDomain.BaseDirectory;
            string exe=Path.Combine(dir,"LinkE-Monitor.exe");
            if(!File.Exists(exe))throw new FileNotFoundException("请将 LinkE-Monitor.exe 放到 LinkE-GUI.exe 同一目录。");
            using var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe){
                WorkingDirectory=dir,UseShellExecute=false
            });
        }catch(Exception ex){Write("无法打开设备监视 · "+ex.Message,Level.Error);}
    }
    void Theme(object sender,RoutedEventArgs args)
    {
        App.SetTheme(!Dark);
        Render(view);
        PaintLogs();
    }

    async void OnLoaded(object s,RoutedEventArgs e)
    {
        Loaded-=OnLoaded;
        PrepareChecks();
        busy=false;working=false;
        await Run(()=>Scan());
        if(!closed){heartbeat.Start();StartWireless();}
        RunGuiChecks();
    }

    partial void PrepareChecks();
    partial void RunGuiChecks();
    void LockUi(bool locked)
    {
        working=locked;
        bool attached=InControl;
        Device.IsEnabled=!locked && Device.Items.Count>0;
        Refresh.IsEnabled=RecentButton.IsEnabled=!locked;
        Signals.IsHitTestVisible=PinCard.IsEnabled=attached;
        Signals.Opacity=PinCard.Opacity=attached?1:.5;
        ProbeLogButton.IsEnabled=attached;
        EnterButton.IsEnabled=attached && iapCount==0;
        bool canUpdate=!locked && ((attached && iapCount==0)||iapSelected);
        StockMenu.IsEnabled=canUpdate && !ManagingLinkW;
        WriteButton.IsEnabled=canUpdate && (!ManagingLinkW||linkWReady);
        Locate.IsEnabled=Pattern.IsEnabled=attached && report!.SupportsLocator;
        Read.IsEnabled=attached && !state[0].DebugZ;
        Pulse.IsEnabled=attached && !state[0].Floating;
        Bus.IsEnabled=!locked;
        EnableResetSelectors(attached);
        for(int i=0;i<5;i++){
            bool canUse=attached&&((i!=2&&i!=3)||report!.SupportsHighZ);
            live[i].IsEnabled=canUse;
            for(int r=0;r<2;r++)settings[r,i].IsEnabled=canUse;
        }
        foreach(var b in actionButtons)b.IsEnabled=attached;
        RefreshWireless();SetIspReady();
    }
    readonly List<Button> actionButtons=new();
    async Task Run(Func<Task> operation)
    {
        if(working||closed)return;
        LockUi(true);
        try{await operation();}
        catch(Exception ex){Write(ex.Message,Level.Error);}
        finally{if(!closed)LockUi(false);}
    }
}
