import json
from pathlib import Path
import queue
import tempfile
import threading
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
from capture import capture, command
from check import summary, load
from metrics import gpu_report
from demo import fixtures


def envelope(values, pixels):
    """Keep the maximum in every horizontal bin, including one-frame spikes."""
    n = len(values)
    count = min(n, max(1, pixels))
    if not count:
        return []
    return [max(values[k*n//count:(k+1)*n//count]) for k in range(count)]


class Window:
    def __init__(self, root):
        self.root = root
        root.title("FrameScope  ·  游戏性能诊断")
        root.geometry("960x760")
        root.minsize(790, 605)
        self.reports, self.series, self.gpu = {}, {}, {}
        self.busy = self.synthetic = False
        self.target, self.game = tk.StringVar(value="60"), tk.StringVar()
        self.seconds, self.slot, self.tool = tk.StringVar(value="30"), tk.StringVar(value="A"), ""
        self.status = tk.StringVar(value="可先点「演示」查看两次模拟记录。正式采集请关闭演示。")
        self.controls = []
        bar = tk.Frame(root, bg="#112737", padx=22, pady=13)
        bar.pack(fill="x")
        tk.Label(bar, text="FrameScope", background="#112737", foreground="#61e2c4",
                 font=("Segoe UI", 19, "bold")).pack(side="left")
        tk.Label(bar, text="    游戏性能诊断    /    帧耗时对比", background="#112737",
                 foreground="white", font=("Microsoft YaHei UI", 12)).pack(side="left")
        body = ttk.Frame(root, padding=(16, 10))
        body.pack(fill="both", expand=True)
        def row():
            frame = ttk.Frame(body)
            frame.pack(fill="x", pady=3)
            return frame

        def button(frame, label, fn):
            item = ttk.Button(frame, text=label, command=fn)
            item.pack(side="left", padx=(0, 7))
            self.controls.append(item)

        top = row()
        for title, var, width in (("游戏进程",self.game,20), ("目标 FPS",self.target,5), ("录制秒数",self.seconds,5)):
            ttk.Label(top,text=title).pack(side="left")
            entry = ttk.Entry(top, textvariable=var, width=width)
            entry.pack(side="left", padx=(5, 13))
            self.controls.append(entry)
        for val in "AB":
            item = ttk.Radiobutton(top,text="记录 "+val,variable=self.slot,value=val)
            item.pack(side="left",padx=5)
            self.controls.append(item)
        tools = row()
        button(tools, "选 PresentMon", self.pick)
        button(tools, "开始录制", self.record)
        button(tools, "导入帧 CSV", lambda: self.choose(False))
        button(tools, "导入 GPU CSV", lambda: self.choose(True))
        button(tools, "演示", self.demo)
        button(tools, "清空", self.clear)
        button(tools, "导出报告", self.save)
        self.chart = tk.Canvas(body, height=168, background="#102434", highlightthickness=0)
        self.chart.pack(fill="x",pady=(10,6))
        self.chart.bind("<Configure>",lambda _: self.draw())
        ttk.Label(body, textvariable=self.status, wraplength=745, foreground="#185561").pack(anchor="w",pady=4)
        pane = ttk.Frame(body)
        pane.pack(fill="both",expand=True,pady=(2,0))
        self.out = tk.Text(pane, wrap="word", font=("Microsoft YaHei UI",10),padx=12,pady=10,
                           relief="flat", foreground="#19354b", background="#f4f8fb")
        scroll = ttk.Scrollbar(pane,command=self.out.yview)
        self.out.configure(yscrollcommand=scroll.set)
        scroll.pack(side="right",fill="y")
        self.out.pack(fill="both",expand=True)
        root.protocol("WM_DELETE_WINDOW",self.close)
        self.render()

    def close(self):
        if self.busy:
            messagebox.showinfo("采集中","请等待本轮完成，避免丢失记录。")
        else:
            self.root.destroy()

    def clear(self):
        self.reports.clear()
        self.series.clear()
        self.gpu.clear()
        self.synthetic = False
        self.status.set("已清空内存里的记录。磁盘上的原 CSV 保留。")
        self.render()

    def draw(self):
        c = self.chart
        c.delete("all")
        w, h = max(300,c.winfo_width()), max(120,c.winfo_height())
        if not self.series:
            c.create_text(w/2,h/2,fill="#bed3e0",text="导入帧耗时 CSV 或录制后，在此对比 A、B 两次的尖峰。")
            return
        max_dt = max(50,max(max(a) for a in self.series.values()))
        for v in (0, max_dt/2, max_dt):
            y = h-25-v/max_dt*(h-58)
            c.create_line(62,y,w-15,y,fill="#305063")
            c.create_text(53,y,anchor="e",text=f"{v:.0f} ms",fill="#bcd1da")
        for name,color,x in (("A","#5fe6cb",65),("B","#ffb671",210)):
            vals = self.series.get(name)
            if not vals:
                continue
            c.create_text(x,14,anchor="w",fill=color,text=f"{name}    {len(vals)} 帧")
            bins = envelope(vals,w-77)
            coords=[]
            for i,v in enumerate(bins):
                coords.extend((62+i*(w-77)/max(1,len(bins)-1),h-25-v/max_dt*(h-58)))
            if len(coords)>=4:
                c.create_line(*coords,fill=color,width=1.4)
            else:
                c.create_oval(coords[0]-2,coords[1]-2,coords[0]+2,coords[1]+2,fill=color)
        c.create_text(w-15,h-11,text="按帧序归一化  ·  每列保留最高耗时",anchor="e",fill="#bcd1da")

    def render(self):
        text = summary(self.reports,self.gpu) or (
            "1    选好记录 A，输入游戏进程名（例如 Game.exe）。\n\n"
            "2    有 PresentMon 时先选择它的控制台 EXE，再点录制。没有它也可以单独记录 NVIDIA 整卡传感器。\n\n"
            "3    选记录 B，在同一地点再走或转一圈。导出报告只包含数字和指标，不含进程名与文件路径。")
        self.out.configure(state="normal")
        self.out.delete("1.0","end")
        self.out.insert("1.0",("演示 · 全部为模拟数据\n\n" if self.synthetic else "") + text)
        self.out.configure(state="disabled")
        self.draw()

    def demo(self):
        self.clear()
        with tempfile.TemporaryDirectory() as d:
            for key,path in zip("AB",fixtures(d)):
                self.reports[key], self.series[key] = load(path)
        self.synthetic = True
        self.status.set("演示 · 两次模拟记录的平均帧率很接近，请对比 1% Low 与长帧次数。")
        self.render()

    def pick(self):
        selected = filedialog.askopenfilename(title="仅选择可信的 PresentMon 控制台 EXE，取消可切回纯 GPU 模式",
                                               filetypes=[("PresentMon","*.exe")])
        self.tool = selected
        self.status.set("已选择 "+Path(selected).name if selected else "已切换到纯 GPU 模式。")

    def choose(self, sensor):
        path = filedialog.askopenfilename(filetypes=[("CSV","*.csv"),("所有文件","*")])
        if path:
            self.import_data(None if sensor else Path(path),Path(path) if sensor else None,False)

    def import_data(self,frames,gpu,replace):
        key = self.slot.get()
        try:
            new = load(frames,self.game.get().strip(),int(self.target.get())) if frames else None
            if new and not self.synthetic and any(k!=key and r["target"]!=new[0]["target"] for k,r in self.reports.items()):
                raise ValueError("两次记录目标 FPS 不同，请先清空或恢复相同设置")
            cards = gpu_report(gpu) if gpu else None
            if self.synthetic:
                self.clear()
            if replace or new:
                self.reports.pop(key,None)
                self.series.pop(key,None)
                self.gpu.pop(key,None)
            if new:
                self.reports[key],self.series[key] = new
            if cards:
                self.gpu[key] = cards
            self.status.set("已载入记录 "+key+"。导入同一轮 GPU 数据时请先导帧，再导 GPU。")
            self.render()
            return True
        except Exception as exc:
            messagebox.showerror("读取失败", str(exc))
            return False

    def record(self):
        try:
            duration, target = int(self.seconds.get()), int(self.target.get())
            game = self.game.get().strip()
            if not 10<=duration<=300 or not 15<=target<=500:
                raise ValueError("时长 10 至 300 秒，目标 15 至 500 FPS")
            if self.tool:
                command(self.tool, game,duration,"frames.csv")
        except ValueError as exc:
            messagebox.showerror("参数错误",str(exc))
            return
        folder = filedialog.askdirectory(title="选择原始记录的本地保存位置")
        if not folder:
            return
        tag = self.slot.get()
        what = (self.tool+"\n仅运行自己信任的程序。原始 CSV 包含进程名等信息。") if self.tool else "仅采集整卡传感器，无法计算 FPS。"
        if not messagebox.askokcancel(f"记录 {tag}  ·  {duration} 秒",what+"\n确认后 5 秒开始，请切到游戏。"):
            return
        self.busy = True
        for widget in self.controls:
            widget.configure(state="disabled")
        self.status.set("5 秒后开始，请切换到游戏窗口。")
        results = queue.Queue()

        def run():
            try:
                results.put(capture(folder,self.tool,game,duration))
            except Exception as exc:
                results.put(exc)

        def poll():
            if results.empty():
                self.root.after(300,poll)
                return
            self.busy = False
            for widget in self.controls:
                widget.configure(state="normal")
            result=results.get()
            self.status.set("录制已结束。")
            if isinstance(result,Exception):
                messagebox.showerror("采集失败",str(result))
                return
            dest, notes=result
            files=[f if f.is_file() else None for f in (dest/"frames.csv", dest/"gpu.csv")]
            if not self.import_data(*files,True):
                notes.append("自动导入失败，可分别打开有效 CSV")
            self.status.set(" · ".join(notes+["原始记录保存在 "+str(dest)]))

        def begin():
            self.status.set(f"正在录制 {tag}，约 {duration} 秒。")
            threading.Thread(target=run).start()
            poll()
        self.root.after(5000,begin)

    def save(self):
        if not self.gpu and not self.reports:
            return messagebox.showinfo("导出报告","请先导入或录制数据")
        path = filedialog.asksaveasfilename(defaultextension=".json",filetypes=[("JSON","*.json")])
        if path:
            try:
                Path(path).write_text(json.dumps({"synthetic":self.synthetic,"frames":self.reports,"gpu":self.gpu},
                                                 indent=2),encoding="utf-8")
                self.status.set("已导出 JSON。原始 CSV 未包含在报告中。")
            except OSError as exc:
                messagebox.showerror("保存失败",str(exc))


def start():
    root = tk.Tk()
    Window(root)
    root.mainloop()
