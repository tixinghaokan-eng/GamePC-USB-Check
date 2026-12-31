// Local, read-only ADB requests. The raw media-service response stays in memory.
using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GamePC {
    internal sealed class Hint : Exception {
        public Hint(string message) : base(message) {}
    }

    internal static class Media {
        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex SectionEnd = new Regex(@"^(Process Pid override|Events?\b|Logs?\b|History\b|Metrics\b|ResourceManagerMetrics|Processes:)", I);
        static readonly Regex Pid = new Regex(@"^Pid\s*:\s*([0-9]+)(?:\s+\([^)]*\))?$", I);
        static readonly Regex Component = new Regex(@"^Name\s*:\s*((?:c2|OMX)\.[A-Za-z0-9_.-]{2,100})(?:#[0-9]+)?$", I);
        static readonly Regex Type = new Regex(@"^(?:non-)?secure-codec/(?:(hw|sw)-)?video-codec\s*:\s*\[[0-9a-fA-F, xX-]*\]\s*:\s*[1-9][0-9]*$", I);
        public const string None = "媒体列表中没有匹配的应用进程";
        public const string Many = "匹配到多条视频解码资源";
        internal static string Format(string name) {
            if (!Regex.IsMatch(name, @"[._-](decoder|dec)([._-]|$)", I) ||
                 Regex.IsMatch(name, @"[._-](encoder|enc)([._-]|$)", I)) return null;
            if (Regex.IsMatch(name, @"[._-](avc|h264)([._-]|$)", I)) return "H.264";
            if (Regex.IsMatch(name, @"[._-](hevc|h265)([._-]|$)", I)) return "H.265";
            if (Regex.IsMatch(name, @"[._-](av1|av01)([._-]|$)", I)) return "AV1";
            return null;
        }
        internal static string Sample(string raw,string id) {
            string owner;
            return Inspect(raw,new HashSet<string>{id},out owner);
        }
        internal static string Inspect(string raw, HashSet<string> ids, out string owner) {
            owner="";
            if (Regex.IsMatch(raw, @"permission deni|can.t find service|dump timeout|dump truncated|timed out", I))
                throw new Hint("系统限制了媒体信息或响应超时。暂时无法确认解码方式，无需提权。");
            bool section=false, match=false, client=false, listing=false;
            bool seenOwner=false,seenPid=false,seenClient=false,seenVideo=false,seenCodec=false,odd=false;
            string component=null, format=null, result=null, id=null;
            using (var lines=new StringReader(raw)) {
                string line;
                while ((line=lines.ReadLine())!=null) {
                    line=line.Trim();
                    if (!section) { section=Regex.IsMatch(line,@"^Processes\s*:\s*$",I); continue; }
                    if (SectionEnd.IsMatch(line)) break;
                    if (line.StartsWith("Pid",StringComparison.OrdinalIgnoreCase)) {
                        var found=Pid.Match(line);
                        seenPid|=found.Success;
                        id=found.Success?found.Groups[1].Value:null;
                        match=id!=null && ids.Contains(id);
                        seenOwner|=match;
                        client=listing=false; component=format=null;
                    } else if (match && line.StartsWith("Client",StringComparison.OrdinalIgnoreCase)) {
                        client=Regex.IsMatch(line,@"^Client\s*:\s*$",I);
                        seenClient|=client; listing=false; component=format=null;
                    } else if (match && client && line.StartsWith("Name",StringComparison.OrdinalIgnoreCase)) {
                        listing=false;
                        var m=Component.Match(line);
                        component=m.Success?m.Groups[1].Value:null;
                        format=component==null?null:Format(component);
                        seenCodec|=format!=null;
                    } else if (match && client && Regex.IsMatch(line,@"^Resources\s*:\s*$",I)) {
                        listing=true;
                    } else if (match && client && listing) {
                        var m=Type.Match(line);
                        if (!m.Success) {
                            if (Regex.IsMatch(line,@"^(?:non-)?secure-codec/.*video",I) && !line.EndsWith(":0")) odd=true;
                            continue;
                        }
                        if(format==null) {
                            if(component==null || !Regex.IsMatch(component,@"[._-](enc|encoder|opus|aac|mp3|vorbis|flac)([._-]|$)",I)) seenVideo=true;
                            continue;
                        }
                        if (result!=null) {owner="";return Many;}
                        string k=m.Groups[1].Success?m.Groups[1].Value.ToLowerInvariant():"unknown";
                        result=k+" | "+format+" | "+component;
                        owner=id;
                    }
                }
            }
            if (!section) throw new Hint("手机没有返回可识别的媒体资源列表。暂时无法确认。");
            if (!seenPid) return "系统资源列表为空或进程格式不同";
            if (!seenOwner) return None;
            if (!seenClient) return "应用有进程记录，未识别到客户端";
            if (odd) return "视频资源格式与已知格式不同";
            if (seenVideo) return "有视频资源，组件名缺失或类型不明";
            if (result!=null) return result;
            if (seenCodec) return "有解码组件名，未匹配到有效视频资源";
            return "应用有记录，未找到视频解码组件";
        }
        internal static string Classify(List<string> rows) {
            if (rows.Count!=4 || !rows.TrueForAll(s=>s==rows[0])) return "未确认 · 样本不足或发生变化";
            if (rows[0].StartsWith("hw | ")) return "主进程持有硬件解码资源";
            if (rows[0].StartsWith("sw | ")) return "主进程持有软件解码资源";
            if (rows[0].StartsWith("unknown | ")) return "未确认 · 系统未标注软硬件类型";
            return "未确认 · "+rows[0];
        }
    }

    internal sealed class Probe {
        internal const string Cloud="io.github.tixinghaokan_eng.gamepc", Native="com.limelight";
        internal const string State="get-state", Dump="shell dumpsys -t 5 media.resource_manager";
        readonly Func<string,string> run;
        readonly Action<int,string> show;
        readonly Action wait;
        internal Probe(Func<string,string> runner, Action<int,string> progress, Action pause) {
            run=runner; show=progress; wait=pause;
        }
        internal static string CheckExit(string cmd,int code,string output,string error) {
            string status=output.Trim();
            string e=(error+" "+(cmd==State?status:"")).ToLowerInvariant();
            if (e.Contains("unauthorized") || e.Contains("not authorized"))
                throw new Hint("请解锁手机，核对电脑后点「允许 USB 调试」，再做一次检测。");
            if (e.Contains("more than one")||e.Contains("multiple device"))
                throw new Hint("检测到多台 USB 设备。请只连接要检查的手机。");
            if (e.Contains("offline")) throw new Hint("手机处于离线状态。重新连接数据线并检查调试授权。");
            if ((cmd==State && (code!=0||status!="device")) || e.Contains("no device") || e.Contains("device not found"))
                throw new Hint("未找到已授权的 USB 手机。请检查数据线、USB 调试和手机上的授权弹窗。");
            if (code!=0) {
                if (cmd.StartsWith("shell pidof ") && code==1 && error.Trim()=="") return "";
                throw new Hint("无法读取手机信息。请确认 USB 连接正常，手机允许调试。无需提权。");
            }
            return status;
        }
        internal static string Ask(string adb,string cmd) {
            if (!Allowed(cmd))
                throw new InvalidOperationException();
            var start=new ProcessStartInfo(adb, "-d "+cmd) {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true,
                RedirectStandardError=true, WorkingDirectory=Path.GetDirectoryName(adb),
                StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8
            };
            foreach (string key in new[]{"ANDROID_SERIAL","ADB_SERVER_SOCKET","ANDROID_ADB_SERVER_ADDRESS",
                "ANDROID_ADB_SERVER_PORT","ADB_TRACE","ADB_TRACE_LOG_PATH"}) start.EnvironmentVariables.Remove(key);
            using (var p=Process.Start(start)) {
                var read=p.StandardOutput.ReadToEndAsync();
                var err=p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(15000)) {
                    try {p.Kill();} catch (InvalidOperationException) {}
                    throw new Hint("ADB 等待超时。请检查手机授权并重试。");
                }
                if (!Task.WaitAll(new Task[]{read,err},2500)) throw new Hint("读取 ADB 输出超时。请再试一次。");
                return CheckExit(cmd,p.ExitCode,read.Result,err.Result);
            }
        }
        internal const string Clock="shell date +%s", Activity="shell dumpsys -t 5 activity processes ";
        internal const string LogPrefix="shell logcat -b main -d -t 240 -v threadtime -v epoch --pid=";
        internal const string LogSuffix=" -s CCodec:I";
        internal static bool Allowed(string cmd) {
            if(cmd==State || cmd==Dump || cmd==Clock || cmd==Activity+Cloud || cmd==Activity+Native ||
              cmd=="shell pidof "+Cloud || cmd=="shell pidof "+Native) return true;
            return Regex.IsMatch(cmd,@"\A"+Regex.Escape(LogPrefix)+@"[1-9][0-9]{0,8}"+Regex.Escape(LogSuffix)+@"\z");
        }
        string Optional(string cmd) {
            try {return run(cmd);} catch(Hint) {return "";}
        }
        internal string Collect(bool native, Func<bool> reconnect=null) {
            string package=native?Native:Cloud, app=native?"Moonlight Android":"云游直连";
            show(1,"正在检查 USB 授权…");
            if (run(State)!="device") throw new Hint("手机未就绪。请检查 USB 连接。");
            show(2,"USB 已连接，正在查找"+app+"…");
            string pidCmd="shell pidof "+package;
            string pid=run(pidCmd);
            if (!Regex.IsMatch(pid,@"\A[1-9][0-9]{0,8}\z"))
                throw new Hint("USB 已连接。请在手机上打开"+app+"，进入串流画面后重试。");
            string creation="";
            if (reconnect!=null) {
                show(3,"请根据弹窗提示，在手机上重新连接串流");
                long t0,t1;
                bool timed=long.TryParse(Optional(Clock),out t0) && t0>1000000000;
                if(!reconnect()) throw new Hint("已取消重连检测，没有读取组件创建记录。");
                if (run(pidCmd)!=pid) throw new Hint("应用已重启。请只重连串流，保持应用运行。");
                if(timed && long.TryParse(Optional(Clock),out t1) && t1>t0 && t1-t0<=300) {
                    string log=Optional(LogPrefix+pid+LogSuffix);
                    creation=Scope.DecoderCreated(log,pid,t0,t1);
                } else creation="时间窗口不可用，跳过组件创建记录";
                if (run(pidCmd)!=pid) throw new Hint("应用已重启，本轮记录已弃用。");
            }
            var rows=new List<string>();
            var owners=new List<string>();
            int children=0,scoped=0;
            for (int i=0;i<4;i++) {
                if (i>0) wait();
                show(3+i,"USB 已连接，正在采样  "+(i+1)+" / 4");
                if (run(pidCmd)!=pid) throw new Hint("应用已退出或重启，请恢复串流后重新检测。");
                var before=Scope.Owned(Optional(Activity+package),package,pid);
                string data=run(Dump);
                var after=Scope.Owned(Optional(Activity+package),package,pid);
                if (run(pidCmd)!=pid) throw new Hint("应用进程已变化，请重新检测。");
                var ids=Scope.Stable(before,after,pid);
                if(before.ContainsKey(pid) && after.ContainsKey(pid)) scoped++;
                children=Math.Max(children,ids.Count-1);
                string owner;
                rows.Add(Media.Inspect(data,ids,out owner));
                owners.Add(owner);
            }
            string title=Media.Classify(rows);
            if(!owners.TrueForAll(s=>s==owners[0])) title="未确认 · 样本所属进程变化";
            else if(owners[0]!="" && owners[0]!=pid) title=title.Replace("主进程","关联进程");
            var text=new StringBuilder(title+"\r\r\n"+app+"  ·  "+package+"  ·  USB 已连接  ·  1.3\r\r\n");
            text.Append("进程归属核对 "+scoped+"/4  ·  另匹配最多 "+children+" 个同应用进程\r\r\n");
            if(scoped==0) text.Append("无法核对关联进程，仅检查主进程。\r\r\n");
            if (rows.TrueForAll(s=>s==rows[0]) && owners.TrueForAll(s=>s==owners[0]))
                text.Append("4 次一致    "+rows[0]+"\r\r\n");
            else for(int i=0;i<4;i++) text.Append((i+1)+"    "+rows[i]+"\r\r\n");
            if(reconnect!=null) text.Append("重连记录    "+creation+"\r\r\n创建过组件不代表仍在使用，未捕获记录也不能判定软解。\r\r\n");
            else text.Append("未读取日志。如需核对新建组件，可点「重连检测」。\r\r\n");
            text.Append("采样只反映资源归属，无法证明每帧路径或低延迟模式已生效。");
            return text.ToString();
        }
        internal static string Save(string directory,string text,bool native) {
            var name=(native?"Moonlight":"GamePC")+"-USB-Result-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".txt";
            using (var stream=new FileStream(Path.Combine(directory,name),FileMode.CreateNew,FileAccess.Write))
            using (var sw=new StreamWriter(stream,new UTF8Encoding(true))) sw.WriteLine(text);
            return name;
        }
    }
}
