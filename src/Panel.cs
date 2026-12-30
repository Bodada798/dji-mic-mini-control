using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Shapes;

class PanelApp {
    public Window MainWindow;
    public Receiver Rx=new Receiver();
    public Audio Input=new Audio();
#if TEST
    readonly ChargeMute charge=new ChargeMute(false);
#else
    readonly ChargeMute charge=ChargeMute.Load();
#endif
    DispatcherTimer timer=new DispatcherTimer();
    int slot=1;
    int tick;
    bool refreshing,manual;
    double peak;
    long testEnd;
    List<Action> updates=new List<Action>();
    const string Dim="#A5A8B1",Green="#73E1A0",Gold="#FFD044",White="#F2F3F4",Gray="#292B30";
    string[] tones={"常规","饱满","明亮"};
    static readonly Dictionary<string,Brush> colors=new Dictionary<string,Brush>();
    static Brush Color(string s){
        Brush brush;
        if(!colors.TryGetValue(s,out brush)){
            brush=(Brush)new BrushConverter().ConvertFromString(s);
            brush.Freeze();colors.Add(s,brush);
        }
        return brush;
    }
    T Find<T>(string name)where T:FrameworkElement{return (T)MainWindow.FindName(name);}
    static TextBlock Text(string s,double size=14,string color=White,bool bold=false){
        return new TextBlock{Text=s,FontSize=size,Foreground=Color(color),VerticalAlignment=VerticalAlignment.Center,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap};
    }
    static Button Btn(string label,Action click){
        var b=new Button{Content=label,VerticalAlignment=VerticalAlignment.Center};
        b.Click+=delegate{click();};return b;
    }
    static void Row(StackPanel parent,string label,string detail,FrameworkElement control,int margin=18){
        var d=new DockPanel{Margin=new Thickness(0,margin,0,0)};
        DockPanel.SetDock(control,Dock.Right);d.Children.Add(control);
        d.Children.Add(Text(label,15));parent.Children.Add(d);
        if(detail!=null){
            var t=Text(detail,12,Dim);t.Margin=new Thickness(0,4,0,0);parent.Children.Add(t);
        }
    }
    static void Line(StackPanel p){
        p.Children.Add(new Border{Height=1,Background=Color("#2B2C30"),Margin=new Thickness(0,17,0,0)});
    }
    void Title(StackPanel p,bool tx){
        var more=Btn("更多  ›",()=>Show(tx?"tx":"rx"));
        more.Background=Brushes.Transparent;more.Foreground=Color(Dim);more.Padding=new Thickness(10,0,0,0);
        Row(p,tx?"TX  发射器":"RX  接收器",null,more,0);
        var title=Text("",17,White,true);var batt=Text("",12,Dim);
        var r=new DockPanel{Margin=new Thickness(0,8,0,0)};
        DockPanel.SetDock(batt,Dock.Right);r.Children.Add(batt);r.Children.Add(title);p.Children.Add(r);
        updates.Add(delegate{
            var s=Rx.State;int n=tx?slot:0;var u=s.Units[n];
            title.Text=u.Name(tx?"DJI Mic Mini 2":"DJI Mic Mini");
            batt.Text=s.Ready(n)?Battery(u):(tx&&s.Ready(0)?"未连接":"待读取");
            batt.Foreground=Color(!s.Ready(n)?Dim:u.Battery>=6?Gold:Green);
        });
        Line(p);
    }
    static string Battery(Unit u){
        return (u.Charging?"充电中  ":"")+(u.Battery==0?"电量未知":"电量 "+(7-u.Battery)+"/6");
    }
    void Change(int n,string key,int value){
        int mask;
        lock(Rx){
            if(!Rx.State.Allowed(n,key,value)||Rx.Busy)return;
            mask=Rx.State.Connected;
        }
        string warning=key=="speaker"?"修改免插拔外放会重启接收器，中断当前收音。是否继续？":
            Protocol.Broadcast(key)&&mask==3?"此选项会同时更改两个发射器。是否继续？":null;
        if(warning!=null&&MessageBox.Show(dialog??MainWindow,warning,"确认硬件设置",MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        lock(Rx){
            if(mask!=Rx.State.Connected){Rx.Message("连接已变化，请重试");return;}
            Rx.Set(n,key,value);
        }
        Update();
    }
    void Switch(StackPanel host,string label,string detail,string key,List<Action> list,int fixedSlot=-1){
        Func<int> which=()=>Protocol.IsRx(key)?0:fixedSlot<0?slot:fixedSlot;
        var knob=new Ellipse{Width=18,Height=18,Fill=Brushes.White,Margin=new Thickness(3)};
        var track=new Border{Width=46,Height=24,CornerRadius=new CornerRadius(12),Child=knob};
        var b=Btn("",delegate{
            int n=which();Change(n,key,1-Rx.State.Units[n].Get(key));
        });
        b.Background=Brushes.Transparent;b.Content=track;b.Padding=new Thickness(0);b.MinHeight=26;
        System.Windows.Automation.AutomationProperties.SetName(b,label);
        Row(host,label,detail,b);
        list.Add(delegate{
            int n=which(),v=Rx.State.Units[n].Get(key);
            b.IsEnabled=!Rx.Busy&&Rx.State.Allowed(n,key,1-v);
            b.ToolTip=!Rx.State.Ready(n)?"等待设备上报":v==1?"开启":"关闭";
            knob.HorizontalAlignment=v<0?HorizontalAlignment.Center:v==1?HorizontalAlignment.Right:HorizontalAlignment.Left;
            knob.Fill=Color(v<0?"#93959A":White);
            track.Background=Color(v==1?"#69B96F":"#44464B");
        });
    }
    StackPanel Options(string key,string[] names,bool nc){
        var p=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        for(int i=0;i<names.Length;i++){
            int v=i;
            var b=Btn(names[i],()=>Change(nc?slot:0,key,v));
            b.Padding=new Thickness(13,7,13,7);b.Margin=new Thickness(4,0,0,0);b.MinWidth=75;
            p.Children.Add(b);
            updates.Add(delegate{
                int n=nc?slot:0;int selected=Rx.State.Units[n].Get(key);
                bool active=Rx.State.Ready(n)&&selected==v;
                b.Background=Color(active?nc?Gold:White:Gray);b.Foreground=Color(active?"#15161A":White);
                b.IsEnabled=!Rx.Busy&&Rx.State.Allowed(n,key,v);
                b.ToolTip=key=="stereo"&&Rx.State.Units[0].Get("safe")==1?"请先关闭安全音轨":null;
            });
        }
        return p;
    }
    Action drawTxMeter;
    void Cards(){
        var left=Find<StackPanel>("Rx");Title(left,false);
        Row(left,"声道设置",null,Options("stereo",new[]{"单声道","立体声"},false));
        Switch(left,"安全音轨","仅单声道可用。开启后，第二轨以 −6 dB 备份。","safe",updates);
        Switch(left,"降噪","对当前选择的发射器生效。","noise",updates);
        var nc=Options("strong",new[]{"弱降噪","强降噪"},true);
        nc.Margin=new Thickness(0,14,0,2);left.Children.Add(nc);
        var right=Find<StackPanel>("Tx");Title(right,true);
        var choose=new StackPanel{Orientation=Orientation.Horizontal};
        for(int i=1;i<=2;i++){
            int n=i;
            var b=Btn("TX"+n,()=>{manual=true;slot=n;Update();});
            b.Margin=new Thickness(4,0,0,0);choose.Children.Add(b);
            updates.Add(delegate{
                b.Background=Color(n==slot?White:Gray);b.Foreground=Color(n==slot?"#15161A":White);
            });
        }
        Row(right,"选择发射器",null,choose);
        var label=Text("—",13,Dim);
        Row(right,"实时电平",null,label,20);
        var bar=new Grid{Height=10,Margin=new Thickness(0,10,0,2),ClipToBounds=true,
            ToolTip="绿条是当前电平，细线是近期峰值（保持 0.9 秒）。仅供观察，不是降噪阈值。"};
        var fill=new Border{HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(5),Background=Color("#11D981")};
        var mark=new Border{Width=2,HorizontalAlignment=HorizontalAlignment.Left,Background=Color("#77FFC0"),
            SnapsToDevicePixels=true,Visibility=Visibility.Hidden};
        bar.Children.Add(new Border{CornerRadius=new CornerRadius(5),Background=Color("#3B3D42")});
        bar.Children.Add(fill);bar.Children.Add(mark);right.Children.Add(bar);
        drawTxMeter=delegate{
            var state=Rx.State;var tx=state.Units[slot];long now=Protocol.Now;
            bool live=state.Ready(slot)&&tx.HasLevel(now);
            double held=live?tx.PeakAt(now):0,width=bar.ActualWidth;
            label.Text=live?"TX"+slot+"   ·   "+tx.Level+"    峰值 "+Math.Round(held):"—";
            fill.Width=live?Math.Min(1.0,tx.Level/100.0)*width:0;
            mark.Visibility=held>0&&width>=mark.Width?Visibility.Visible:Visibility.Hidden;
            double x=Math.Min(width-mark.Width,width*held/100.0-mark.Width/2);
            mark.Margin=new Thickness(Math.Max(0,x),0,0,0);
        };
        updates.Add(drawTxMeter);
        var tone=Btn("查看预设  ›",()=>Show("tone"));
        Row(right,"音色预设","通过频率响应调整人声的厚度与清晰度。",tone,26);
        var gain=Text("",12,Dim);gain.Margin=new Thickness(0,16,0,0);right.Children.Add(gain);
        updates.Add(delegate{
            var s=Rx.State;Unit u=s.Units[slot];
            int preset=u.Get("tone");
            tone.Content=s.Ready(slot)&&preset>=0?tones[preset]+"  ›":"查看预设  ›";
            gain.Text=s.Ready(0)?"RX  增益旋钮     "+s.Units[0].Gain+" dB":"硬件电平与音色需要 USB 控制接口";
        });
    }
    void UpdateCharging(){
        bool? charging;
        lock(Rx)charging=ChargeMute.AllCharging(Rx.State);
        charge.Sync(charging,Input.Endpoint,Protocol.Now,Input.ReadMute,Input.SetMute);
    }
    void ChargeOption(StackPanel box){
        var knob=new Ellipse{Width=18,Height=18,Fill=Brushes.White,Margin=new Thickness(3)};
        var track=new Border{Width=46,Height=24,CornerRadius=new CornerRadius(12),Child=knob};
        var button=Btn("",delegate{
            try{charge.Toggle();}
            catch(Exception e){MessageBox.Show(dialog,"保存设置失败："+e.Message);return;}
            Input.Refresh();UpdateCharging();Update();
        });
        button.Background=Brushes.Transparent;button.Padding=new Thickness(0);
        button.MinHeight=26;button.Content=track;
        System.Windows.Automation.AutomationProperties.SetName(button,"TX 充电时自动静音");
        Row(box,"TX 充电时自动静音","所有在线 TX 都在充电时静音电脑输入，停止充电后恢复。仅在面板运行时生效，不关闭发射器，也不保证加快充电。",button,10);
        var info=Text("",12,Dim);info.Margin=new Thickness(0,7,0,0);box.Children.Add(info);
        pop.Add(delegate{
            knob.HorizontalAlignment=charge.Enabled?HorizontalAlignment.Right:HorizontalAlignment.Left;
            track.Background=Color(charge.Enabled?"#69B96F":"#44464B");
            button.ToolTip=charge.Enabled?"点击关闭":"点击开启";
            info.Text=charge.Status;info.Foreground=Color(charge.Enabled?Green:Dim);
        });
    }
    Window dialog;
    List<Action> pop=new List<Action>();
    public void Show(string page){
        int n=slot;bool light=page=="tone";
        var w=new Window{Owner=MainWindow.IsVisible?MainWindow:null,Title=page=="help"?"连接指南":page=="about"?"关于设备":
            light?"音色预设":page=="tx"?"TX"+n+"  ·  更多设置":"RX  ·  更多设置",
            Width=500,SizeToContent=SizeToContent.Height,MaxHeight=Math.Min(760,SystemParameters.WorkArea.Height-30),
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
            Background=Color(light?"#EEEEF0":"#15161A"),Foreground=Color(White),
            FontFamily=MainWindow.FontFamily,ShowInTaskbar=false,Resources=MainWindow.Resources};
        dialog=w;
        var box=new StackPanel{Margin=new Thickness(26,20,26,26)};
        w.Content=new ScrollViewer{Content=box,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        w.PreviewKeyDown+=(sender,e)=>{if(e.Key==Key.Escape)w.Close();};
        box.Children.Add(Text(w.Title,21,light?"#15161A":White,true));
        if(page=="help"){
            Note(box,"已显示硬件连接时无需再装驱动。只有控制接口提示代码 28 时才需以下操作。",White);
            Note(box,"1   先关闭录音、会议等应用，只保留一台 DJI 接收器。若不需要调参，可直接关闭本窗口。");
            var site=Btn("打开 Zadig 官网  ↗",()=>Open("https://zadig.akeo.ie/"));
            site.Margin=new Thickness(0,14,0,0);site.HorizontalAlignment=HorizontalAlignment.Left;box.Children.Add(site);
            Note(box,"2   在 Zadig 选择 Options → List All Devices。只选 Wireless Mic Rx (Interface 6)，核对 USB ID 和接口编号。");
            Note(box,@"USB\VID_2CA3&PID_4011&MI_06",Gold);
            Note(box,"不要替换 MI_00（HID）、MI_01（音频）或整个 USB 复合设备。若没有完全匹配的接口，或已有其他驱动，请停止操作。",Gold);
            Note(box,"3   确认接口 6 当前无驱动后，选择 WinUSB → Install Driver。需要管理员权限。完成后重新插拔接收器，本程序自动重连。");
            Note(box,"如需撤销，在设备管理器核实硬件 ID 后，仅卸载 MI_06 设备实例再重新插拔。不要删除 Windows 自带驱动包。");
            Note(box,"绿色连接状态表示已经收到硬件状态帧。若已安装仍无法连接，请关闭其他调参工具再重试。");
        }else if(page=="about"){
            for(int i=0;i<=2;i++){
                int j=i;
                Note(box,j==0?"RX":"TX"+j,Green);
                foreach(string k in new[]{"设备名称","设备 SN","固件版本"}){
                    string key=k;var value=Text("—",14,Dim);
                    Row(box,k,null,value,10);
                    pop.Add(delegate{
                        Unit u=Rx.State.Units[j];
                        value.Text=Rx.State.Ready(j)?(key=="设备名称"?u.Name("—"):key=="设备 SN"?u.Serial:u.Firmware)??"—":"—";
                    });
                }
                if(i!=2)Line(box);
            }
            Note(box,"未上报的字段显示为 —。若连接后名称或序列号为空，可保持程序开启，重新插拔接收器。");
        }else if(light){
            Note(box,"TX"+n+"   /   仅在识别到 Mic Mini 2 后可设置。","#64666E");
            string[] desc={"声音通透纯净，较为均衡。","强化低音，让声音扎实而不沉闷。","强化高音，让声音清晰通透而不刺耳。"};
            for(int i=0;i<3;i++){
                int v=i;
                var col=new StackPanel{Width=375};
                var t=Text("",16,"#141518",true);col.Children.Add(t);Note(col,desc[i],"#484A50");
                var b=Btn("",()=>{Change(n,"tone",v);w.Close();});b.Content=col;
                b.Background=Brushes.White;b.Padding=new Thickness(16);b.Margin=new Thickness(0,12,0,0);box.Children.Add(b);
                pop.Add(delegate{
                    bool selected=Rx.State.Ready(n)&&Rx.State.Units[n].Get("tone")==v;
                    t.Text=(selected?"●   ":"○   ")+tones[v];t.Foreground=Color(selected?"#1766D9":"#141518");
                    b.IsEnabled=!Rx.Busy&&Rx.State.Allowed(n,"tone",v);
                });
            }
        }else if(page=="rx"){
            Switch(box,"超时自动关机","接收器未连接且 15 分钟无操作时自动关闭。","rxOff",pop);
            Switch(box,"RX 跟随相机开关机","使用相机连接时，接收器跟随相机电源。","camera",pop);
            Switch(box,"免插拔外放","连接手机时使用手机扬声器。修改会重启接收器。","speaker",pop);
        }else{
            Note(box,"本机自动化  ·  Windows",Green);
            ChargeOption(box);Line(box);
            Note(box,"音频设置",Green);
            Switch(box,"低切","过滤多余的低频噪音。","low",pop,n);
            Switch(box,"自动防爆音","由接收器限制音量上限，避免爆音。","clip",pop);
            Line(box);Note(box,"按键与指示灯",Green);
            Switch(box,"按键降噪生效","允许使用 TX 电源键切换降噪。","button",pop,n);
            Switch(box,"启用设备指示灯","使用发射器的指示灯显示设备状态。","led",pop,n);
            Line(box);Note(box,"通用",Green);
            Switch(box,"超时自动关机","发射器未连接且未录制，15 分钟无操作时自动关闭。","txOff",pop,n);
            Note(box,"低切、按键、指示灯和超时设置对所有在线 TX 生效。防爆音由 RX 控制。");
        }
        if(page=="rx"||page=="tx"){
            var status=Text("",12,Gold);status.Margin=new Thickness(0,20,0,0);box.Children.Add(status);
            pop.Add(()=>status.Text=Protocol.Now<Rx.NoticeUntil?Rx.Notice:Rx.Status);
        }
        Update();
#if TEST
        Tests.Dialog(w,page);
#else
        w.ShowDialog();
#endif
        pop.Clear();dialog=null;
    }
    static void Note(StackPanel box,string s,string color=Dim){
        var t=Text(s,13,color);t.LineHeight=21;t.Margin=new Thickness(0,13,0,0);box.Children.Add(t);
    }
    void Open(string path){try{Process.Start(path);}catch(Exception ex){MessageBox.Show(ex.Message);}}
    public void Update(){
        lock(Rx){
            bool ready=Rx.State.Ready(0);
            if(!manual&&ready&&Rx.State.Connected==2)slot=2;
            if(!manual&&ready&&(Rx.State.Connected&1)!=0)slot=1;
            MainWindow.Title="Mic Mini 2  /  无线麦克风  ·  "+Rx.Status;
            Find<TextBlock>("Link").Text="硬件调参   /   "+Rx.Status;
            Find<TextBlock>("Hint").Text=Protocol.Now<Rx.NoticeUntil?Rx.Notice:
                ready?(Rx.State.Connected==0?"请开启发射器并确认配对":"更改将直接写入硬件，开关以设备回读为准。"):
                Rx.AccessDenied?"请关闭其他调参或诊断工具。程序会自动重连，无需重新安装驱动。":
                "控制接口未就绪，硬件设置只读。Windows 音频控制不依赖此接口。";
            Find<Ellipse>("Led").Fill=Color(ready?Green:Gold);
            Find<Button>("Guide").Visibility=!ready&&Rx.MissingDriver?Visibility.Visible:Visibility.Collapsed;
            foreach(var a in updates)a();
            foreach(var a in pop)a();
        }
        refreshing=true;
        try{
            var slider=Find<Slider>("Volume");
            slider.IsEnabled=Find<Button>("Mute").IsEnabled=Find<Button>("Test").IsEnabled=Input.Active;
            if(!slider.IsMouseCaptureWithin)slider.Value=Input.Active?Input.Volume:0;
            Find<TextBlock>("VolumeValue").Text=Input.Active?Input.Volume+"%":"—";
            Find<Button>("Mute").Content=Input.Active&&Input.Muted?"取消静音":"静音";
            Find<Button>("Test").Content=Input.Testing?"停止测试":"测试收音";
            var hint=Find<TextBlock>("InputHint");
            hint.Text=charge.Enabled||charge.OwnsMute?"Windows 输入  ·  "+charge.Status:"Windows 输入  ·  电平测试不保存录音";
            hint.Foreground=Color(charge.OwnsMute?Gold:Dim);
            Find<TextBlock>("AudioState").Text="●  "+(Input.Active&&Input.Muted?"已静音":Input.Status);
            Find<TextBlock>("AudioState").Foreground=Color(Input.Active?Green:Dim);
            Find<Border>("AudioPill").Background=Color(Input.Active?"#10271B":Gray);
        }finally{refreshing=false;}
    }
    void AudioAction(Action act){
        try{act();}
        catch(Exception e){Input.End();lock(Rx)Rx.Message("音频操作失败："+e.Message);}
        Input.Refresh();Update();
    }
    void Tick(){
        if(++tick%18==0)Input.Refresh();
        if(Input.Testing&&Protocol.Now>=testEnd)Input.End();
        if(Input.Testing){
            try{peak=Math.Max(Input.ReadPeak(),peak*0.78);}
            catch(Exception){Input.End();lock(Rx)Rx.Message("录音中断，请检查设备或系统权限");}
        }
        if(!Input.Testing)peak=0;
        double db=20*Math.Log10(Math.Max(peak,0.001));
        Find<Border>("Meter").Width=Find<Border>("MeterBg").ActualWidth*(60+db)/60;
        Find<TextBlock>("Db").Text=Input.Testing?(peak<.001?"<−60 dB":db.ToString("0.0")+" dB"):"—";
        if(tick%3==0){UpdateCharging();Update();}
        else lock(Rx)drawTxMeter();
    }
    public PanelApp(){
        var asm=Assembly.GetExecutingAssembly();
        MainWindow=(Window)XamlReader.Load(asm.GetManifestResourceStream("ui"));
        var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;
        img.StreamSource=asm.GetManifestResourceStream("photo");img.EndInit();
        Find<Image>("Devices").Source=img;
        MainWindow.MaxHeight=SystemParameters.WorkArea.Height;
        Cards();
        Find<Button>("Help").Click+=delegate{Show("help");};
        Find<Button>("About").Click+=delegate{Show("about");};
        Find<Button>("Guide").Click+=delegate{Show("help");};
        Find<Button>("Sound").Click+=delegate{Open("ms-settings:sound");};
        Find<Button>("Mute").Click+=delegate{
            AudioAction(delegate{
                bool mute=!Input.ReadMute();Input.SetMute(mute);
                if(Input.ReadMute()==mute)charge.Manual(mute);
            });
            UpdateCharging();Update();
        };
        Find<Button>("Test").Click+=delegate{AudioAction(delegate{
            if(Input.Testing)Input.End();else{Input.Start();testEnd=Protocol.Now+30000;}
        });};
        var slider=Find<Slider>("Volume");
        slider.ValueChanged+=delegate{
            if(!refreshing&&Input.Active){
                try{
                    Input.SetVolume((int)slider.Value);Input.Volume=(int)slider.Value;
                    Find<TextBlock>("VolumeValue").Text=Input.Volume+"%";
                }catch{Input.Refresh();lock(Rx)Rx.Message("无法设置系统音量");}
            }
        };
        MainWindow.Closed+=delegate{timer.Stop();Rx.Stop=true;Input.Dispose();};
        timer.Interval=TimeSpan.FromMilliseconds(55);
        timer.Tick+=delegate{Tick();};
#if !TEST
        Input.Refresh();
#endif
        Update();
    }
#if !TEST
    [STAThread] static void Main(){
        try{
            // A single WinUSB session per desktop. Signal the first copy before opening any devices.
            bool first;
            using(var activate=new EventWaitHandle(false,EventResetMode.AutoReset,
                    @"Local\MicMini.2CA3.4011.Activate",out first)){
                if(!first){activate.Set();return;}
                var app=new Application();var panel=new PanelApp();
                panel.timer.Tick+=delegate{
                    if(!activate.WaitOne(0))return;
                    Window w=panel.dialog??panel.MainWindow;
                    if(panel.MainWindow.WindowState==WindowState.Minimized)
                        panel.MainWindow.WindowState=WindowState.Normal;
                    w.Activate();
                };
                new Thread(panel.Rx.Run){IsBackground=true}.Start();
                panel.timer.Start();app.Run(panel.MainWindow);
            }
        }catch(Exception ex){MessageBox.Show(ex.ToString(),"Mic Mini 2");}
    }
#endif
}