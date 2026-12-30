using System;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;

// DJI Mic Mini, protocol v2. Community protocol references in README.md.
class Unit {
    public string Model, Suffix, Serial, Firmware;
    public long Updated, LevelTime;
    public int Battery, Level, Gain;
    public bool Charging;
    // Hold the peak of the RX-reported level samples, including samples between UI ticks.
    const int StaleMs=700, HoldMs=900;
    const double FallPerSecond=35;
    int peakLevel;
    long peakTime;
    public bool HasLevel(long now){return LevelTime>0 && now-LevelTime<StaleMs;}
    public double PeakAt(long now){
        if(!HasLevel(now))return 0;
        return Math.Max(Level,peakLevel-Math.Max(0,now-peakTime-HoldMs)*FallPerSecond/1000.0);
    }
    public void AcceptLevel(int level,long now){
        if(level>=PeakAt(now)){peakLevel=level;peakTime=now;}
        Level=level;LevelTime=now;
    }
    public Dictionary<string,int> Values = new Dictionary<string,int>();
    public int Get(string key) { int v; return Values.TryGetValue(key,out v)?v:-1; }
    public void Flag(string key,int bits,int mask) { Values[key]=(bits&mask)==0?0:1; }
    public string Name(string fallback) {
        return (Model??fallback)+(String.IsNullOrEmpty(Suffix)?"":" - "+Suffix);
    }
}
class Protocol {
    public static long Now {get {return Stopwatch.GetTimestamp()*1000/Stopwatch.Frequency;}}
    public Unit[] Units={new Unit(),new Unit(),new Unit()};
    public int Connected;
    public int Ack=-1;
    public bool Legacy;
    public bool Ready(int n) {
        return Units[n].Updated!=0 && Now-Units[n].Updated<1800
            && (n==0 || (Connected & (1<<(n-1)))!=0 && Ready(0));
    }
    public static readonly Dictionary<string,int> Commands=new Dictionary<string,int> {
        {"stereo",8},{"safe",0x21},{"camera",0x20},{"rxOff",16},{"speaker",0x23},{"clip",30},
        {"noise",0x38},{"strong",0x37},{"button",15},{"low",3},{"led",10},{"txOff",16},{"tone",0x29}
    };
    public static bool Broadcast(string key) {
        return key=="low"||key=="button"||key=="led"||key=="txOff";
    }
    public static bool IsRx(string k) {
        return k=="stereo"||k=="safe"||k=="camera"||k=="rxOff"||k=="speaker"||k=="clip";
    }
    public bool Allowed(int n,string key,int v) {
        if(!Commands.ContainsKey(key)||n<0||n>2||IsRx(key)!=(n==0)||!Ready(n)
            ||v<0||v>(key=="tone"?2:1)||Units[n].Get(key)<0)return false;
        if(key=="safe" && Units[0].Get("stereo")!=0)return false;
        if(key=="stereo" && v==1 && Units[0].Get("safe")!=0)return false;
        if(key=="strong" && Units[n].Get("noise")!=1)return false;
        if(key=="tone" && Units[n].Model!="DJI Mic Mini 2")return false;
        return true;
    }
    public byte[] Build(int seq,int n,string key,int v) {
        if(!Allowed(n,key,v))throw new InvalidOperationException("设备状态有变化，请刷新后重试");
        int dest=Broadcast(key)?65535:n;
        int val=key=="led"?2-2*v:key=="stereo"?2*v:v;
        byte[] f={85,22,4,252,2,90,(byte)seq,(byte)(seq>>8),64,91,1,2,
            (byte)dest,(byte)(dest>>8),0,0,(byte)Commands[key],0,1,(byte)val,0,0};
        Seal(f);return f;
    }
    // Reflected CRC-8 / CRC-16 for packet integrity.
    static int Check(byte[] data,int count,int seed,int poly) {
        for(int i=0;i<count;i++){
            seed^=data[i];
            for(int j=0;j<8;j++)seed=(seed>>1)^((seed&1)!=0?poly:0);
        }
        return seed;
    }
    public static void Seal(byte[] data) {
        data[3]=(byte)Check(data,3,0x77,0x8c);
        int c=Check(data,data.Length-2,0x3692,0x8408);
        data[data.Length-2]=(byte)c; data[data.Length-1]=(byte)(c>>8);
    }
    readonly List<byte> buffer=new List<byte>();
    public void Feed(byte[] data,int length) {
        for(int i=0;i<length;i++)buffer.Add(data[i]);
        while(buffer.Count>=4) {
            int len=buffer[1];
            if(buffer[0]!=85||buffer[2]!=4||len<14||Check(buffer.GetRange(0,3).ToArray(),3,0x77,0x8c)!=buffer[3]){
                buffer.RemoveAt(0);continue;
            }
            if(buffer.Count<len)return;
            byte[] f=buffer.GetRange(0,len).ToArray();
            if(f[9]==91&&f[10]==3&&f[11]==0)Legacy=true;
            if(Check(f,len,0x3692,0x8408)!=0){buffer.RemoveAt(0);continue;}
            buffer.RemoveRange(0,len);
            if(f[9]!=91)continue;
            if(len==14 && f[8]==128 && f[10]==1 && f[11]==0) Ack=f[6]+256*f[7];
            if(len>=22&&f[8]==0&&f[10]==3&&f[11]==3) Decode(f);
        }
    }
    void Decode(byte[] f) {
        long t=Now;
        if(f[14]==3) {
            if(f.Length!=54 && f.Length!=86 && f.Length!=118)return;
            if(f[15]!=0||f[19]!=32)return;
            Unit rx=Units[0];rx.Updated=t;
            rx.Flag("camera",f[20],128);rx.Flag("rxOff",f[21],1);rx.Flag("stereo",f[21],4);
            rx.Gain=(sbyte)f[22];rx.Battery=f[21]>>5;rx.Charging=(f[21]&16)!=0;
            rx.Flag("speaker",f[48],2);rx.Flag("clip",f[48],16);rx.Flag("safe",f[48],64);
            Connected=f[44]&3;
            for(int j=1;j<=2;j++)if((Connected&(1<<(j-1)))==0)Units[j]=new Unit();
            for(int p=52;p<f.Length-2;p+=32){
                int n=f[p+1];
                if(n<1||n>2||(Connected&(1<<(n-1)))==0||f[p]!=2||f[p+5]!=26)continue;
                Unit tx=Units[n];tx.Updated=t;
                int a=f[p+6],b=f[p+7],c=f[p+9];
                tx.Flag("strong",a,32);tx.Flag("noise",b,1);tx.Flag("button",a,128);
                tx.Flag("low",c,32);tx.Flag("txOff",a,16);tx.Flag("led",~a,2);
                tx.Values["tone"]=(c&128)!=0?2:(c&64)!=0?1:0;
                tx.Battery=(b>>2)&7;tx.Charging=(b&2)!=0;
            }
            return;
        }
        for(int p=14;p+6<=f.Length-2;) {
            int tag=f[p],n=f[p+1],len=f[p+5];p+=6;
            if(p+len>f.Length-2)return;
            if(n<=2) {
                Unit u=Units[n];
                if(tag==5 && n>0 && len==1)u.AcceptLevel(f[p],t);
                if(tag==1 && len>=5){
                    u.Firmware=String.Format("{0:00}.{1:00}.{2:00}.{3:00}",f[p+3],f[p+2],f[p+1],f[p]);
                    u.Serial=Ascii(f,p+4,len-4);
                }
                if(tag==4 && len==6)u.Suffix=Ascii(f,p,len);
                if(tag==6 && len>0)u.Model=Ascii(f,p,len);
            }
            p+=len;
        }
    }
    static string Ascii(byte[] f,int p,int n) {
        return new string(Encoding.ASCII.GetString(f,p,n).Where(ch=>ch>=32&&ch<127).ToArray()).Trim();
    }
}