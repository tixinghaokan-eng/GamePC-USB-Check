"""Deterministic, synthetic first and second runs for practicing the comparison."""
import csv
from pathlib import Path


def fixtures(directory):
    paths = []
    for name, spikes in (("Run-A", {112: 110, 113: 55, 360: 73, 590: 88, 880: 60}),
                         ("Run-B", {360: 43})):
        path = Path(directory)/(name+".csv")
        with path.open("x", newline="", encoding="utf-8") as f:
            writer = csv.writer(f)
            writer.writerow(["Application", "MsBetweenPresents"])
            for i in range(1200):
                writer.writerow(["Demo.exe", spikes.get(i, round(16.67+(i%11-5)*.12, 2))])
        paths.append(path)
    return paths
