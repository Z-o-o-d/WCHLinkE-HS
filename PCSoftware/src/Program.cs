using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.IO;
using System.Threading.Tasks;

namespace LinkE {
    static class Program {
        [STAThread] static int Main(string[] a) {
            if(a.Length==0) {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Switcher());
                return 0;
            }
            try {
                switch(a[0]) {
                    case "lookup": Console.WriteLine(ChipDetector.Lookup(a[1],a[2])); return 0;
                    case "detect-rv": ChipDetector.DetectRv(Console.WriteLine); return 0;
                    case "list":
                        Console.WriteLine(Switcher.Devices());
                        foreach(var item in Probe.Find()) Console.WriteLine(item+"  "+item.VersionLabel);
                        return 0;
                    case "identify-iap": LinkIap.Identify(); return 0;
                    case "flash": LinkIap.Update(a[1],Console.WriteLine); return 0;
                    case "stage": Console.WriteLine(Firmware.Stage(a[1])); return 0;
                    case "update": Firmware.OpenUpdater(a[1]); return 0;
                    case "rv": case "arm": Firmware.Mode(a[0]=="rv"); return 0;
                }
                var matches=Probe.Find().Where(x=>String.Equals(a[1],x.Serial,StringComparison.OrdinalIgnoreCase) ||
                    (x.Port!="?" && String.Equals(a[1],x.Port,StringComparison.OrdinalIgnoreCase))).ToArray();
                if(matches.Length!=1) throw new ArgumentException("未找到唯一探针，请用 list 查看并按 COM 口指定。");
                Probe p=matches[0];
                switch(a[0]) {
                    case "detect": ChipDetector.Detect(p,a[2],Console.WriteLine); break;
                    case "iap": p.EnterIap(); Console.WriteLine("IAP OK"); break;
                    case "read": Console.WriteLine(p.VersionLabel+" | "+p.Read()); break;
                    case "pulse": Console.WriteLine(p.Pulse(int.Parse(a[2]))); break;
                    case "apply": case "save":
                        if(a.Length!=6 || !a.Skip(2).Take(3).All(x=>x=="0"||x=="1")) throw new ArgumentException("V33 V5 RST_LOW must be 0/1");
                        var o=new Outputs { V33=a[2]=="1", V5=a[3]=="1", ResetLow=a[4]=="1",
                            Route=(ResetRoute)Enum.Parse(typeof(ResetRoute),a[5],true)};
                        Console.WriteLine(a[0]=="apply" ? p.Apply(o) : p.SaveDefaults(o));
                        break;
                    default: throw new ArgumentException("list | detect ID WCH-SDI/JTAG/ARM-SWD/RV-SWD | lookup MODE 0xID | read ID | apply/save ID V33 V5 RST_LOW Manual/MCU/JTAG | pulse ID ms | iap ID | identify-iap | rv | arm | stage/update/flash hs/stock/jtag");
                }
                return 0;
            } catch(Exception ex) {Console.Error.WriteLine(ex.Message);return 1;}
        }
    }

    class Switcher : Form {
        readonly ComboBox devices=new ComboBox(), images=new ComboBox(), bus=new ComboBox();
        readonly Label status=new Label();
        readonly TextBox log=new TextBox();
        readonly Options edit=new Options(), boot=new Options();
        readonly Label live=new Label();
        void ShowCurrent(Outputs o) {
            live.Text="3.3 V  "+(o.V33?"开":"关")+"       5 V  "+(o.V5?"开":"关")+"       RST  "+(o.ResetLow?"拉低":"释放")+"       "+new[]{"手动","MCU · nRESET","JTAG · nTRST"}[(int)o.Route];
        }
        static readonly string[] keys={"hs","stock","jtag"};
        class Options {
            public CheckBox a=new CheckBox(),b=new CheckBox(),low=new CheckBox();
            public ComboBox source=new ComboBox();
            public void Show(Outputs v) {a.Checked=v.V33;b.Checked=v.V5;low.Checked=v.ResetLow;source.SelectedIndex=(int)v.Route;}
            public Outputs Get() {return new Outputs{V33=a.Checked,V5=b.Checked,ResetLow=low.Checked,Route=(ResetRoute)source.SelectedIndex};}
        }
        public static string Devices() {
            return String.Format("原厂 RV {0}    ARM {1}    JTAG {2}    IAP {3}",Firmware.Count(0x1a86,0x8010),
                Firmware.Count(0x1a86,0x8012),Firmware.Count(0x1a86,0x55dd),Firmware.Count(0x4348,0x55e0));
        }
        void Log(string s) { log.AppendText(DateTime.Now.ToString("HH:mm:ss  ")+s+Environment.NewLine); }
        T Put<T>(T c,int x,int y,int w,int h,string name="") where T:Control {
            c.Text=name;
            c.SetBounds(x,y,w,h);
            Controls.Add(c);
            return c;
        }
        void LabelAt(string s,int x,int y,int w) {
            Put(new Label{TextAlign=ContentAlignment.MiddleLeft},x,y,w,30,s);
        }
        void ButtonAt(string s,int x,int y,int w,Action handler,bool primary=false) {
            var button=Put(new Button{FlatStyle=FlatStyle.Flat,BackColor=primary?Color.FromArgb(18,95,155):Color.White,
                ForeColor=primary?Color.White:ForeColor,Cursor=Cursors.Hand},x,y,w,34,s);
            button.FlatAppearance.BorderColor=Color.FromArgb(177,195,213);
            button.Click+=delegate { Try(handler); };
        }
        void Try(Action handler) {try{handler();}catch(Exception e){Log(e.Message);}}
        void Row(Options r,int y,string label) {
            LabelAt(label,22,y,92);
            Put(r.a,118,y,78,31,"3.3 V");
            Put(r.b,197,y,64,31,"5 V");
            Put(r.low,264,y,109,31,"RST 拉低");
            Put(r.source,379,y+2,163,31);
            r.source.DropDownStyle=ComboBoxStyle.DropDownList;
            r.source.Items.AddRange(new[]{"手动","MCU · nRESET","JTAG · nTRST"});
            r.source.SelectedIndex=2;
            r.a.Checked=r.b.Checked=true;
        }
        Probe Selected() {
            var p=devices.SelectedItem as Probe;
            if(p==null) throw new IOException("请选择一只 LinkE-HS。");
            return p;
        }
        void Read() {
            Text="LinkE-HS   |   下载器管理   |   "+Selected()+"   "+Selected().VersionLabel;
            var state=Selected().Read(); ShowCurrent(state.Current); edit.Show(state.Current); boot.Show(state.Defaults);
            Log(Selected()+"  "+Selected().VersionLabel+"  "+(state.HighSpeed?"USB High Speed":"USB Full Speed")+"    PC8 采样 "+(state.PinHigh?"高":"低"));
        }
        static string ImageLabel() {
            var version=Firmware.ImageVersion();
            return "LinkE-HS "+(version==null?"版本未知":"v"+version)+"  ·  SWD / JTAG / SDI";
        }
        void RefreshList() {
            Text="LinkE-HS   |   下载器管理";
            var label=ImageLabel();
            if (!label.Equals(images.Items[0])) {
                bool selected=images.SelectedIndex==0;
                if(selected) images.SelectedIndex=-1;
                images.Items[0]=label;
                if(selected) images.SelectedIndex=0;
            }
            status.Text=Devices();
            string old=devices.Text; live.Text="未读取";
            devices.Items.Clear();
            foreach(var p in Probe.Find()) devices.Items.Add(p);
            if(devices.Items.Count==1) devices.SelectedIndex=0;
            else if(old.Length>0) devices.SelectedIndex=devices.FindStringExact(old);
            if(devices.Items.Count==0) Log("未连接 LinkE-HS，可使用下方原厂模式与升级功能。");
        }
        async void Mode(bool rv) {
            Enabled=false;
            try {await Task.Run(()=>Firmware.Mode(rv));Log(rv?"已识别原厂 RV":"已识别原厂 ARM");RefreshList();}
            catch(Exception ex){Log(ex.Message);}
            finally {Enabled=true;}
        }
        bool flashing;
        async void Detect() {
            Enabled=false;
            try {
                if(bus.Text=="WCH-SDI" && devices.Items.Count==0 && Firmware.Count(0x1a86,0x8010)==1) {
                    Log("原厂 RV  ·  SDI  读取 CH32H41x");
                    await Task.Run(()=>ChipDetector.DetectRv(s=>Invoke(new Action<string>(Log),s)));
                    return;
                }
                var p=Selected();
                string transport=bus.Text;
                Log(p+"  "+transport.ToUpperInvariant()+"  读取目标芯片 ID");
                await Task.Run(()=>ChipDetector.Detect(p,transport,s=>Invoke(new Action<string>(Log),s)));
            } catch(Exception ex) {if(!IsDisposed) Log(ex.Message);}
            finally {if(!IsDisposed) Enabled=true;}
        }
        async void Flash() {
            string kind=keys[images.SelectedIndex];
            if(Firmware.Count(0x4348,0x55e0)!=1) {
                Log("请先让待升级的那一只下载器进入 IAP。");
                return;
            }
            if(MessageBox.Show(this,"将写入当前唯一的 IAP 设备，目标板可能短暂断电。\n"+
                images.Text+"\n确认写入并校验？","升级应用固件",MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
            flashing=true;
            Enabled=false;
            try {
                await Task.Run(()=>LinkIap.Update(kind,s=>BeginInvoke(new Action<string>(Log),s)));
                Log("应用已校验，设备已退出 IAP。");
                await Task.Delay(1800);
                RefreshList();
            } catch(Exception ex) {Log(ex.Message);}
            finally {flashing=false;Enabled=true;}
        }
        public Switcher() {
            Text="LinkE-HS   |   下载器管理";
            Font=new Font("Microsoft YaHei UI",10);
            StartPosition=FormStartPosition.CenterScreen;
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;
            BackColor=Color.FromArgb(244,247,250);
            ForeColor=Color.FromArgb(29,51,75);
            ClientSize=new Size(722,668);
            LabelAt("探针 ID",22,20,72);
            Put(devices,95,21,226,30);
            devices.DropDownStyle=ComboBoxStyle.DropDownList;
            devices.SelectedIndexChanged+=delegate { if(devices.SelectedIndex>=0) Try(Read); };
            ButtonAt("刷新",327,17,66,RefreshList);
            Put(status,400,19,312,30).TextAlign=ContentAlignment.MiddleLeft;
            LabelAt("当前状态",22,70,92);
            Put(live,118,69,430,32,"未读取").TextAlign=ContentAlignment.MiddleLeft;
            live.ForeColor=Color.FromArgb(12,84,120);
            ButtonAt("重新读取",557,68,141,delegate { ShowCurrent(Selected().Read().Current); });
            Row(edit,118,"设置状态");
            ButtonAt("立即应用",557,116,141,delegate {var s=Selected().Apply(edit.Get());ShowCurrent(s.Current);Log("已应用设置，上电状态保持不变。");},true);
            Row(boot,166,"上电状态");
            ButtonAt("保存上电状态",557,164,141,delegate {var s=Selected().SaveDefaults(boot.Get());boot.Show(s.Defaults);ShowCurrent(s.Current);Log("已保存，下次探针上电生效。");});
            LabelAt("未勾选 RST 时释放引脚。切换电源前请核对目标板供电。",22,220,487);
            ButtonAt("脉冲复位 10 ms",512,217,186,delegate{ShowCurrent(Selected().Pulse().Current); Log("RST 脉冲完成，已释放。");});
            Put(new Label{BackColor=Color.FromArgb(202,214,226)},22,267,676,1);
            LabelAt("原厂模式",22,287,90);
            ButtonAt("切到 RV",118,285,121,()=>Mode(true));
            ButtonAt("切到 ARM",250,285,121,()=>Mode(false));
            ButtonAt("WCH-LinkUtility",384,285,181,Firmware.OpenUtility);
            ButtonAt("进入 IAP",575,285,123,delegate {Selected().EnterIap(); Log("已进入 WCH IAP。");RefreshList();});
            LabelAt("应用固件",22,341,90);
            Put(images,118,342,306,32);
            images.DropDownWidth=400;
            images.DropDownStyle=ComboBoxStyle.DropDownList;
            images.Items.AddRange(new[]{ImageLabel(),"WCH-LinkE  ·  原厂 RV / ARM","WCH-LinkE  ·  原厂高速 JTAG"});
            images.SelectedIndex=0;
            ButtonAt("直接写入",434,338,105,Flash,true);
            ButtonAt("原厂升级工具",548,338,150,delegate {
                string kind=keys[images.SelectedIndex];
                Firmware.OpenUpdater(kind);
                Log("已预置 "+Firmware.Image(kind)+"，请核对后点击 UPDATE FIRMWARE。");
            });
            LabelAt("自研版可点进入 IAP，原厂版按住 IAP 插入 USB。升级时仅保留一只 IAP 设备。",22,379,677);
            LabelAt("目标 MCU",22,424,92);
            Put(bus,118,424,245,32);
            bus.DropDownStyle=ComboBoxStyle.DropDownList;
            bus.Items.AddRange(new[]{"WCH-SDI","JTAG","ARM-SWD","RV-SWD"});
            bus.SelectedIndex=0;
            ButtonAt("读取并猜测",375,421,147,Detect,true);
            ButtonAt("查看 ID 对照表",534,421,164,delegate {
                using(var f=new Form{Text="Chip ID 对照表",Size=new Size(1060,570),StartPosition=FormStartPosition.CenterParent,Font=Font})
                using(var grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
                    RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                    AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,BackgroundColor=Color.White}) {
                    var top=new Panel{Dock=DockStyle.Top,Height=48};
                    var search=new TextBox{Left=139,Top=9,Width=340};
                    var count=new Label{Left=495,Top=12,Width=380};
                    top.Controls.AddRange(new Control[]{new Label{Left=10,Top=12,Text="搜索型号或 ID",Width=126},search,count});
                    foreach(string name in new[]{"接口","匹配值","掩码","候选型号","依据和限制","地址","验证"}) grid.Columns.Add(name,name);
                    grid.Columns[3].FillWeight=210; grid.Columns[4].FillWeight=175; grid.Columns[6].FillWeight=74;
                    grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
                    var rows=ChipDetector.Rows().ToArray();
                    Action filter=delegate {
                        grid.Rows.Clear();
                        foreach(var c in rows) if(c.Any(v=>v.IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)) grid.Rows.Add(c);
                        count.Text=grid.Rows.Count+" / "+rows.Length+" 条规则";
                    };
                    search.TextChanged+=delegate {filter();};
                    f.Controls.Add(grid); f.Controls.Add(top);
                    filter();
                    f.Shown+=delegate {search.Focus();};
                    f.ShowDialog(this);
                }
            });
            Put(log,22,471,676,175);
            log.Multiline=true;log.ReadOnly=true;log.ScrollBars=ScrollBars.Vertical;log.BackColor=Color.White;
            Shown+=delegate { Try(RefreshList); };
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {if(flashing) e.Cancel=true;};
        }
    }
}
