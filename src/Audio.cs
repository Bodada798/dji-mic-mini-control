using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

[ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMEnum{}
[ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEnum {
    void EnumAudioEndpoints(int f,uint m,out IntPtr c);
    void GetDefaultAudioEndpoint(int f,int r,out IDev d);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id,out IDev d);
}
[ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDev {
    void Activate(ref Guid iid,uint ctx, IntPtr p,[MarshalAs(UnmanagedType.IUnknown)] out object instance);
    void OpenPropertyStore(uint mode,out IntPtr p);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string s);
    void GetState(out uint s);
}
[ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IVol {
    void a();void b();void c();void d();
    void SetMasterVolumeLevelScalar(float v,ref Guid context);
    void f();void GetMasterVolumeLevelScalar(out float v);void h();void i();void j();void k();
    void SetMute(int mute,ref Guid context);
    void GetMute(out int m);
}
[ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAudio {
    void Initialize(int mode,uint flags,long duration,long periodicity,IntPtr fmt,IntPtr session);
    void Size();void Latency();void Padding();void Supported();void GetMixFormat(out IntPtr fmt);
    void Period();void Start();void Stop();void Reset();void SetHandle();
    void GetService(ref Guid guid,[MarshalAs(UnmanagedType.IUnknown)] out object instance);
}
[ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICapture {
    void GetBuffer(out IntPtr samples,out uint frames,out uint flags,IntPtr pos,IntPtr time);
    void ReleaseBuffer(uint frames);
    void GetNextPacketSize(out uint frames);
}
class Audio:IDisposable {
    IEnum devices=(IEnum)new MMEnum();
    IDev dev;
    IVol vol;
    IAudio client;
    ICapture capture;
    int stride,channels,bits,kind;
    string id;
    public string Endpoint {get{return Active?id:null;}}
    public bool ReadMute(){
        int m;vol.GetMute(out m);Muted=m!=0;return Muted;
    }
    public bool Active {get{return vol!=null;}}
    public bool Testing {get{return capture!=null;}}
    public bool Default,Muted;
    public int Volume;
    public string Status="正在检测";
    public void Refresh(){
        try{
            uint state;
            if(dev!=null){dev.GetState(out state);if(state!=1)Close();}
            if(dev==null){
                using(var root=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture")){
                    foreach(string name in root.GetSubKeyNames()){
                        using(var k=root.OpenSubKey(name+@"\Properties")){
                            string hw=k==null?null:k.GetValue("{80f111c3-b103-42e1-afb6-db7a6fa8be1f},0") as string;
                            if(hw==null || !hw.StartsWith(@"USB\VID_2CA3&PID_4011&",StringComparison.OrdinalIgnoreCase)||
                                !hw.EndsWith("&MI_01",StringComparison.OrdinalIgnoreCase))continue;
                        }
                        string path="{0.0.1.00000000}."+name;
                        IDev d=null;
                        try{
                            devices.GetDevice(path,out d);d.GetState(out state);
                            if(state!=1)continue;
                            if(dev!=null){Close();Status="请只连接一台接收器";return;}
                            dev=d;id=path;d=null;
                        }catch(COMException){}finally{Drop(d);}
                    }
                }
                if(dev==null){Status="未连接或未启用";return;}
                vol=(IVol)Activate(typeof(IVol));
            }
            IDev def=null; Default=false;
            try{
                string s;devices.GetDefaultAudioEndpoint(1,1,out def);def.GetId(out s);
                Default=String.Equals(s,id,StringComparison.OrdinalIgnoreCase);
            }catch(COMException){}finally{Drop(def);}
            float v;int m;vol.GetMasterVolumeLevelScalar(out v);vol.GetMute(out m);
            Muted=m!=0;Volume=(int)Math.Round(v*100);Status=Default?"默认输入":"已连接";
        }catch(Exception){Close();Status="录音设备不可用";}
    }
    object Activate(Type t){Guid g=t.GUID;object o;dev.Activate(ref g,23,IntPtr.Zero,out o);return o;}
    public void SetVolume(int v){Guid g=Guid.Empty;vol.SetMasterVolumeLevelScalar(v/100f,ref g);}
    public void SetMute(bool mute){Guid g=Guid.Empty;vol.SetMute(mute?1:0,ref g);}
    public void Start(){
        if(!Active||Testing)return;
        try{
            client=(IAudio)Activate(typeof(IAudio));IntPtr f;client.GetMixFormat(out f);
            try{
                kind=(ushort)Marshal.ReadInt16(f);channels=Marshal.ReadInt16(f,2);
                stride=Marshal.ReadInt16(f,12);bits=Marshal.ReadInt16(f,14);
                if(kind==65534)kind=Marshal.ReadInt16(f,24);
                if(!(kind==3&&bits==32 || kind==1&&(bits==16||bits==32)))throw new Exception("不支持当前采样格式");
                client.Initialize(0,0,3000000,0,f,IntPtr.Zero);
            }finally{Marshal.FreeCoTaskMem(f);}
            Guid g=typeof(ICapture).GUID;object o;client.GetService(ref g,out o);
            capture=(ICapture)o;client.Start();
        }catch{End();throw;}
    }
    public unsafe double ReadPeak(){
        double peak=0;
        if(capture==null)return 0;
        for(int i=0;i<36;i++){
            uint frames,flags;capture.GetNextPacketSize(out frames);if(frames==0)break;
            IntPtr data;capture.GetBuffer(out data,out frames,out flags,IntPtr.Zero,IntPtr.Zero);
            try{
                if((flags&2)!=0||data==IntPtr.Zero)continue;
                for(int j=0;j<frames;j++){
                    byte* p=(byte*)data+j*stride;
                    for(int c=0;c<channels;c++){
                        double v=kind==3?((float*)p)[c]:bits==16?((short*)p)[c]/32768.0:((int*)p)[c]/2147483648.0;
                        if(Math.Abs(v)>peak)peak=Math.Abs(v);
                    }
                }
            }finally{capture.ReleaseBuffer(frames);}
        }
        return Math.Min(1,peak);
    }
    static void Drop(object o){if(o!=null)Marshal.ReleaseComObject(o);}
    public void End(){
        if(client!=null)try{client.Stop();}catch(COMException){}
        Drop(capture);Drop(client);capture=null;client=null;
    }
    void Close(){End();Drop(vol);Drop(dev);vol=null;dev=null;}
    public void Dispose(){Close();Drop(devices);}
}