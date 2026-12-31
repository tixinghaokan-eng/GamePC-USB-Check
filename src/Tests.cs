// Offline tests, with simulated Android output and an optional local Google ZIP.
using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
namespace GamePC {
  class Tests {
    const string Hw="non-secure-codec/hw-video-codec:[]:1";
    const string Sw="non-secure-codec/sw-video-codec:[]:1";
    const string Name="c2.qti.avc.decoder.low_latency";
    const string Head="ResourceManagerService:\r\n Processes:\n";
    static string Client(string name,string resource) {
        return "  Client:\n   Id: -3276\n   Name: "+name+"\n   Resources:\n    "+resource+"\n";
    }
    static readonly string Foreign="Pid: 1230\n"+Client("c2.OTHER.avc.decoder",Hw);
    static readonly string History="Process Pid override:\nEvents logs:\nPid: 123\n"+Client("c2.HISTORY.avc.decoder",Sw);
    static string Data(string name,string resource) {
        return Head+Foreign+" Pid: 123\r\n Priority: 0\n"+Client(name,resource)+
        Client("c2.qti.avc.encoder",Hw)+Client("c2.android.opus.decoder",Sw)+History;
    }
    static int count;
    static void Assert(bool ok,string tag) {
        if (!ok) throw new Exception("FAILED "+tag);
        count++;
        Console.WriteLine("OK    "+tag);
    }
    static void Expect(Action check,string piece,string tag) {
        bool expected=false;
        try {check();} catch(Hint h) {expected=h.Message.Contains(piece);}
        Assert(expected,tag);
    }
    static string Read(string name,string resource) { return Media.Sample(Data(name,resource),"123"); }
    static string Trial(bool native,bool change,bool multiple) {
        int countPid=0, countDump=0, pauses=0;
        var probe =new Probe(cmd=>{
            if (cmd==Probe.State) return "device";
            if(cmd.StartsWith(Probe.Activity)) return "";
            if (cmd==Probe.Dump) {
                countDump++;
                return Data(Name,multiple && countDump==3?Sw:Hw);
            }
            if(cmd!="shell pidof "+(native?Probe.Native:Probe.Cloud)) throw new Exception("Unexpected query");
            countPid++;
            return countPid==3 && change?"789":"123";
        },(i,t)=>{},()=>{pauses++;});
        string result=probe.Collect(native);
        if (countPid!=9||countDump!=4||pauses!=3) throw new Exception("Wrong sampling schedule");
        return result;
    }
    const string SamplePid="123";
    static string Record(string id,string name,string packages,string u="u0a300",string key="4dca3") {
        return "  *APP* UID 10300 ProcessRecord{"+key+" "+id+":"+name+"/"+u+"}\r\n    packageList={"+packages+"}\r\n";
    }
    static string Related(bool mix=false) {
        return Record("123",Probe.Cloud,Probe.Cloud)+Record("517","foo.webview:sandboxed_process0",Probe.Cloud,"u0i12","51a9")+
           Record("518","unrelated","unrelated")+Record("519",Probe.Cloud+":s","unrelated, "+Probe.Cloud)+
           Record("520",Probe.Cloud,Probe.Cloud,"u10a300");
    }
    static string NewEvent="1799000011.345   123   555 I CCodec  : Created component [c2.qti.avc.decoder.low_latency]";
    static void Extended() {
        string owned=Related();
        var a=Scope.Owned(owned,Probe.Cloud,SamplePid);
        Assert(a.Count==2 && a.ContainsKey("517"),"exact package and user only, no shared packages");
        Assert(Scope.Owned(owned,Probe.Native,SamplePid).Count==0,"other target excluded");
        Assert(Scope.Owned(owned.Replace("123:","124:"),Probe.Cloud,SamplePid).Count==0,"require ownership of main entry");
        var b=Scope.Owned(owned.Replace("51a9","61ff"),Probe.Cloud,SamplePid);
        Assert(Scope.Stable(a,b,SamplePid).Count==1,"no reused renderer ID");
        var c=Scope.Owned(owned.Replace("4dca3","4dca4"),Probe.Cloud,SamplePid);
        Expect(()=>Scope.Stable(a,c,SamplePid),"重启","reused app PID");
        var ids=Scope.Stable(a,a,SamplePid);
        string owner;
        string body=Head+"Pid: 517\n"+Client(Name,Hw)+"Pid: 518\n"+Client("c2.OTHER.avc.decoder",Sw)+History;
        Assert(Media.Inspect(body,ids,out owner).StartsWith("hw |")&&owner=="517","scoped related decoder");
        Assert(Media.Sample(body,SamplePid)==Media.None,"no media owner distinguished");
        Assert(Media.Sample(Head,SamplePid).Contains("为空"),"empty service distinguished");
        Assert(Media.Inspect(body.Replace("hw-video-codec","hw-video-codec-v2"),ids,out owner).Contains("格式"),"unrecognized resource");
        Assert(Media.Inspect(body.Replace(Name,"vendor.classified"),ids,out owner).Contains("组件名"),"redacted video name");
        Assert(Read(Name+"#772",Hw.Replace("[]:1","[]: 1")).StartsWith("hw |"),"component instance suffix");
        Assert(Scope.DecoderCreated(NewEvent,SamplePid,1799000000,1799000020).Contains(Name),"new component created");
        Assert(!Scope.DecoderCreated(NewEvent,SamplePid,1799000011,1799000020).Contains(Name),"discard stale and boundary records");
        Assert(!Scope.DecoderCreated(NewEvent,"124",1799000000,1799000020).Contains(Name),"ignore other PID");
        Assert(!Scope.DecoderCreated(NewEvent,SamplePid,1799000000,1799000700).Contains(Name),"ignore expired window");
        Assert(!Scope.DecoderCreated(NewEvent.Replace("Created component","Failed Create component"),SamplePid,1799000000,1799000020).Contains(Name),"failed creation ignored");
        Assert(!Scope.DecoderCreated(NewEvent.Replace("avc","opus"),SamplePid,1799000000,1799000020).Contains("opus"),"ignore audio");
        Assert(Probe.Allowed(Probe.LogPrefix+"123"+Probe.LogSuffix) && !Probe.Allowed(Probe.LogPrefix+"123 124"+Probe.LogSuffix) && !Probe.Allowed("shell logcat -d"),"limited commands");
        int times=0,logs=0;
        var p=new Probe(cmd=>{
           if(!Probe.Allowed(cmd))throw new Exception("Unexpected command");
           if(cmd==Probe.State)return "device";
           if(cmd==Probe.Clock)return (++times==1?"1799000000":"1799000020");
           if(cmd==Probe.Activity+Probe.Cloud)return owned;
           if(cmd==Probe.Dump)return body;
           if(cmd==Probe.LogPrefix+SamplePid+Probe.LogSuffix){logs++; return NewEvent+"\nSECRET IP";}
           if(cmd=="shell pidof "+Probe.Cloud)return SamplePid;
           throw new Exception("Unexpected query");
        },(x,y)=>{},()=>{});
        var normal=p.Collect(false);
        Assert(logs==0 && times==0 && normal.Contains("关联进程持有硬件") && !normal.Contains("OTHER") && !normal.Contains("517"),"normal run no log access");
        var full=p.Collect(false,()=>true);
        Assert(logs==1 && full.Contains("新建过 "+Name) && !full.Contains("SECRET"),"reconnect scoped evidence");
        Expect(()=>p.Collect(false,()=>false),"取消","cancelled check");
        Assert(logs==1,"cancel before log read");
        body=Head+Foreign;
        times=0;
        string only=p.Collect(false,()=>true);
        Assert(only.StartsWith("未确认") && only.Contains("新建过 "+Name),"creation alone is not active hardware");
    }
    static void Main(string[] args) {
        Extended();
        Assert(Read(Name,Hw)=="hw | H.264 | "+Name,"match one exact process and client, ignore historical IDs");
        Assert(Read("c2.android.avc.decoder",Sw).StartsWith("sw | H.264"),"software");
        Assert(Read("OMX.qcom.video.decoder.hevc",Hw).Contains("H.265"),"HEVC");
        Assert(Read("c2.qti.av1.decoder",Hw).Contains("AV1"),"AV1");
        Assert(Read(Name,Hw.Replace("hw-","")).StartsWith("unknown"),"unknown hardware classification");
        Assert(!Read(Name,Hw.Replace(":1",":0")).StartsWith("hw |"),"resource value is zero");
        Assert(!Read(Name,"battery/hw-video-codec:[]:1").StartsWith("hw |"),"ignore battery accounting");
        Assert(!Read("c2.qti.avc.encoder",Hw).StartsWith("hw |"),"ignore encoder");
        Assert(!Read(Name+" other",Hw).StartsWith("hw |"),"invalid component name");
        Assert(Read(Name,Hw+"\n"+Client(Name,Hw))==Media.Many,"two decoders are ambiguous");
        Assert(Media.Sample(Head+Foreign+History,"123")==Media.None,"PID not a prefix");
        Assert(!Media.Sample(Head+"Pid: 123\nClient:\nName: "+Name+"\nClient:\nResources:\n"+Hw,"123").StartsWith("hw |"),"no mixing clients");
        Expect(()=>Media.Sample("permission denial","123"),"限制","permission denied");
        Expect(()=>Media.Sample("Services:\n","123"),"返回","unknown dump");
        Expect(()=>Media.Sample(Head+"DUMP TRUNCATED","123"),"超时","truncate");
        Assert(Probe.CheckExit(Probe.State,0,"device\r\n","")=="device","USB ready");
        Expect(()=>Probe.CheckExit(Probe.State,1,"","device unauthorized SECRET"),"解锁","unauthorized");
        Expect(()=>Probe.CheckExit(Probe.State,0,"unauthorized",""),"解锁","unauthorized in stdout");
        Expect(()=>Probe.CheckExit(Probe.State,1,"","error: more than one device"),"多台","multiple USB phones");
        Expect(()=>Probe.CheckExit(Probe.State,1,"","offline"),"离线","offline");
        Expect(()=>Probe.CheckExit(Probe.State,1,"","no devices found"),"未找到","phone missing");
        Expect(()=>new Probe(c=>c==Probe.State?"device":"",(i,t)=>{},()=>{}).Collect(false),"打开","no app");
        Expect(()=>Trial(false,true,false),"进程","restart during snapshot");
        Assert(Trial(false,false,true).StartsWith("未确认"),"no conflicting reports");
        string report=Trial(false,false,false);
        Assert(report.StartsWith("主进程持有硬件") && report.Contains(Probe.Cloud) && !report.Contains("123") && !report.Contains("OTHER") && !report.Contains("HISTORY"),"filtered cloud report");
        Assert(Trial(true,false,false).Contains(Probe.Native),"native comparison");
        Assert(Media.Classify(new List<string>{"sw | X","sw | X","sw | X","sw | X"}).Contains("软件"),"software classification");
        Assert(Media.Classify(new List<string>{"sw | X"}).StartsWith("未确认"),"too few samples");
        string dir=Path.Combine(Path.GetTempPath(),"GamePC 单测 "+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try {
            string file=Probe.Save(dir,report,false);
            Assert(File.ReadAllText(Path.Combine(dir,file)).Trim()==report,"UTF-8 result");
            string dest=Path.Combine(dir,"cache");
            Assert(Tools.Find(null,dest,new[]{dir})==null,"missing platform tools");
            string z=Path.Combine(dir,"platform-tools-latest-windows (2).zip");
            File.WriteAllText(z,"bad");
            Expect(()=>Tools.Find(null,dest,new[]{dir}),"未能","invalid automatic ZIP");
            Expect(()=>Tools.Find(z,dest,new[]{dir}),"不同","invalid selected ZIP");
            Assert(!Directory.Exists(dest),"nothing installed with a wrong hash");
            if (args.Length>0) {
                File.Copy(args[0],z,true);
                string path=Tools.Find(null,dest,new[]{dir});
                Assert(File.Exists(path) && Tools.Valid(dest),"genuine Google ZIP extraction");
                Assert(Tools.Find(null,dest,new string[0])==path,"cached discovery");
                Directory.Move(dest,Path.Combine(dir,"platform-tools"));
                path=Tools.Find(null,dest,new[]{dir});
                Assert(!Directory.Exists(dest) && File.Exists(path),"already extracted");
                File.Delete(Path.Combine(dir,"platform-tools","AdbWinApi.dll"));
                Expect(()=>Tools.Find(path,dest,new[]{dir}),"DLL","incomplete ADB selection");
                Directory.CreateDirectory(dest);
                Expect(()=>Tools.Find(z,dest,new[]{dir}),"覆盖","do not overwrite existing cache");
            }
        } finally {Directory.Delete(dir,true);}
        Console.WriteLine(count+" assertions passed.");
    }
  }
}
