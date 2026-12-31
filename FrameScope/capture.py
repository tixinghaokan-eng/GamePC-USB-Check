"""Run user-selected PresentMon and/or NVIDIA's system tool without a shell."""
from __future__ import annotations
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import uuid


def command(tool, game, duration, out):
    if not re.fullmatch(r"[a-zA-Z0-9_. -]{1,100}\.exe",game,re.I) or game.startswith(("-", ".")):
        raise ValueError("请输入进程名，例如 Game.exe，不含路径")
    if type(duration) is not int or not 10 <= duration <= 300:
        raise ValueError("时长为 10 至 300 秒")
    if not re.fullmatch(r"presentmon[a-z0-9_.-]*\.exe", Path(tool).name, re.I):
        raise ValueError("请选择官方 PresentMon 控制台程序")
    return [str(tool), "--process_name", game, "--output_file", str(out), "--timed", str(duration),
            "--terminate_after_timed", "--no_console_stats", "--session_name", "FrameScope-"+uuid.uuid4().hex]


def capture(folder, tool, game, duration):
    if sys.platform != "win32":
        raise OSError("实时采集仅支持 Windows。其他系统可导入已有 CSV")
    if type(duration) is not int or not 10 <= duration <= 300:
        raise ValueError("录制时长应为 10 至 300 秒")
    if tool and (not Path(tool).is_absolute() or not Path(tool).is_file()):
        raise ValueError("请重新选择 PresentMon 控制台文件")
    base = Path(os.environ["SystemRoot"]) / "System32"
    smi = base/"nvidia-smi.exe"
    if not smi.is_file() and not tool:
        raise FileNotFoundError("未找到系统 nvidia-smi，请选择 PresentMon 或导入 CSV")
    dest = Path(tempfile.mkdtemp(prefix="FrameScope-", dir=folder))
    frames, gpu = dest/"frames.csv", dest/"gpu.csv"
    cmd = command(tool, game, duration, frames) if tool else None
    kw = dict(creationflags=subprocess.CREATE_NO_WINDOW, stdin=subprocess.DEVNULL,
              stderr=subprocess.DEVNULL, cwd=str(dest))
    monitor = None
    notes = []
    with gpu.open("xb") as output:
        try:
            if smi.is_file():
                try:
                    monitor = subprocess.Popen([str(smi), "--query-gpu=timestamp,index,utilization.gpu,temperature.gpu,memory.used,power.draw",
                                                "--format=csv,nounits", "--loop-ms=500"], stdout=output, **kw)
                except OSError:
                    notes.append("无法启动显卡监控")
            if cmd:
                result = subprocess.run(cmd, stdout=subprocess.DEVNULL, timeout=duration+30, **kw)
                if result.returncode:
                    notes.append("PresentMon 未正常结束。请核对版本、进程名和采集权限")
            elif monitor is not None:
                try:
                    monitor.wait(timeout=duration)
                except subprocess.TimeoutExpired:
                    pass
        finally:
            if monitor:
                if monitor.poll() is None:
                    monitor.terminate()
                    try:
                        monitor.wait(timeout=4)
                    except subprocess.TimeoutExpired:
                        monitor.kill()
                        monitor.wait()
                else:
                    notes.append("显卡监控提前结束，记录可能不完整")
    if not gpu.stat().st_size:
        gpu.unlink()
    if not frames.is_file() and not gpu.is_file():
        raise OSError("未生成数据。请检查驱动、进程名、PresentMon 版本或权限")
    return dest, notes
