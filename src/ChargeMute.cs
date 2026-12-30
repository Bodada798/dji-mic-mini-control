using System;
using System.IO;

// This policy acts on the Windows capture endpoint, never on the TX firmware.
sealed class ChargeMute {
    static readonly string FileName=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MicMiniPanel","charge-mute.txt");
    public bool Enabled {get; private set;}
    public bool OwnsMute {get; private set;}
    public string Status {get; private set;}
    string endpoint;
    bool bypass,mutedDuringCharge;
    long resumeSince=-1;
    long retryAt;

    public ChargeMute(bool enabled){Enabled=enabled;Status=enabled?"等待 TX 状态":"已关闭";}
    public static ChargeMute Load(){
        try{return new ChargeMute(File.Exists(FileName)&&File.ReadAllText(FileName).Trim()=="1");}
        catch(IOException){return new ChargeMute(false);}
        catch(UnauthorizedAccessException){return new ChargeMute(false);}
    }
    public void Toggle(){
        Directory.CreateDirectory(Path.GetDirectoryName(FileName));
        File.WriteAllText(FileName,Enabled?"0":"1");
        Enable(!Enabled);
    }
    public void Enable(bool enabled){
        Enabled=enabled;bypass=mutedDuringCharge=false;retryAt=0;resumeSince=-1;
    }
    // null = unknown; neither RX charging nor an absent TX is a charging event.
    public static bool? AllCharging(Protocol s){
        if(!s.Ready(0)||s.Connected==0)return null;
        bool all=true;
        for(int n=1;n<=2;n++){
            if((s.Connected&(1<<(n-1)))==0)continue;
            if(!s.Ready(n))return null;
            all&=s.Units[n].Charging;
        }
        return all;
    }
    public void Manual(bool muted){
        if(Enabled&&!muted&&(OwnsMute||mutedDuringCharge))bypass=true;
        OwnsMute=false;
    }
    // read/write delegates access just one endpoint. Never unmute a pre-existing mute.
    public void Sync(bool? charging,string device,long now,Func<bool> read,Action<bool> write){
        if(endpoint!=device){
            endpoint=device;OwnsMute=false;bypass=mutedDuringCharge=false;resumeSince=-1;retryAt=0;
        }
        if(!Enabled&&!OwnsMute){Status="已关闭";return;}
        if(device==null){Status="等待 Windows 麦克风";return;}
        if(now<retryAt)return;
        try{
            if((OwnsMute||mutedDuringCharge)&&!read())Manual(false);
            if(!Enabled){Restore(read,write);Status="已关闭";return;}
            if(charging!=false)resumeSince=-1;
            if(!charging.HasValue){
                Status=OwnsMute?"保持静音 · 等待 TX 状态":"等待 TX 充电状态";return;
            }
            if(!charging.Value){
                // Debounce release: a single transient status must not open the microphone.
                if(OwnsMute||bypass){
                    if(resumeSince<0)resumeSince=now;
                    if(now-resumeSince<1250){Status=OwnsMute?"静音中 · 确认停止充电":"本次已手动取消";return;}
                    Restore(read,write);bypass=false;
                }
                mutedDuringCharge=false;Status="已开启 · 等待所有在线 TX 充电";return;
            }
            if(bypass){Status="本次充电已手动取消静音";return;}
            if(!OwnsMute&&!read()){
                write(true);
                if(!read())throw new InvalidOperationException();
                OwnsMute=true;
            }
            mutedDuringCharge=true;Status=OwnsMute?"TX 充电中 · 已自动静音":"TX 充电中 · 保留原有静音";
        }catch(Exception){
            Status="静音操作未确认，请检查 Windows 输入";retryAt=now+2500;
        }
    }
    void Restore(Func<bool> read,Action<bool> write){
        if(OwnsMute&&read()){
            write(false);
            if(read())throw new InvalidOperationException();
        }
        OwnsMute=false;
    }
}