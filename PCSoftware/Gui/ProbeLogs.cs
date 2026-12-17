#nullable enable
using System.Threading;
namespace LinkEGui;

public sealed partial class MainWindow
{
    readonly Dictionary<string,Window> logWindows=new();
    void OpenProbeLog(object sender,RoutedEventArgs e)
    {
        if(probe==null){Write("下载器日志需要通过 USB 连接并选中探针。",Level.Warning);return;}
        string id=probe.Serial;
        if(logWindows.TryGetValue(id,out var open)){
            if(open.WindowState==WindowState.Minimized)open.WindowState=WindowState.Normal;
            open.Activate();return;
        }
        var panel=new DockPanel{Margin=new Thickness(16)};
        var bar=new DockPanel{Margin=new Thickness(0,0,0,12)};
        DockPanel.SetDock(bar,Dock.Top);panel.Children.Add(bar);
        var tools=new StackPanel{Orientation=Orientation.Horizontal};
        DockPanel.SetDock(tools,Dock.Right);bar.Children.Add(tools);
        var status=Text("正在打开日志 HID…",14,true);
        status.HorizontalAlignment=H.Left;
        bar.Children.Add(status);
        var view=Document();
        view.FontFamily=new FontFamily("Consolas, Microsoft YaHei UI");
        view.TextWrapping=TextWrapping.NoWrap;
        view.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
        view.Padding=new Thickness(10);
        view.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty,"CardFill");
        view.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty,"Text");
        var footer=Text("USB · MI_04     最多保留 2000 条，时间为电脑接收时间",12);
        footer.Margin=new Thickness(0,8,0,0);footer.HorizontalAlignment=H.Left;
        footer.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty,"MinorText");
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
        panel.Children.Add(view);
        var window=Popup("下载器日志  ·  "+id,panel);
        window.Width=760;window.MinWidth=540;
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty,"Page");
        window.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty,"Text");
        var stop=new CancellationTokenSource();
        var entries=new Queue<string>();
        bool follow=true;
        Button Add(string label,RoutedEventHandler handler){
            var b=new Button{Content=label,Margin=new Thickness(6,0,0,0)};
            b.Click+=handler;tools.Children.Add(b);return b;
        }
        Add("暂停滚动",(s,_)=>{
            follow=!follow;
            ((Button)s).Content=follow?"暂停滚动":"自动滚动";
            if(follow)view.ScrollToEnd();
        });
        Add("复制日志",(_,_)=>{
            try{if(entries.Count>0)Clipboard.SetText(string.Join(Environment.NewLine,entries));}
            catch(Exception ex){Write(ex.Message,Level.Error);}
        });
        Add("清空",(_,_)=>{entries.Clear();view.Clear();});
        string? previousError=null;
        void Append(string msg){
            if(stop.IsCancellationRequested)return;
            string line=DateTime.Now.ToString("HH:mm:ss.fff")+"  "+msg;
            entries.Enqueue(line);
            if(entries.Count>2000){
                for(int i=0;i<100;i++)entries.Dequeue();
                view.Text=string.Join(Environment.NewLine,entries)+Environment.NewLine;
            }else view.AppendText(line+Environment.NewLine);
            if(follow)view.ScrollToEnd();
        }
        logWindows.Add(id,window);
        window.Closed+=(_,_)=>{logWindows.Remove(id);stop.Cancel();};
        window.Loaded+=async (_,_)=>{
            var token=stop.Token;
            try{
                while(!token.IsCancellationRequested){
                    try{
                        await Task.Run(async ()=>{
                            var current=Probe.Find().SingleOrDefault(p=>p.Serial==id);
                            if(current==null)throw new IOException("等待该下载器重新接入 USB。");
                            await current.ReadLogs(line=>Dispatcher.InvokeAsync(()=>{
                                if(token.IsCancellationRequested)return;
                                previousError=null;status.Text=id+"   ·   正在接收";
                                Append(line);
                            }),token);
                        },token);
                    }catch(Exception ex) when(!token.IsCancellationRequested){
                        status.Text=id+"   ·   等待连接";
                        if(previousError!=ex.Message){Append(ex.Message);previousError=ex.Message;}
                        await Task.Delay(2000,token);
                    }
                }
            }catch(Exception) when(token.IsCancellationRequested){}
            finally{stop.Dispose();}
        };
        window.Show();
    }
}
