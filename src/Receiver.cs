using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

sealed class MissingDriverException : Exception {
    public MissingDriverException():base("控制接口缺少驱动 · 代码 28"){}
}

sealed class Usb : IDisposable {
    const string Dev = @"USB\VID_2CA3&PID_4011&MI_06";
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_Status(out uint flags,out uint problem,uint node,uint reserved);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_ListW(ref Guid type,string id,[Out]char[] buffer,int size,int flags);
    [DllImport("kernel32",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr sa,uint disposition,uint flags,IntPtr template);
    [DllImport("winusb.dll",SetLastError=true)]
    static extern bool WinUsb_Initialize(SafeFileHandle file,out IntPtr handle);
    [DllImport("winusb.dll")]
    static extern bool WinUsb_Free(IntPtr handle);
    [DllImport("winusb.dll",SetLastError=true)]
    static extern bool WinUsb_SetPipePolicy(IntPtr h,byte pipe,uint policy,uint len,ref uint val);
    [DllImport("winusb.dll",SetLastError=true)]
    static extern bool WinUsb_ReadPipe(IntPtr h,byte pipe,[Out] byte[] buf,uint size,out uint len,IntPtr overlapped);
    [DllImport("winusb.dll",SetLastError=true)]
    static extern bool WinUsb_WritePipe(IntPtr h,byte pipe,byte[] buf,uint size,out uint len,IntPtr overlapped);
    SafeFileHandle file;
    IntPtr handle;
    public static string Find(){
        string id=null;
        using(var root=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+Dev)){
            if(root!=null)foreach(string suffix in root.GetSubKeyNames()){
                uint node,flags,err;
                string candidate=Dev+@"\"+suffix;
                if(CM_Locate_DevNodeW(out node,candidate,0)!=0)continue;
                if(id!=null)throw new Exception("请只连接一台接收器");
                if(CM_Get_DevNode_Status(out flags,out err,node,0)==0 && err!=0){
                    if(err==28)throw new MissingDriverException();
                    throw new Exception("控制接口错误 · 代码 "+err);
                }
                id=candidate;
            }
        }
        if(id==null)throw new Exception("未检测到 MI_06 控制接口");
        var guids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+id)){
            if(key==null||!String.Equals(key.GetValue("Service") as string,"WinUSB",StringComparison.OrdinalIgnoreCase))
                throw new Exception("MI_06 未使用 WinUSB");
            using(var sub=key.OpenSubKey("Device Parameters")){
                if(sub!=null)foreach(string name in new[]{"DeviceInterfaceGUIDs","DeviceInterfaceGUID"}){
                    object obj=sub.GetValue(name);
                    if(obj is string)guids.Add((string)obj);
                    if(obj is string[])guids.UnionWith((string[])obj);
                }
            }
        }
        // Some installers register an interface without DeviceInterfaceGUIDs.
        using(var classes=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceClasses")){
            if(classes!=null)guids.UnionWith(classes.GetSubKeyNames());
        }
        foreach(string key in guids) {
            Guid g;if(!Guid.TryParse(key,out g))continue;
            char[] b=new char[4096];
            if(CM_Get_Device_Interface_ListW(ref g,id,b,b.Length,0)!=0)continue;
            foreach(string path in new string(b).Split('\0'))
                if(path.StartsWith(@"\\?\"+id.Replace('\\','#')+"#",StringComparison.OrdinalIgnoreCase))return path;
        }
        throw new Exception("未找到 WinUSB 路径，请重新插拔");
    }
    public void Open(){
        file=CreateFileW(Find(),0xc0000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
        if(file.IsInvalid||!WinUsb_Initialize(file,out handle))throw new Win32Exception();
        uint timeout=220;
        foreach(byte pipe in new byte[]{6,134})
            if(!WinUsb_SetPipePolicy(handle,pipe,3,4,ref timeout))throw new Win32Exception();
    }
    public int Read(byte[] data){
        uint len;
        if(!WinUsb_ReadPipe(handle,134,data,(uint)data.Length,out len,IntPtr.Zero)){
            int err=Marshal.GetLastWin32Error();
            if(err==121||err==1460)return 0;
            throw new Win32Exception(err);
        }
        return (int)len;
    }
    public void Write(byte[] data){
        uint len;
        if(!WinUsb_WritePipe(handle,6,data,(uint)data.Length,out len,IntPtr.Zero))throw new Win32Exception();
        if(len!=data.Length)throw new Exception("USB 写入不完整");
    }
    public void Dispose(){
        if(handle!=IntPtr.Zero)WinUsb_Free(handle);
        if(file!=null)file.Dispose();
    }
}

class Receiver {
    public Protocol State=new Protocol();
    public string Status="正在检测控制接口…", Notice;
    public long NoticeUntil;
    public bool MissingDriver,AccessDenied;
    public void ConnectionError(Exception e){
        MissingDriver=e is MissingDriverException;
        var w=e as Win32Exception;
        AccessDenied=w!=null && (w.NativeErrorCode==5||w.NativeErrorCode==32);
        Status=AccessDenied?"控制接口被占用或无访问权限":e.Message;
    }
    public bool Busy {get{return job!=null;}}
    public volatile bool Stop;
    class Job { public int N,Value,Seq,Targets;public string Key; public long Start,Sent; }
    Job job;
    int sequence;
    public void Message(string s) { Notice=s; NoticeUntil=Protocol.Now+4500; }
    public void Set(int n,string key,int value) {
        lock(this){
            if(Busy||!State.Allowed(n,key,value)){Message("当前状态不允许更改");return;}
            job=new Job{N=n,Key=key,Value=value,Seq=(++sequence)&65535,Start=Protocol.Now,Targets=State.Connected};
            Message("正在等待设备确认…");
        }
    }
    void Process(Usb usb){
        var j=job;if(j==null)return;
        if(j.Sent==0){
            if(Protocol.Now-j.Start>1000 || j.Targets!=State.Connected || !State.Allowed(j.N,j.Key,j.Value)){
                Message("设备状态已变化，未发送指令");job=null;return;
            }
            State.Ack=-1;
            usb.Write(State.Build(j.Seq,j.N,j.Key,j.Value));j.Sent=Protocol.Now;return;
        }
        bool confirmed=true;
        for(int i=0;i<3;i++){
            if(Protocol.Broadcast(j.Key)?i==0||(j.Targets&(1<<(i-1)))==0:i!=j.N)continue;
            var u=State.Units[i];
            if(!State.Ready(i)||u.Updated<=j.Sent||u.Get(j.Key)!=j.Value)confirmed=false;
        }
        if(confirmed){Message("已从设备读回新设置");job=null;}
        else if(Protocol.Now-j.Sent>2500){
            Message(State.Ack==j.Seq?"指令已应答，未确认新状态":"未收到确认，请核对设备");job=null;
        }
    }
    public void Run(){
        byte[] buf=new byte[4096];
        while(!Stop){
            try{
                using(var usb=new Usb()){
                    usb.Open();
                    long started=Protocol.Now;
                    lock(this){MissingDriver=AccessDenied=false;Status="等待接收器上报…";}
                    while(!Stop){
                        int count=usb.Read(buf);
                        lock(this){
                            State.Feed(buf,count);
                            if(State.Ready(0))Status="硬件已连接";
                            else if(Protocol.Now-Math.Max(started,State.Units[0].Updated)>4000)
                                throw new Exception(State.Legacy?"暂不支持旧版固件协议":"未收到兼容的状态帧");
                            else Status="等待设备状态…";
                            Process(usb);
                        }
                    }
                }
            }catch(Exception e){
                lock(this){
                    ConnectionError(e);State=new Protocol();
                    if(Busy)Message("连接中断，设置未确认");
                    job=null;
                }
                Thread.Sleep(1600);
            }
        }
    }
}