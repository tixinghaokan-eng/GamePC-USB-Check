using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
namespace GamePC {
  internal sealed class Scope {
    // Use an exact package list and the current Android user. Process names alone
    // are insufficient to assign a WebView renderer to this application.
    static readonly Regex Header=new Regex(@"^\*(?:APP|PERS)\*\s+UID\s+\d+\s+ProcessRecord\{(\S+)\s+([1-9][0-9]{0,8}):([^/\s]+)/(u\d+)[ai]\S*?\}\s*$");
    static readonly Regex Packages=new Regex(@"^packageList\s*=\s*\{([^}]*)\}\s*$");
    internal static Dictionary<string,string> Owned(string dump,string package,string pid) {
      var owned=new Dictionary<string,string>();
      var users=new Dictionary<string,string>();
      Match header=null;
      using (var reader=new StringReader(dump)) {
        string s;
        while ((s=reader.ReadLine())!=null) {
          s=s.Trim();
          if(s.StartsWith("*")) {header=Header.Match(s); continue;}
          if(header==null || !header.Success || !s.StartsWith("packageList")) continue;
          var list=Packages.Match(s);
          string id=header.Groups[2].Value;
          if(list.Success && list.Groups[1].Value.Trim()==package && (id!=pid||header.Groups[3].Value==package)) {
            if(owned.ContainsKey(id) && owned[id]!=header.Groups[1].Value) return new Dictionary<string,string>();
            owned[id]=header.Groups[1].Value;
            users[id]=header.Groups[4].Value;
          }
          header=null;
        }
      }
      if(!owned.ContainsKey(pid)) { owned.Clear(); return owned; }
      foreach(string id in users.Keys) if(users[id]!=users[pid]) owned.Remove(id);
      return owned;
    }
    internal static HashSet<string> Stable(Dictionary<string,string> a,Dictionary<string,string> b,string pid) {
      var ids=new HashSet<string>{pid};
      if(a.ContainsKey(pid) && b.ContainsKey(pid)) {
        if(a[pid]!=b[pid]) throw new Hint("检测期间应用已重启。请恢复串流后重新检测。");
        foreach(var kv in a) if(b.ContainsKey(kv.Key) && b[kv.Key]==kv.Value) ids.Add(kv.Key);
      }
      return ids;
    }

    // Match only Android's successful CCodec creation record in this time window.
    // No raw log text or process identifier leaves the parser.
    static readonly Regex Created=new Regex(@"^([0-9]{9,12})\.[0-9]+\s+([0-9]+)\s+[0-9]+\s+I\s+CCodec\s*:\s*Created component \[((?:c2|OMX)\.[A-Za-z0-9_.-]{2,85})\]\s*$");
    internal static string DecoderCreated(string text,string pid,long after,long until) {
      var names=new List<string>();
      using(var reader=new StringReader(text)) {
        string s; while((s=reader.ReadLine())!=null) {
          Match m=Created.Match(s.Trim()); if(!m.Success || m.Groups[2].Value!=pid) continue;
          long t=long.Parse(m.Groups[1].Value);
          if (t<=after || t>until || until-after>300) continue;
          string name=m.Groups[3].Value;
          if(Media.Format(name)!=null && !names.Contains(name)) names.Add(name);
        }
      }
      if(names.Count==0) return "未捕获新的视频解码器创建记录";
      if(names.Count>1) return "检测期间创建过多个视频解码器";
      return "主进程新建过 "+names[0];
    }
  }
}
