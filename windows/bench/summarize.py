"""Print Markdown summaries from benchmark.ps1 stage markers and process samples."""

import argparse
import csv
from collections import defaultdict
from pathlib import Path
from statistics import median


def load(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


def three(values):
    if not values:
        return "—"
    return f"{median(values):.1f} ({min(values):.1f}–{max(values):.1f})"


def report(directory):
    stages = load(directory / "stages.csv")
    samples = load(directory / "samples.csv")
    events = defaultdict(dict)
    for row in stages:
        events[row["variant"], int(row["trial"])][row["phase"]] = int(row["unix_ms"])

    roots = {"native": "Mantis.Desktop.exe", "legacy": "Mantis.exe"}
    phases = [
        ("start", "idle", "Avvio"), ("idle", "open", "Riposo"), ("open", "result", "Apertura torneo"),
        ("result", "standings", "Registrazione risultato"), ("standings", "closing", "Classifica"),
        ("reopen", "end", "Riapertura"),
    ]
    print("| Versione | Finestra operativa in secondi, mediana (min–max) | Prove |")
    print("| --- | ---: | ---: |")
    for variant, label in [("legacy", "Mantis 2.0.6"), ("native", "Prototipo WPF")]:
        times = [(e["idle"] - e["start"]) / 1000 for (app, _), e in events.items() if app == variant]
        print(f"| {label} | {three(times)} | {len(times)} |")

    print("\n| Fase | Privata residente 2.0.6 | Privata residente WPF | Private Bytes 2.0.6 | Private Bytes WPF |")
    print("| --- | ---: | ---: | ---: | ---: |")
    for beginning, ending, label in phases:
        results = []
        for metric in ("private_ws", "private_bytes"):
            for variant in ("legacy", "native"):
                maxima = []
                for (app, _), event in events.items():
                    if app != variant:
                        continue
                    by_instant = defaultdict(int)
                    for sample in samples:
                        t = int(sample["unix_ms"])
                        if sample["root"] == roots[variant] and event[beginning] <= t < event[ending]:
                            by_instant[t] += int(sample[metric])
                    if by_instant:
                        maxima.append(max(by_instant.values()) / 2**20)
                results.append(f"{three(maxima)} [{len(maxima)}]")
        print(f"| {label} | {' | '.join(results)} |")

    print("\n| Processo | PID distinti | Massimo privata residente MiB | Massimo Private Bytes MiB |")
    print("| --- | ---: | ---: | ---: |")
    groups = defaultdict(list)
    for sample in samples:
        groups[sample["process"]].append(sample)
    for name, rows in sorted(groups.items()):
        metrics = [max(int(r[key]) for r in rows) / 2**20 for key in ("private_ws", "private_bytes")]
        print(f"| `{name}` | {len({r['pid'] for r in rows})} | {metrics[0]:.1f} | {metrics[1]:.1f} |")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    report(parser.parse_args().directory)
