using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LinkEMonitor {
    public sealed class Rails { public bool V33,V5; }
    public sealed class Device {
        public Rails Current;
        public string Id,Model,Usb,Com,Ble,Tcp,LastSeen,Firmware,Error,TcpInfo,Owner;
        public bool BleOnline,Selected,Serving;
        public int Port,Retries;
        public int? Rssi;
        public bool Online { get {return Usb!="离线"||BleOnline;} }
    }
    public sealed class Snapshot {
        public Device[] Devices;
        public bool Gui,AutoPair,AutoServe;
        public string BluetoothError;
    }

    // Query the same inventory that scripts see. The monitor never opens a BLE connection.
    sealed class MonitorWindow:Form {
        static readonly Color Navy=Color.FromArgb(22,51,83),Grey=Color.FromArgb(102,116,136),
            Green=Color.FromArgb(0,123,81),Blue=Color.FromArgb(0,96,181),Amber=Color.FromArgb(159,84,0);
        readonly DataGridView table=new DataGridView();
        readonly Label counts=new Label(),footer=new Label();
        readonly CheckBox offline=new CheckBox(),refresh=new CheckBox();
        readonly Timer timer=new Timer{Interval=2000};
        Snapshot data;
        bool polling;
        static Label Caption(string s,float pt,Color color){
            return new Label{Text=s,AutoSize=true,ForeColor=color,Font=new Font("Microsoft YaHei UI",pt,FontStyle.Bold)};
        }
        public MonitorWindow(){
            Text="LinkE-Monitor  ·  下载器连接监视器";
            Font=new Font("Microsoft YaHei UI",9.5f);
            StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(1324,572);MinimumSize=new Size(980,380);
            BackColor=Color.FromArgb(245,248,252);
            var top=new Panel{Height=81,Dock=DockStyle.Top,BackColor=Navy};
            var title=Caption("LinkE   /   下载器连接监视器",14,Color.White);
            title.Location=new Point(18,12);top.Controls.Add(title);
            counts.Text="正在读取连接状态…";counts.AutoSize=true;
            counts.ForeColor=Color.FromArgb(188,220,246);counts.Location=new Point(20,48);top.Controls.Add(counts);
            var options=new FlowLayoutPanel{Dock=DockStyle.Right,Width=310,Padding=new Padding(0,22,0,0),WrapContents=false};
            offline.Text="显示离线";refresh.Text="自动刷新";
            foreach(var c in new[]{offline,refresh}){
                c.ForeColor=Color.White;c.AutoSize=true;c.Checked=true;c.Margin=new Padding(0,8,15,0);
                options.Controls.Add(c);
            }
            var force=new Button{Text="立即刷新",BackColor=Color.FromArgb(232,244,255),ForeColor=Navy,Width=92,Height=32,FlatStyle=FlatStyle.Flat};
            force.FlatAppearance.BorderSize=0;options.Controls.Add(force);top.Controls.Add(options);
            footer.Dock=DockStyle.Bottom;footer.Height=40;footer.Padding=new Padding(16,0,8,0);
            footer.TextAlign=ContentAlignment.MiddleLeft;footer.ForeColor=Grey;footer.AutoEllipsis=true;
            var area=new Panel{Padding=new Padding(14,14,14,0),Dock=DockStyle.Fill};
            table.Dock=DockStyle.Fill;table.ReadOnly=true;table.AllowUserToAddRows=false;
            table.AllowUserToDeleteRows=false;table.AllowUserToResizeRows=false;table.RowHeadersVisible=false;
            table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;table.MultiSelect=false;
            table.BackgroundColor=Color.White;table.BorderStyle=BorderStyle.None;
            table.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            table.GridColor=Color.FromArgb(232,237,244);table.EnableHeadersVisualStyles=false;
            table.ColumnHeadersHeight=40;table.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
            table.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{ForeColor=Navy,BackColor=Color.FromArgb(224,234,246),
                Font=new Font(Font,FontStyle.Bold),Alignment=DataGridViewContentAlignment.MiddleCenter};
            table.RowTemplate.Height=44;table.DefaultCellStyle.ForeColor=Navy;table.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleCenter;
            table.DefaultCellStyle.SelectionBackColor=Color.FromArgb(227,242,255);table.DefaultCellStyle.SelectionForeColor=Navy;
            table.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(248,250,253);
            string[] columns={"下载器 ID","型号","USB","串口","蓝牙","信号 / dBm","TCP 服务","端口","重传","3.3 V 开关","5 V 开关","固件版本","最近连接"};
            int[] widths={114,68,62,68,120,92,94,57,54,92,82,178,165};
            for(int i=0;i<columns.Length;i++){
                var col=new DataGridViewTextBoxColumn{HeaderText=columns[i],Name="field"+i,MinimumWidth=widths[i],
                    FillWeight=widths[i],AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,SortMode=DataGridViewColumnSortMode.NotSortable};
                table.Columns.Add(col);
            }
            area.Controls.Add(table);Controls.Add(area);Controls.Add(footer);Controls.Add(top);
            table.CellDoubleClick+=(s,e)=>{
                if(e.RowIndex<0)return;
                try{Clipboard.SetText((string)table.Rows[e.RowIndex].Cells[0].Value);footer.Text="下载器 ID 已复制。";}
                catch(System.Runtime.InteropServices.ExternalException){footer.Text="剪贴板忙，请重试。";}
            };
            offline.CheckedChanged+=(s,e)=>Render();force.Click+=async (s,e)=>await Poll();
            timer.Tick+=async (s,e)=>{if(refresh.Checked)await Poll();};
            Shown+=async (s,e)=>{
                await Poll();
#if MONITOR_CHECK
                if(data==null||table.Rows.Count!=data.Devices.Length)Environment.ExitCode=1;
                using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,new Rectangle(0,0,Width,Height));bmp.Save("Monitor.png");}
                File.WriteAllText("monitor-check.txt",counts.Text+" / "+footer.Text);
                Close();
#else
                if(!IsDisposed)timer.Start();
#endif
            };
            FormClosed+=(s,e)=>timer.Dispose();
        }
        static Snapshot Read(){
            var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"linkectl.exe");
            var start=new ProcessStartInfo(path,"status"){
                WorkingDirectory=Path.GetDirectoryName(path),CreateNoWindow=true,UseShellExecute=false,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            using(var p=Process.Start(start)){
                var output=p.StandardOutput.ReadToEndAsync();
                var err=p.StandardError.ReadToEndAsync();
                if(!p.WaitForExit(15000)){p.Kill();throw new IOException("状态查询超时");}
                if(p.ExitCode!=0)throw new IOException(err.Result.Trim());
                return new JavaScriptSerializer().Deserialize<Snapshot>(output.Result);
            }
        }
        async Task Poll(){
            if(polling||IsDisposed)return;
            polling=true;
            try{
                var result=await Task.Run((Func<Snapshot>)Read);
                if(!IsDisposed){data=result;Render();}
            }catch(Exception ex){
                if(!IsDisposed){
                    data=null;table.Rows.Clear();counts.Text="状态不可用";footer.ForeColor=Amber;footer.Text=ex.Message;
                }
            }finally{polling=false;}
        }
        static void ColorCell(DataGridViewRow row,int index,Color color){
            row.Cells[index].Style.ForeColor=color;row.Cells[index].Style.SelectionForeColor=color;
        }
        void Render(){
            if(data==null)return;
            var list=data.Devices;
            var now=DateTime.Now.ToString("HH:mm:ss");
            counts.Text=String.Format("共 {0} 只     在线 {1}     USB {2}     蓝牙 {3}     TCP 监听 {4}     TCP 已连接 {5}",
                list.Length,list.Count(x=>x.Online),list.Count(x=>x.Usb!="离线"),list.Count(x=>x.BleOnline),
                list.Count(x=>x.Tcp=="监听中"),list.Count(x=>x.Tcp=="已连接"));
            footer.Text=String.Format("{0} 更新     自动配对 {1}     自动服务 {2}     双击行复制 ID     {3}",now,
                data.AutoPair?"开":"关",data.AutoServe?"开":"关",data.BluetoothError??"");
            footer.ForeColor=data.BluetoothError==null?Grey:Amber;
            string selected=table.CurrentRow==null?null:table.CurrentRow.Cells[0].Value as string;
            int scroll=table.FirstDisplayedScrollingRowIndex;
            table.SuspendLayout();
            try{
                table.Rows.Clear();
                foreach(var d in list.Where(x=>offline.Checked||x.Online).OrderByDescending(x=>x.Online).ThenBy(x=>x.Id)){
                    int n=table.Rows.Add(d.Id,d.Model,d.Usb,d.Com??"—",d.Ble,d.Rssi.HasValue?d.Rssi.Value.ToString():"—",
                        d.Tcp,d.Port==0?"—":d.Port.ToString(),d.Model=="LinkW"?d.Retries.ToString():"—",
                        d.Current==null?"—":d.Current.V33?"开":"关",d.Current==null?"—":d.Current.V5?"开":"关",d.Firmware??"—",d.LastSeen??"—");
                    var row=table.Rows[n];
                    if(!d.Online)row.DefaultCellStyle.ForeColor=Grey;
                    row.Cells[0].ToolTipText=d.Error??"双击复制 ID";
                    row.Cells[6].ToolTipText=(d.Owner+"  "+d.TcpInfo).Trim();
                    ColorCell(row,2,d.Usb=="HS"?Green:d.Usb=="FS"?Amber:Grey);
                    ColorCell(row,4,d.BleOnline?Green:Grey);
                    ColorCell(row,5,d.Rssi.HasValue?(d.Rssi.Value>=-75?Green:Amber):Grey);
                    ColorCell(row,6,d.Tcp=="已连接"?Green:d.Tcp=="监听中"?Blue:Grey);
                    row.Cells[9].ToolTipText=row.Cells[10].ToolTipText="固件电源开关回读，实际电压请在 JP1 测量。";
                    ColorCell(row,9,d.Current!=null&&d.Current.V33?Green:Grey);
                    ColorCell(row,10,d.Current!=null&&d.Current.V5?Green:Grey);
                    if(d.Retries>0)ColorCell(row,8,Amber);
                    if(d.Id==selected)table.CurrentCell=row.Cells[0];
                }
                if(scroll>=0&&scroll<table.RowCount)table.FirstDisplayedScrollingRowIndex=scroll;
            }finally{table.ResumeLayout();}
        }
        [STAThread] static void Main(){
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MonitorWindow());
        }
    }
}
