#if TEST
using System;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows.Controls;
using System.Text;
using System.IO;

class Tests {
    static byte[] Hex(string hex){return Enumerable.Range(0,hex.Length/2).Select(i=>Convert.ToByte(hex.Substring(2*i,2),16)).ToArray();}
    static void Check(bool ok,string name){if(!ok)throw new Exception("failed: "+name);Console.WriteLine("pass: "+name);}
    static void Render(Window w,string path){
        var root=(FrameworkElement)w.Content;
        var size=new Size(w.Width-16,Math.Min(w.MaxHeight,w.Height)-40);
        root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
        bmp.Render(root);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
        using(var output=File.Create(path))encoder.Save(output);
    }
    public static void Dialog(Window w,string page){
        var root=(FrameworkElement)w.Content;
        root.Measure(new Size(w.Width-16,w.MaxHeight-40));
        w.Height=root.DesiredSize.Height+40;
        Render(w,"src/"+page+".png");
        w.Close();
    }
    static void ChargeTests(byte[] sample){
        var frame=(byte[])sample.Clone();
        var state=new Protocol();
        Action refresh=delegate{Protocol.Seal(frame);state.Feed(frame,frame.Length);};
        frame[21]|=16;
        frame[59]&=253;frame[91]&=253;refresh();
        Check(ChargeMute.AllCharging(state)==false,"RX charging alone does not mute TX");
        frame[59]|=2;refresh();
        Check(ChargeMute.AllCharging(state)==false,"TX2 still recording");
        frame[91]|=2;refresh();
        Check(ChargeMute.AllCharging(state)==true,"both transmitters charging");
        frame[44]=1;refresh();
        Check(ChargeMute.AllCharging(state)==true,"single TX1 charging");
        frame[44]=2;refresh();
        Check(ChargeMute.AllCharging(state)==true,"single TX2 charging");
        state.Units[2].Updated=0;
        Check(!ChargeMute.AllCharging(state).HasValue,"stale TX status");
        frame[44]=0;refresh();
        Check(!ChargeMute.AllCharging(state).HasValue,"no connected TX");
        var policy=new ChargeMute(false);
        bool muted=false;int writes=0;string dev="A";
        Action<bool?,long> sync=(charging,now)=>policy.Sync(charging,dev,now,()=>muted,x=>{muted=x;writes++;});
        sync(true,0);Check(!muted&&writes==0,"opt-in only");
        policy.Enable(true);sync(true,100);sync(true,200);
        Check(muted&&policy.OwnsMute&&writes==1,"auto mute once");
        sync(null,300);sync(false,500);sync(true,1500);
        Check(muted&&writes==1,"ignore missing or transient status");
        sync(false,2000);sync(false,3500);
        Check(!muted&&writes==2,"release only after confirmed unplug");
        muted=true;sync(true,4000);sync(false,4200);sync(false,6000);
        Check(muted&&!policy.OwnsMute&&writes==2,"preserve manual mute");
        muted=false;sync(true,7000);muted=false;sync(true,7500);sync(true,8000);
        Check(!muted&&!policy.OwnsMute&&writes==3,"manual unmute during charge");
        sync(false,9000);sync(false,10600);sync(true,12000);
        Check(muted&&policy.OwnsMute,"re-arm on new charge");
        policy.Enable(false);sync(true,12100);
        Check(!muted&&writes==5,"switch off restores owned mute");
        policy.Enable(true);sync(true,13000);dev="B";sync(false,14000);sync(false,16000);
        Check(muted&&!policy.OwnsMute&&writes==6,"never unmute another device");
    }
    [STAThread] static void Main(){
        var app=new Application();
        var panel=new PanelApp();var s=panel.Rx.State;
        var guide=(Button)panel.MainWindow.FindName("Guide");
        panel.Rx.ConnectionError(new MissingDriverException());panel.Update();
        Check(guide.Visibility==Visibility.Visible,"code 28 shows setup");
        foreach(int code in new[]{5,32}){
            panel.Rx.ConnectionError(new System.ComponentModel.Win32Exception(code));panel.Update();
            Check(guide.Visibility==Visibility.Collapsed&&panel.Rx.AccessDenied,"no setup on access error "+code);
        }
        Render(panel.MainWindow,"src/offline.png");
        panel.Rx.AccessDenied=false;
        Check(!s.Allowed(0,"stereo",1),"no blind writes");
        byte[] frame=Hex("557604a65a020000005b03036600030000000020a03500000000000000000000000000000000000000000000030000001e00000002010000001a982504210078000000000000000000000000000000000000000002020000001a9825042100780000000000000000000000000000000000000000dda0");
        ChargeTests(frame);
        var bad=(byte[])frame.Clone();bad[48]^=16;s.Feed(bad,bad.Length);
        Check(!s.Ready(0),"reject damaged frame");
        s.Feed(frame,45);s.Feed(frame.Skip(45).ToArray(),frame.Length-45);
        Check(s.Ready(0)&&s.Ready(1)&&s.Ready(2)&&s.Units[0].Get("stereo")==1&&s.Units[0].Get("clip")==1,"two-transmitter status");
        Check(!s.Allowed(0,"safe",1)&&!s.Allowed(1,"tone",2),"stereo safety and model guard");
        var record=new byte[36];record[0]=85;record[1]=36;record[2]=4;record[9]=91;record[10]=3;record[11]=3;
        record[14]=6;record[15]=1;record[19]=14;Encoding.ASCII.GetBytes("DJI Mic Mini 2").CopyTo(record,20);
        Protocol.Seal(record);s.Feed(record,36);
        byte[] levels=Hex("551e048a5a020000005b03030e000501000000010f050200000001156760");s.Feed(levels,levels.Length);
        Check(s.Units[1].Level==15&&s.Units[2].Level==21,"TX levels");
        var meter=new Unit();
        meter.AcceptLevel(70,1000);meter.AcceptLevel(20,1500);
        Check(meter.PeakAt(1900)==70,"peak held for 900 ms");
        meter.AcceptLevel(10,2000);
        Check(meter.PeakAt(2300)==56,"time-based peak decay");
        meter.AcceptLevel(80,2400);meter.AcceptLevel(8,2500);
        Check(meter.PeakAt(2600)==80,"higher peak wins");
        Check(!meter.HasLevel(3200)&&meter.PeakAt(3200)==0,"stale meter clears");
        meter.AcceptLevel(7,3350);
        Check(meter.PeakAt(3350)==7,"no old peak after gap");
        var lower=(byte[])levels.Clone();
        lower[20]=8;lower[27]=25;Protocol.Seal(lower);s.Feed(lower,lower.Length);
        Check(s.Units[1].Level==8&&s.Units[1].PeakAt(Protocol.Now)==15&&
              s.Units[2].PeakAt(Protocol.Now)==25,"separate TX peaks across frames");
        byte[] tx=s.Build(1,1,"tone",2);
        Check(tx[12]==1&&tx[16]==41&&tx[19]==2,"targeted tone");
        Check(s.Build(4,1,"led",0)[19]==2&&s.Build(4,1,"led",0)[12]==255,"broadcast LED");
        Check(s.Build(4,2,"noise",0)[12]==2,"TX2 only");
        byte[] known=Hex("551604fc025a40b6405b0102ffff000037000100dde2");
        var sealedFrame=(byte[])known.Clone();Protocol.Seal(sealedFrame);
        Check(known.SequenceEqual(sealedFrame),"known command checksums");
        // Demo data for the README. Never read hardware identifiers or user preferences.
        s.Units[1].AcceptLevel(65,Protocol.Now);
        s.Units[1].AcceptLevel(47,Protocol.Now);
        panel.Rx.Status="硬件已连接";panel.Update();
        ((TextBlock)panel.MainWindow.FindName("AudioState")).Text="●  演示数据";
        ((TextBlock)panel.MainWindow.FindName("VolumeValue")).Text="80%";
        ((Slider)panel.MainWindow.FindName("Volume")).Value=80;
        ((TextBlock)panel.MainWindow.FindName("Db")).Text="—";
        Render(panel.MainWindow,"src/fixture.png");
        frame[44]=2;frame[21]&=251;frame[48]|=64;Protocol.Seal(frame);s.Feed(frame,frame.Length);
        Check(s.Units[1].PeakAt(Protocol.Now)==0,"disconnect resets TX peak");
        Check(!s.Ready(1)&&s.Ready(2)&&!s.Allowed(0,"stereo",1),"disconnect, safety guard");
        foreach(string page in new[]{"tone","rx","tx","about","help"})try{panel.Show(page);}catch(Exception e){Console.WriteLine(page+" "+e.Message+" "+e.StackTrace);Environment.Exit(1);}
        Check(true,"settings dialogs");
        panel.MainWindow.Close();app.Shutdown();
    }
}
#endif