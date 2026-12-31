using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;

[assembly:AssemblyTitle("云游直连 USB 解码检测")]
[assembly:AssemblyVersion("1.3.0.0")]
[assembly:AssemblyFileVersion("1.3.0.0")]
namespace GamePC {
  internal sealed class App : Form {
    static readonly Color Bg=Color.FromArgb(14,28,41), Card=Color.FromArgb(28,46,62),
      Pale=Color.FromArgb(181,204,221), Mint=Color.FromArgb(114,230,208),
      Ink=Color.FromArgb(6,42,43), Warn=Color.FromArgb(255,204,123);
    const string Dl="https://developer.android.com/tools/releases/platform-tools#downloads";
    readonly Label[] state=new Label[3];
    readonly Button start, trace, copy, pick, web;
    readonly ComboBox target;
    readonly Label result;
    readonly TextBox note;
    string selected,report;
    bool busy;
    Label Title(string value,int x,int y,int w,int h,float size,Color c,bool bold=false) {
      var label=new Label{Text=value,AutoSize=false,UseMnemonic=false,Location=new Point(x,y),
        Size=new Size(w,h),Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel),
        TextAlign=ContentAlignment.MiddleLeft,ForeColor=c,Padding=new Padding(0)};
      Controls.Add(label);
      return label;
    }
    Button ActionButton(string value,int x,int y,int w,bool main,EventHandler trigger) {
      var b=new Button { Text=value,Location=new Point(x,y),Size=new Size(w,40),
        BackColor=main?Mint:Card,ForeColor=main?Ink:Color.White,
        Font=new Font("Microsoft YaHei UI",15,FontStyle.Bold,GraphicsUnit.Pixel),
        FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,UseVisualStyleBackColor=false };
      b.FlatAppearance.BorderSize=0;
      b.FlatAppearance.MouseOverBackColor=main?Color.FromArgb(150,247,223):Color.FromArgb(45,70,87);
      b.Click+=trigger;
      Controls.Add(b);
      return b;
    }
    internal App() {
      SuspendLayout();
      Text="云游直连  ·  USB 解码检测 1.3";
      BackColor=Bg; ForeColor=Color.White;
      FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false;
      StartPosition=FormStartPosition.CenterScreen; AutoScaleMode=AutoScaleMode.None;
      ClientSize=new Size(640,510);
      Title("USB 解码检测",24,15,362,39,25,Color.White,true);
      target=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Location=new Point(408,22),
        Size=new Size(206,32),Font=new Font("Microsoft YaHei UI",16,FontStyle.Regular,GraphicsUnit.Pixel)};
      target.Items.AddRange(new object[]{"云游直连","Moonlight Android"});
      target.SelectedIndex=0;
      Controls.Add(target);
      Title("连接一台手机，打开所选应用并保持串流画面。只读取 USB 调试信息。",25,55,595,30,15,Pale);
      string[] names={"01   ADB 工具","02   USB 授权","03   串流应用"};
      for(int i=0;i<3;i++) {
        int x=26+i*199;
        var a=Title(names[i],x,101,189,36,14,Pale);
        a.BackColor=Card; a.Padding=new Padding(14,2,0,0);
        state[i]=Title("等待检测",x,137,189,38,16,Color.White,true);
        state[i].BackColor=Card; state[i].Padding=new Padding(14,0,0,6);
      }
      result=Title("",24,187,590,47,18,Mint,true);
      note=new TextBox {Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,
        Location=new Point(26,241),Size=new Size(590,185),BackColor=Bg,ForeColor=Pale,BorderStyle=BorderStyle.None,
        Font=new Font("Microsoft YaHei UI",15,FontStyle.Regular,GraphicsUnit.Pixel),TabStop=false};
      Controls.Add(note);
      web=ActionButton("获取 ADB",26,444,100,false,OpenPage);
      pick=ActionButton("选择文件",135,444,100,false,Choose);
      copy=ActionButton("复制结果",244,444,100,false,Copy);
      start=ActionButton("常规检测",353,444,120,false,Check);
      trace=ActionButton("重连检测",482,444,133,true,Check);
      AcceptButton=start;
      target.SelectedIndexChanged+=(s,e)=>ResetView();
      FormClosing+=(s,e)=>{ if(busy) { e.Cancel=true; result.Text="正在完成本次查询，请稍候再关闭。"; } };
      ResetView();
      ResumeLayout();
    }
    void ResetView() {
      foreach(var cell in state) {cell.Text="等待检测"; cell.ForeColor=Pale;}
      result.ForeColor=Mint; result.Text="准备就绪"; copy.Text="复制结果"; report=null; copy.Enabled=false;
      start.Text="常规检测";
      note.Text="如果上次显示未确认，建议点「重连检测」。\r\r\n按提示在手机里重新连接一次串流，等画面出现后再回电脑点确定。\r\r\n只核对这一时段目标主进程的 CCodec 组件创建记录和当前资源。\r\r\n\r\r\n「常规检测」只看当前资源，无需重连，不读取日志。\r\r\n自动复用上版 ADB。若尚未下载，点「获取 ADB」，选择 Windows 版。";
    }
    void OpenPage(object sender,EventArgs args) {
      try { Process.Start(new ProcessStartInfo(Dl){UseShellExecute=true}); }
      catch { MessageBox.Show("请在浏览器中打开 "+Dl,"Google 官方下载页"); }
    }
    void Choose(object sender,EventArgs args) {
      using(var dlg=new OpenFileDialog()) {
        dlg.Title="选择 Google 官方工具压缩包或 adb.exe";
        dlg.Filter="Google 平台工具|*.zip;adb.exe";
        dlg.RestoreDirectory=true; dlg.CheckFileExists=true;
        if (dlg.ShowDialog(this)!=DialogResult.OK) return;
        bool exe=String.Equals(Path.GetExtension(dlg.FileName),".exe",StringComparison.OrdinalIgnoreCase);
        if (exe && MessageBox.Show(this,"将使用你选择的程序及同目录的 DLL。请确认它们来自 Google 官方工具包。\r\r\n\r\r\n"+dlg.FileName,
            "确认 ADB 来源",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
        selected=dlg.FileName;
        ResetView(); result.Text="已选择文件，请选择检测方式"; note.Text=Path.GetFileName(selected);
      }
    }
    void Copy(object sender,EventArgs args) {
      if(String.IsNullOrEmpty(report)) return;
      try { Clipboard.SetText(report); copy.Text="已复制"; }
      catch { MessageBox.Show(this,"剪贴板正忙。可以截图或打开程序旁的结果文件。"); }
    }
    void Ready(int index,string text) { state[index].ForeColor=Mint; state[index].Text=text; }
    int stage;
    void Progress(int level,string text) {
      stage=Math.Min(level,2);
      if(level>=1) Ready(0,"已就绪");
      if(level>=2) Ready(1,"已授权");
      if(level>=3) Ready(2,"已找到");
      if(level<=2) state[level].Text="检测中…";
      result.Text=text;
    }
    void Problem(string message) {
      result.ForeColor=Warn; result.Text="检测暂停";
      state[stage].Text="待处理"; state[stage].ForeColor=Warn;
      note.Text=message+"\r\r\n\r\r\n处理好之后重新检测。";
      if(stage==0) selected=null;
    }
    async void Check(object sender,EventArgs args) {
      if (busy) return;
      busy=true; ResetView(); start.Enabled=trace.Enabled=web.Enabled=pick.Enabled=target.Enabled=false;
      start.Text="检测中…";
      bool native=target.SelectedIndex==1;
      bool detail=sender==trace;
      Progress(0,"正在查找 ADB…");
      note.Text="请保持手机解锁。若手机弹出 USB 调试请求，请先核对电脑，再确认授权。";
      try {
        string adb=await Task.Run(()=>Tools.Locate(selected));
        if (adb==null) throw new Hint("请点「获取 ADB」，在 Google 官网下载 Windows 版 SDK Platform-Tools。\r\r\n下载到“下载”文件夹即可，无需解压。\r\r\n\r\r\n如果文件在其他位置，请点「选择文件」，选择官方 ZIP 或 adb.exe。");
        Progress(1,"正在连接手机…");
        var check=new Probe(cmd=>Probe.Ask(adb,cmd),
          (int i,string text)=>Invoke(new Action(()=>Progress(i,text))), ()=>Thread.Sleep(2000));
        Func<bool> prompt=null;
        if(detail) prompt=()=> (bool)Invoke(new Func<bool>(()=> {
          string instruction=native?"请在手机的 Moonlight 中断开本次串流，再连回同一台电脑。":"请在手机打开「调节 → 画质」，保持原参数，点「应用并重连」。";
          return MessageBox.Show(this,instruction+"\r\r\n\r\r\n保持应用和 USB 连接。等游戏画面重新出现并持续活动几秒，再回电脑点「确定」。请在 5 分钟内完成。\r\r\n\r\r\n确定后仅核对目标主进程本次新建的视频解码组件记录。原始日志不会保存或上传。",
          "在手机上重连串流后再确定",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)==DialogResult.OK;
        }));
        report=await Task.Run(()=>check.Collect(native,prompt));
        int line=report.IndexOf("\r\r\n",StringComparison.Ordinal);
        result.Text=report.Substring(0,line);
        if (result.Text.StartsWith("未确认")) result.ForeColor=Warn;
        note.Text=report.Substring(line+2);
        try {
          string file=Probe.Save(AppDomain.CurrentDomain.BaseDirectory,report,native);
          note.Text+="\r\r\n已保存到程序旁的 "+file;
        } catch { note.Text+="\r\r\n未能写入文件，请点击「复制结果」。"; }
        note.SelectionStart=0; note.ScrollToCaret();
      } catch (Hint h) {Problem(h.Message);}
        catch (Exception) {Problem(stage==0?"无法读取工具包或写入缓存。请核对 Google 官方文件，或手动选择已解压的 adb.exe。":"无法执行 ADB 查询。请核对官方工具、驱动和 USB 连接。无需更改系统安全设置。");}
      finally {
        busy=false; start.Enabled=trace.Enabled=web.Enabled=pick.Enabled=target.Enabled=true;
        start.Text="常规检测"; copy.Enabled=!String.IsNullOrEmpty(report);
      }
    }
    [STAThread] static void Main() {
      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);
      Application.Run(new App());
    }
  }
}
