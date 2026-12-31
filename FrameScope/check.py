"""CLI and GUI for the same offline calculations."""
import argparse
import csv
import json
from pathlib import Path
import sys
import tempfile
from metrics import read_frames, analyze, line, compare, gpu_report


def load(path, process="", target=60):
    values, meta = read_frames(path, process)
    return analyze(values, target) | meta, values


def summary(reports, sensors):
    sections = []
    for name, r in reports.items():
        sections.append(f'记录 {name}    ·    {r["groups"]} 个候选组，跳过 {r["ignored"]} 行，排除其他组 {r["excluded"]} 行\n'+line(r))
        if r["worst"]:
            sections.append("长帧位置（有效帧累计时间）   " + "    ".join(
                f'{item["start_s"]:.2f}s / {item["peak_ms"]:.1f}ms' for item in r["worst"][:4]))
    if len(reports) == 2:
        sections.append(compare(reports["A"], reports["B"]))
    for name, cards in sensors.items():
        for idx, stats in cards.items():
            desc = []
            for key, label, unit in (("load_pct","占用","%"),("temp_c","温度","°C"),
                                     ("memory_mib","显存"," MiB"), ("power_w","功耗"," W")):
                if key in stats:
                    item = stats[key]
                    desc.append(f'{label} {item["mean"]:.1f} / {item["max"]:g}{unit}')
            sections.append(f'{name} · GPU {idx}  平均 / 峰值    '+"    ".join(desc))
    if sensors:
        sections.append("GPU 是整卡采样，短暂的尖峰可能被遗漏。没有逐帧记录时无法从显卡占用推算 FPS。")
    if reports:
        sections.append("平均 FPS 越高越好，P99 帧耗时越低越好。重复同一段路线，比较卡顿位置和次数，避免只看平均值。")
    return "\n\n".join(sections)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("files", nargs="*", type=Path)
    parser.add_argument("--process", default="")
    parser.add_argument("--target", type=int, default=60)
    parser.add_argument("--gpu", type=Path)
    parser.add_argument("--demo", action="store_true")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    if not args.files and not args.gpu and not args.demo:
        if args.json:
            parser.error("请提供一个 CSV 文件或 --demo")
        from window import start
        return start()
    if len(args.files) > 2 or (args.files and args.demo):
        parser.error("请使用一至两个 CSV，或单独使用 --demo")
    with tempfile.TemporaryDirectory() as temp:
        if args.demo:
            from demo import fixtures
            args.files = fixtures(temp)
        reports = {tag: load(path,args.process,args.target)[0] for tag,path in zip("AB",args.files)}
        cards = {"A": gpu_report(args.gpu)} if args.gpu else {}
        if args.json:
            print(json.dumps({"synthetic":args.demo, "frames":reports,"gpu":cards}, indent=2))
        else:
            if args.demo:
                print("演示数据 · 两次运行均为模拟\n")
            print(summary(reports,cards))


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, csv.Error) as e:
        sys.exit(str(e))
