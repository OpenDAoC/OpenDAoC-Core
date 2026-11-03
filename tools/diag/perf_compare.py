#!/usr/bin/env python3
"""Compare two /diag perf captures (Perf_*.jsonl): before and after a change, or two servers.

    python tools/diag/perf_compare.py BEFORE.jsonl AFTER.jsonl [--top 25]

Prints the session health, what the slow ticks were (GC or not, which steps), the perf counters and
API routes per minute side by side, and the allocation per tick step. Rates are per minute or per
second so captures of different lengths compare. Older captures without slow_tick records or
allocation fields still work: those rows are left out or read "-".
"""
import argparse
import json
import statistics
import sys
from collections import Counter


def load(path):
    capture = {"path": path, "start": {}, "summary": {}, "samples": [], "slow": []}
    with open(path, encoding="utf-8") as lines:
        for line in lines:
            line = line.strip()
            if not line:
                continue
            try:
                record = json.loads(line)
            except json.JSONDecodeError:
                continue  # a capture cut off mid-line
            kind = record.get("type")
            if kind == "session_start":
                capture["start"] = record
            elif kind == "session_summary":
                capture["summary"] = record
            elif kind == "sample":
                capture["samples"].append(record)
            elif kind == "slow_tick":
                capture["slow"].append(record)
    seconds = capture["summary"].get("durationSeconds") or len(capture["samples"]) or 1
    capture["minutes"] = max(seconds / 60.0, 1 / 60.0)
    return capture


def mean(values):
    values = [v for v in values if v is not None]
    return statistics.fmean(values) if values else None


def fmt(value, digits=1):
    if value is None:
        return "-"
    if isinstance(value, str):
        return value
    if abs(value) >= 1e9:
        return f"{value / 1e9:.2f}G"
    if abs(value) >= 1e6:
        return f"{value / 1e6:.1f}M"
    if abs(value) >= 1e4:
        return f"{value / 1e3:.1f}k"
    return f"{value:.{digits}f}"


def change(before, after):
    if before is None or after is None or isinstance(before, str) or isinstance(after, str):
        return ""
    if before == 0:
        return "" if after == 0 else "new"
    return f"{(after - before) / abs(before) * 100:+.0f}%"


def table(title, rows, headers=("", "before", "after", "change")):
    print(f"\n== {title} ==")
    if not rows:
        print("  (nothing)")
        return
    width = max(len(str(row[0])) for row in rows + [headers])
    print(f"  {headers[0]:<{width}}  {headers[1]:>10}  {headers[2]:>10}  {headers[3]:>8}")
    for name, before, after in rows:
        print(f"  {name:<{width}}  {fmt(before):>10}  {fmt(after):>10}  {change(before, after):>8}")


def health(capture):
    summary, samples, minutes = capture["summary"], capture["samples"], capture["minutes"]
    window = summary.get("tickWindow") or {}
    ticks = window.get("ticks") or 0
    lock = summary.get("monitorLockContention")
    gc = summary.get("gcCount") or {}
    thread_pool = [s.get("threadPool") or {} for s in samples]
    return {
        "build": capture["start"].get("build", "-"),
        "players online": summary.get("playersOnlineAtEnd"),
        "TPS": summary.get("tps"),
        "tick avg ms": window.get("avgMs"),
        "tick p95 ms": window.get("p95Ms"),
        "tick p99 ms": window.get("p99Ms"),
        "tick max ms": window.get("maxMs"),
        "over budget %": window.get("overBudgetTicks", 0) / ticks * 100 if ticks else None,
        "GC pause %": summary.get("gcPausePct"),
        "gen0 / min": gc.get("gen0", 0) / minutes if gc else None,
        "gen1 / min": gc.get("gen1", 0) / minutes if gc else None,
        "gen2 / min": gc.get("gen2", 0) / minutes if gc else None,
        "alloc MB/s": mean([s.get("allocatedBytesPerSec") for s in samples]) / 1e6 if samples else None,
        "heap GB": mean([s.get("gcHeapSizeBytes") for s in samples]) / 1e9 if samples else None,
        "CPU %": mean([s.get("cpuRatePct") for s in samples]),
        "lock contention / s": lock / (minutes * 60) if lock is not None else None,
        "threadpool queue delay ms": mean([t.get("queueDelayMs") for t in thread_pool]),
        "threadpool queued": mean([t.get("queuedWorkItems") for t in thread_pool]),
    }


def gc_pause(sample):
    return sample.get("gcPauseDeltaMs") or 0


def slow_ticks(capture):
    """How many over-budget ticks had a GC in them: from slow_tick records, else per sample."""
    if capture["slow"]:
        ticks = [record.get("tick") or {} for record in capture["slow"]]
        with_gc = sum(1 for tick in ticks if (tick.get("gcPauseMs") or 0) + (tick.get("waitGcPauseMs") or 0) > 0)
        steps = Counter()
        for tick in ticks:
            for step in (tick.get("steps") or [])[:1]:
                steps[step.get("step")] += 1
        return len(ticks), with_gc, steps
    over = with_gc = 0
    for sample in capture["samples"]:
        count = (sample.get("tickWindow") or {}).get("overBudgetTicks") or 0
        over += count
        if gc_pause(sample) > 0:
            with_gc += count
    return over, with_gc, Counter()


def counters(capture):
    found = {}
    for counter in capture["summary"].get("countersByTotalMs") or []:
        found[counter["id"]] = counter
    # The summary lists only the top 20: add every counter seen in the samples.
    totals = {}
    for sample in capture["samples"]:
        for counter in sample.get("counters") or []:
            entry = totals.setdefault(counter["id"], {"totalMs": 0.0, "count": 0, "maxMs": 0.0, "allocatedBytes": None})
            entry["totalMs"] += counter.get("totalMs") or 0
            entry["count"] += counter.get("count") or 0
            entry["maxMs"] = max(entry["maxMs"], counter.get("maxMs") or 0)
            if counter.get("allocatedBytes") is not None:
                entry["allocatedBytes"] = (entry["allocatedBytes"] or 0) + counter["allocatedBytes"]
    for counter_id, entry in totals.items():
        found.setdefault(counter_id, entry)
        if found[counter_id].get("allocatedBytes") is None:
            found[counter_id]["allocatedBytes"] = entry["allocatedBytes"]
    return found


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("before")
    parser.add_argument("after")
    parser.add_argument("--top", type=int, default=25, help="rows per table (default 25)")
    args = parser.parse_args()

    a, b = load(args.before), load(args.after)
    print(f"before: {a['path']} ({a['minutes']:.1f} min)")
    print(f"after:  {b['path']} ({b['minutes']:.1f} min)")

    ha, hb = health(a), health(b)
    table("Health", [(name, ha[name], hb[name]) for name in ha])

    over_a, gc_a, steps_a = slow_ticks(a)
    over_b, gc_b, steps_b = slow_ticks(b)
    rows = [
        ("over budget / min", over_a / a["minutes"], over_b / b["minutes"]),
        ("  with a GC / min", gc_a / a["minutes"], gc_b / b["minutes"]),
        ("  without / min", (over_a - gc_a) / a["minutes"], (over_b - gc_b) / b["minutes"]),
    ]
    for step in sorted(set(steps_a) | set(steps_b), key=lambda s: -(steps_a[s] + steps_b[s]))[: args.top]:
        rows.append((f"  slowest step {step} / min", steps_a[step] / a["minutes"], steps_b[step] / b["minutes"]))
    table("Slow ticks", rows)

    ca, cb = counters(a), counters(b)
    ids = sorted(set(ca) | set(cb), key=lambda i: -max((ca.get(i) or {}).get("totalMs", 0) / a["minutes"],
                                                      (cb.get(i) or {}).get("totalMs", 0) / b["minutes"]))
    def per_minute(found, counter_id, field, minutes):
        value = (found.get(counter_id) or {}).get(field)
        return None if value is None else value / minutes
    table("Counters: ms per minute", [(i, per_minute(ca, i, "totalMs", a["minutes"]), per_minute(cb, i, "totalMs", b["minutes"])) for i in ids[: args.top]])
    table("Counters: max ms", [(i, (ca.get(i) or {}).get("maxMs"), (cb.get(i) or {}).get("maxMs")) for i in ids[: args.top]])
    allocating = [i for i in ids if (ca.get(i) or {}).get("allocatedBytes") or (cb.get(i) or {}).get("allocatedBytes")]
    table("Counters: MB allocated per minute (the timing thread's)",
          [(i, (per_minute(ca, i, "allocatedBytes", a["minutes"]) or 0) / 1e6 if ca.get(i) else None,
            (per_minute(cb, i, "allocatedBytes", b["minutes"]) or 0) / 1e6 if cb.get(i) else None) for i in allocating[: args.top]])

    steps = {}
    for which, capture in ((0, a), (1, b)):
        for step in capture["summary"].get("loopAllocByStep") or []:
            steps.setdefault(step["step"], [None, None])[which] = step["bytes"] / capture["minutes"] / 1e6
    table("Tick steps: MB allocated per minute",
          sorted(((name, v[0], v[1]) for name, v in steps.items()), key=lambda r: -max(r[1] or 0, r[2] or 0))[: args.top])

    api_a = a["summary"].get("apiEndpointRequests") or {}
    api_b = b["summary"].get("apiEndpointRequests") or {}
    routes = sorted(set(api_a) | set(api_b), key=lambda r: -max((api_a.get(r) or {}).get("count", 0) / a["minutes"],
                                                               (api_b.get(r) or {}).get("count", 0) / b["minutes"]))[: args.top]
    def api(found, route, field, minutes=None):
        value = (found.get(route) or {}).get(field)
        return None if value is None else (value / minutes if minutes else value)
    table("API: calls per minute", [(r, api(api_a, r, "count", a["minutes"]), api(api_b, r, "count", b["minutes"])) for r in routes])
    table("API: average ms", [(r, api(api_a, r, "averageMs"), api(api_b, r, "averageMs")) for r in routes])
    table("API: reply KB per minute", [(r, (api(api_a, r, "totalBytes", a["minutes"]) or 0) / 1e3 if "totalBytes" in (api_a.get(r) or {}) else None,
                                        (api(api_b, r, "totalBytes", b["minutes"]) or 0) / 1e3 if "totalBytes" in (api_b.get(r) or {}) else None) for r in routes])
    return 0


if __name__ == "__main__":
    sys.exit(main())
