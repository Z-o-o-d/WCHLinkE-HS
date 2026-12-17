#nullable enable
namespace LinkEGui;

public partial class LinkWGuide : Window
{
    public LinkWGuide()
    {
        InitializeComponent();
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        HexName.Text=IspPackage.LinkWHexName;
        CopyPath.ToolTip=IspPackage.LinkWHexPath;
        PathHint.Text=File.Exists(IspPackage.LinkWHexPath)?"WCHISPStudio · 用户程序文件":"未找到完整 HEX，请检查 LinkW 目录。";
        PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)Close();};
    }

    internal void ShowRecovery(string uid,bool retry)
    {
        var focus=retry?RetryStep:ProtectStep;
        (retry?ProtectStep:RetryStep).ClearValue(TextBlock.ForegroundProperty);
        focus.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
        PathHint.Text="核对 UID  "+uid;
        focus.BringIntoView();
    }

    void CopyHex(object sender,RoutedEventArgs e)
    {
        if(!File.Exists(IspPackage.LinkWHexPath)){
            PathHint.Text="未找到完整 HEX，请检查 LinkW 目录。";
            return;
        }
        try{
            Clipboard.SetText(IspPackage.LinkWHexPath);
            PathHint.Text="路径已复制，可粘贴到文件选择框。";
        }catch(ExternalException){PathHint.Text="剪贴板被占用，请重试。";}
    }
    void CloseGuide(object sender,RoutedEventArgs e)=>Close();
}
