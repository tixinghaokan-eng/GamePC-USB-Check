"""Offline analysis of frame intervals. No dependencies or telemetry."""
from __future__ import annotations
import csv
import io
import math
from statistics import fmean, median
from collections import defaultdict
from pathlib import Path

MAX_BYTES = 128 * 1024 * 1024
MAX_ROWS = 500000
INTERVALS = ("msbetweenpresents", "frametimems", "frametime", "frametime(ms)")


def number(s, minimum=0, maximum=1e8):
    try:
        v = float(s.strip().replace(",", "."))
    except (ValueError, TypeError, AttributeError):
        return None
    return v if math.isfinite(v) and minimum <= v <= maximum else None


def rows(path):
    with Path(path).open("rb") as src:
        data = src.read(MAX_BYTES + 1)
    if len(data) > MAX_BYTES:
        raise ValueError("CSV 超过 128 MiB，请缩短录制时间")
    for codec in ("utf-8-sig", "utf-16" if data[:2] in (b"\xff\xfe", b"\xfe\xff") else "gb18030"):
        try:
            text = data.decode(codec)
            break
        except UnicodeError:
            pass
    else:
        raise ValueError("无法识别编码，请另存为 UTF-8 CSV")
    header = text.lstrip().partition("\n")[0]
    delimiter = max(",;\t", key=header.count)
    reader = csv.reader(io.StringIO(text.lstrip()), delimiter=delimiter)
    keys = ["".join(h.lower().split()) for h in next(reader, [])]
    if not keys or len(set(keys)) != len(keys):
        raise ValueError("表头为空或包含重复列")
    for i, fields in enumerate(reader):
        if i >= MAX_ROWS:
            raise ValueError("最多 50 万行，请使用较短的记录")
        if fields:
            yield dict(zip(keys, fields)) if len(fields) == len(keys) else {}


def read_frames(path, process=""):
    groups = defaultdict(list)
    bad = other = 0
    col = None
    for row in rows(path):
        if not row:
            bad += 1
            continue
        if col is None:
            col = next((k for k in INTERVALS if k in row), None)
            if col is None:
                raise ValueError("缺少 MsBetweenPresents 或 FrameTime（毫秒）列")
        app = row.get("application", "").strip().replace("\\", "/").split("/")[-1]
        if process and app and app.casefold() != process.strip().casefold():
            other += 1
            continue
        interval = number(row[col], 0.001, 60000)
        if interval is None:
            bad += 1
            continue
        # Avoid interleaving overlays, multiple instances or different swap chains.
        key = app.casefold(), row.get("processid", ""), row.get("swapchainaddress", "")
        if key not in groups and len(groups) >= 2048:
            raise ValueError("交换链过多，请按进程分别采集")
        groups[key].append(interval)
    if not groups:
        raise ValueError("没有符合条件的帧。检查进程名、列名和采集时段")
    chosen = max(groups, key=lambda key: len(groups[key]))
    values = groups[chosen]
    return values, {"ignored": bad, "excluded": other + sum(map(len, groups.values()))-len(values),
                    "groups": len(groups), "column": col}


def analyze(values, target=60):
    if not 15 <= target <= 500 or not values:
        raise ValueError("目标帧率应为 15–500，帧记录不能为空")
    if not all(math.isfinite(t) and 0 < t <= 60000 for t in values):
        raise ValueError("帧耗时无效")
    ordered = sorted(values)
    count = len(values)
    low_n = (count + 99)//100
    p50 = median(ordered)
    p99 = ordered[(count*99+99)//100-1]
    # Deliberately conservative threshold. It is an indicator, not a root cause.
    threshold = max(2*1000/target, p50*2)
    elapsed = 0.0
    long_frames = 0
    spans = []
    active = False
    for dt in values:
        if dt > threshold:
            long_frames += 1
            if not active:
                spans.append({"start_s": round(elapsed/1000, 3), "peak_ms": dt, "frames": 1})
            else:
                spans[-1]["peak_ms"] = max(spans[-1]["peak_ms"], dt)
                spans[-1]["frames"] += 1
            active = True
        else:
            active = False
        elapsed += dt
    return {"count": count, "seconds": round(elapsed/1000, 3), "target": target,
            "avg_fps": round(1000/fmean(values), 2),
            "low_1_fps": round(1000/fmean(ordered[-low_n:]), 2) if count >= 100 else None,
            "median_ms": round(p50, 3), "p99_ms": round(p99, 3), "peak_ms": ordered[-1],
            "threshold_ms": round(threshold, 3), "slow": long_frames, "events": len(spans),
            "per_minute": round(len(spans)*60000/elapsed, 2),
            "above_50": sum(v > 50 for v in values),
            "worst": sorted(spans, key=lambda s: -s["peak_ms"])[:8]}


def gpu_report(path):
    devices = defaultdict(lambda: defaultdict(list))
    for row in rows(path):
        idx = row.get("index", "0").strip()
        if not idx.isdigit() or len(idx) > 3:
            continue
        for col, alias, maximum in (("utilization.gpu", "load_pct", 100),
                                    ("temperature.gpu", "temp_c", 150),
                                    ("memory.used", "memory_mib", 2000000),
                                    ("power.draw", "power_w", 5000)):
            raw = next((v for k,v in row.items() if k.split("[")[0] == col), None)
            value = number(raw, 0, maximum)
            if value is not None:
                devices[int(idx)][alias].append(value)
    if not devices:
        raise ValueError("未找到可用 GPU 指标。请使用工具生成的 GPU CSV")
    return {str(idx): {k: {"mean": round(fmean(a), 1), "min": min(a), "max": max(a), "n": len(a)}
                       for k, a in cols.items()} for idx, cols in devices.items()}


def line(r):
    low = "样本不足" if r["low_1_fps"] is None else str(r["low_1_fps"])
    return (f'{r["seconds"]:.1f} 秒  ·  {r["count"]} 帧  ·  平均 {r["avg_fps"]:.1f} FPS  ·  1% Low {low}\n'
            f'P99 {r["p99_ms"]:.2f} ms    峰值 {r["peak_ms"]:.2f} ms    超过 50 ms 的帧 {r["above_50"]} 个\n'
            f'长帧门槛 > {r["threshold_ms"]:.2f} ms    连续长帧合并为 {r["events"]} 次    每分钟 {r["per_minute"]:.1f} 次')


def compare(a, b):
    if a["target"] != b["target"]:
        raise ValueError("请使用相同目标帧率")
    suffix = ""
    if min(a["seconds"], b["seconds"]) < 10 or max(a["seconds"], b["seconds"]) > min(a["seconds"], b["seconds"])*1.25:
        suffix = "\n样本太短或时长差异较大，建议保持路线、画质和录制时长一致后再比较。"
    return (f'B 相比 A    平均帧率 {b["avg_fps"]-a["avg_fps"]:+.1f} FPS    '
            f'P99 {b["p99_ms"]-a["p99_ms"]:+.2f} ms    '
            f'每分钟长帧事件 {b["per_minute"]-a["per_minute"]:+.1f} 次'
            f'\n固定 50 ms 门槛下，超时帧从 {a["above_50"]} 个变为 {b["above_50"]} 个。{suffix}')
