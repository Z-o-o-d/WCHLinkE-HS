#nullable enable
namespace LinkEGui;

public sealed partial class MainWindow
{
    enum Level { Info, Success, Warning, Error }
    sealed record Entry(string Time,Level Severity,string Message)
    {
        public string Label=>Severity.ToString().ToUpperInvariant();
        public override string ToString()=>$"{Time}  {Label,-8}  {Message}";
    }
    readonly Queue<Entry> history=new();
    readonly Dictionary<Level,ToggleButton> filters=new();
    readonly Dictionary<Level,TextBlock> totals=new();
    readonly Dictionary<Level,Border> chips=new();
    static (uint fill,uint text) Colors(Level level,bool dark)=>level switch
    {
        Level.Success => (0x008549,dark?0x61ffaeu:0x006837u),
        Level.Warning => (0xffa515,dark?0xffc352u:0x994000u),
        Level.Error   => (0xd41139,dark?0xff8191u:0xbf062cu),
        _             => (0x0066e4,dark?0x70c3ffu:0x0052b5u)
    };

    Border Badge(Level level)
    {
        var label=Text(level.ToString().ToUpperInvariant(),12,true);
        label.FontFamily=new FontFamily("Consolas");
        label.Foreground=Ink(level==Level.Warning?0x301700u:0xffffffu);
        return new Border{Background=Ink(Colors(level,Dark).fill),Child=label,
            CornerRadius=new CornerRadius(4),Width=78,Height=22,VerticalAlignment=V.Top};
    }
    void InitLogs()
    {
        foreach(Level level in Enum.GetValues(typeof(Level)))
        {
            var label=Text("",13,true);
            label.FontFamily=new FontFamily("Consolas");
            totals[level]=label;
            var chip=new Border{Child=label,Padding=new Thickness(12,2,12,2),Height=24,CornerRadius=new CornerRadius(5)};
            chips[level]=chip;
            var box=new ToggleButton{
                Content=chip,MinWidth=0,MinHeight=0,IsChecked=true,Padding=new Thickness(0),
                Background=Ink(0,0),BorderThickness=new Thickness(0),Margin=new Thickness(0,0,6,0),Style=StyleOf("FilterStyle")
            };
            AutomationProperties.SetName(box,level+" 日志筛选");
            ToolTipService.SetToolTip(box,"点击切换该级别 · 彩色显示，灰色隐藏");
            box.Click+=(_,_)=>PaintLogs();
            filters[level]=box;
            Filters.Children.Add(box);
        }
        UpdateCounts();
        Log.SizeChanged+=(_,_)=>LogScroll.ScrollToEnd();
    }
    bool VisibleEntry(Entry line)=>filters[line.Severity].IsChecked==true;

    void Append(Entry item)
    {
        var line=new Grid{Margin=new Thickness(0,0,0,3)};
        foreach(int w in new[]{78,88,0})line.ColumnDefinitions.Add(new(){Width=w==0?new GridLength(1,GridUnitType.Star):new GridLength(w)});
        var time=Text(item.Time,13);time.FontFamily=new FontFamily("Consolas");time.Opacity=.8;
        time.VerticalAlignment=V.Top;time.Margin=new Thickness(0,2,0,0);
        Cell(line,time,0);Cell(line,Badge(item.Severity),1);
        var message=Text(item.Message,14,item.Severity!=Level.Info);
        message.Foreground=Ink(Colors(item.Severity,Dark).text);
        message.TextWrapping=TextWrapping.Wrap;message.HorizontalAlignment=H.Stretch;message.Margin=new Thickness(5,0,0,0);
        Cell(line,message,2);Log.Children.Add(line);
    }
    void Write(string msg,Level level=Level.Info)
    {
        if(closed)return;
        var entry=new Entry(DateTime.Now.ToString("HH:mm:ss"),level,msg);
        history.Enqueue(entry);
        if(history.Count>500 && VisibleEntry(history.Dequeue()))Log.Children.RemoveAt(0);
        if(VisibleEntry(entry))Append(entry);
        UpdateCounts();
        if(VisibleEntry(entry))LogScroll.ScrollToEnd();
    }
    void UpdateCounts()
    {
        foreach(var level in totals.Keys){
            var total=totals[level];
            bool on=filters[level].IsChecked==true;
            total.Text=level.ToString().ToUpperInvariant()+"  "+history.Count(line=>line.Severity==level);
            total.Foreground=Ink(on?(level==Level.Warning?0x301700u:0xffffffu):(Dark?0xd6dce5u:0x535e6du));
            chips[level].Background=Ink(on?Colors(level,Dark).fill:(Dark?0x444c56u:0xe1e6ecu));
        }

    }
    void PaintLogs()
    {
        Log.Children.Clear();
        foreach(var item in history.Where(VisibleEntry))Append(item);
        UpdateCounts();
    }
    void ClearLog(object s,RoutedEventArgs e){history.Clear();PaintLogs();}
    void CopyLog(object s,RoutedEventArgs e)
    {
        try{
            Clipboard.SetText(string.Join(Environment.NewLine,history.Where(VisibleEntry)));
        }catch(Exception ex){Write(ex.Message,Level.Error);}
    }
}
