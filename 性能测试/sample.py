"""
LinguaLite 进程资源采样器（Windows / Python 3.x，仅用标准库 + ctypes）。

指标口径：
  private_ws_mb  私有工作集 = 任务管理器「内存」列（PROCESS_MEMORY_COUNTERS_EX2.PrivateWorkingSetSize）
  ws_mb          总工作集（含共享的 .NET/WPF/系统 DLL）
  commit_mb      私有提交 = Get-Process.PrivateMemorySize64
  peak_ws_mb     启动以来峰值工作集
  cpu_pct        整机 CPU 百分比（ΔCPU 时间 / Δ墙钟 / 逻辑处理器数 × 100）
  cpu_cores      等效占用核心数（ΔCPU 时间 / Δ墙钟）
  threads/handles 线程数与句柄数（泄漏观察）

用法：
  python sample.py --pids 1234,5678 --out result.csv --interval 1.0 --duration 120
                   --scenario scenario.txt --stop stop.flag

scenario.txt：随时写入当前场景名，采样器每行读取并打标签。
stop.flag：出现即停止采样。
"""
import argparse
import csv
import ctypes
import json
import math
import os
import statistics
import sys
import time
from ctypes import Structure, byref, c_long, c_size_t, c_ulonglong, sizeof
from ctypes import wintypes
from datetime import datetime

# ---------------------------------------------------------------- Win32 定义
PROCESS_QUERY_INFORMATION = 0x0400
PROCESS_VM_READ = 0x0010
TH32CS_SNAPTHREAD = 0x00000004
INVALID_HANDLE_VALUE = ctypes.c_void_p(-1).value

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
psapi = ctypes.WinDLL("psapi", use_last_error=True)


class PROCESS_MEMORY_COUNTERS_EX2(Structure):
    _fields_ = [
        ("cb", wintypes.DWORD),
        ("PageFaultCount", wintypes.DWORD),
        ("PeakWorkingSetSize", c_size_t),
        ("WorkingSetSize", c_size_t),
        ("QuotaPeakPagedPoolUsage", c_size_t),
        ("QuotaPagedPoolUsage", c_size_t),
        ("QuotaPeakNonPagedPoolUsage", c_size_t),
        ("QuotaNonPagedPoolUsage", c_size_t),
        ("PagefileUsage", c_size_t),
        ("PeakPagefileUsage", c_size_t),
        ("PrivateUsage", c_size_t),
        ("PrivateWorkingSetSize", c_size_t),
        ("Reserved", c_ulonglong),
    ]


class FILETIME(Structure):
    _fields_ = [("dwLowDateTime", wintypes.DWORD),
                ("dwHighDateTime", wintypes.DWORD)]


class THREADENTRY32(Structure):
    _fields_ = [
        ("dwSize", wintypes.DWORD),
        ("cntUsage", wintypes.DWORD),
        ("th32ThreadID", wintypes.DWORD),
        ("th32OwnerProcessID", wintypes.DWORD),
        ("tpBasePri", c_long),
        ("tpDeltaPri", c_long),
        ("dwFlags", wintypes.DWORD),
    ]


k32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
k32.OpenProcess.restype = wintypes.HANDLE
k32.CloseHandle.argtypes = [wintypes.HANDLE]
k32.GetProcessTimes.argtypes = [wintypes.HANDLE] + [ctypes.POINTER(FILETIME)] * 4
k32.GetProcessTimes.restype = wintypes.BOOL
k32.GetProcessHandleCount.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
k32.GetProcessHandleCount.restype = wintypes.BOOL
k32.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
k32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
k32.Thread32First.argtypes = [wintypes.HANDLE, ctypes.POINTER(THREADENTRY32)]
k32.Thread32First.restype = wintypes.BOOL
k32.Thread32Next.argtypes = [wintypes.HANDLE, ctypes.POINTER(THREADENTRY32)]
k32.Thread32Next.restype = wintypes.BOOL
psapi.GetProcessMemoryInfo.argtypes = [wintypes.HANDLE,
                                       ctypes.POINTER(PROCESS_MEMORY_COUNTERS_EX2),
                                       wintypes.DWORD]
psapi.GetProcessMemoryInfo.restype = wintypes.BOOL

MB = 1024.0 * 1024.0
LOGICAL_CPUS = os.cpu_count() or 1


def ft_seconds(ft):
    raw = (ft.dwHighDateTime << 32) | ft.dwLowDateTime
    return raw * 1e-7


class Target:
    def __init__(self, pid):
        self.pid = pid
        self.handle = k32.OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ,
                                      False, pid)
        if not self.handle:
            raise OSError(ctypes.get_last_error(), f"OpenProcess({pid}) 失败")
        self.prev_cpu = None
        self.prev_wall = None
        self.alive = True

    def read(self):
        m = PROCESS_MEMORY_COUNTERS_EX2()
        m.cb = sizeof(m)
        ok = psapi.GetProcessMemoryInfo(self.handle, byref(m), sizeof(m))
        if not ok:
            self.alive = False
            return None

        creation, exit_t, kernel, user = FILETIME(), FILETIME(), FILETIME(), FILETIME()
        if not k32.GetProcessTimes(self.handle, byref(creation), byref(exit_t),
                                   byref(kernel), byref(user)):
            self.alive = False
            return None
        cpu_total = ft_seconds(kernel) + ft_seconds(user)
        wall = time.perf_counter()

        handles = wintypes.DWORD(0)
        k32.GetProcessHandleCount(self.handle, byref(handles))

        threads = 0
        snap = k32.CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0)
        if snap != INVALID_HANDLE_VALUE:
            try:
                te = THREADENTRY32()
                te.dwSize = sizeof(te)
                if k32.Thread32First(snap, byref(te)):
                    while True:
                        if te.th32OwnerProcessID == self.pid:
                            threads += 1
                        if not k32.Thread32Next(snap, byref(te)):
                            break
            finally:
                k32.CloseHandle(snap)

        cpu_pct = cpu_cores = None
        if self.prev_cpu is not None:
            d_cpu = cpu_total - self.prev_cpu
            d_wall = wall - self.prev_wall
            if d_wall > 0 and d_cpu >= 0:
                cpu_cores = d_cpu / d_wall
                cpu_pct = cpu_cores / LOGICAL_CPUS * 100.0
        self.prev_cpu, self.prev_wall = cpu_total, wall

        return {
            "private_ws_mb": m.PrivateWorkingSetSize / MB,
            "ws_mb": m.WorkingSetSize / MB,
            "commit_mb": m.PrivateUsage / MB,
            "peak_ws_mb": m.PeakWorkingSetSize / MB,
            "peak_commit_mb": m.PeakPagefileUsage / MB,
            "pagefile_mb": m.PagefileUsage / MB,
            "cpu_pct": cpu_pct,
            "cpu_cores": cpu_cores,
            "threads": threads,
            "handles": handles.value,
        }

    def close(self):
        if self.handle:
            k32.CloseHandle(self.handle)
            self.handle = None


FIELDS = ["ts", "scenario", "pid", "private_ws_mb", "ws_mb", "commit_mb",
          "peak_ws_mb", "peak_commit_mb", "pagefile_mb",
          "cpu_pct", "cpu_cores", "threads", "handles"]


def read_scenario(path):
    try:
        with open(path, "r", encoding="utf-8") as f:
            return f.read().strip() or "unlabeled"
    except OSError:
        return "unlabeled"


def summarize(rows):
    by_scenario = {}
    for r in rows:
        by_scenario.setdefault(r["scenario"], []).append(r)
    out = {}
    for name, items in by_scenario.items():
        by_pid = {}
        for r in items:
            by_pid.setdefault(r["pid"], []).append(r)
        pids = {}
        for pid, rs in by_pid.items():
            def stat(key):
                vals = [r[key] for r in rs if r[key] is not None]
                if not vals:
                    return None
                s = sorted(vals)
                p95 = s[min(len(s) - 1, int(math.ceil(len(s) * 0.95)) - 1)]
                return {"min": round(min(vals), 2), "mean": round(statistics.fmean(vals), 2),
                        "max": round(max(vals), 2), "p95": round(p95, 2)}
            pids[str(pid)] = {
                "samples": len(rs),
                "private_ws_mb": stat("private_ws_mb"),
                "ws_mb": stat("ws_mb"),
                "commit_mb": stat("commit_mb"),
                "peak_ws_mb": stat("peak_ws_mb"),
                "cpu_pct": stat("cpu_pct"),
                "cpu_cores": stat("cpu_cores"),
                "threads": stat("threads"),
                "handles": stat("handles"),
                "first_private_ws_mb": round(rs[0]["private_ws_mb"], 2),
                "last_private_ws_mb": round(rs[-1]["private_ws_mb"], 2),
            }
        out[name] = pids
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--pids", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--interval", type=float, default=1.0)
    ap.add_argument("--duration", type=float, default=0,
                    help="0 = 一直采样到 stop 文件出现")
    ap.add_argument("--scenario", default="")
    ap.add_argument("--stop", default="")
    ap.add_argument("--summary", default="")
    args = ap.parse_args()

    pids = [int(x) for x in args.pids.split(",") if x.strip()]
    targets = {pid: Target(pid) for pid in pids}

    rows = []
    started = time.perf_counter()
    with open(args.out, "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=FIELDS)
        w.writeheader()
        f.flush()
        while True:
            now = datetime.now().strftime("%H:%M:%S.%f")[:-3]
            scenario = read_scenario(args.scenario) if args.scenario else "unlabeled"
            for pid, t in targets.items():
                d = t.read()
                if d is None:
                    continue
                row = {"ts": now, "scenario": scenario, "pid": pid}
                for k in FIELDS[3:]:
                    v = d[k]
                    row[k] = "" if v is None else (round(v, 3) if isinstance(v, float) else v)
                w.writerow(row)
                rows.append({**row, "cpu_pct": d["cpu_pct"], "cpu_cores": d["cpu_cores"]})
            f.flush()

            if args.stop and os.path.exists(args.stop):
                break
            if args.duration and (time.perf_counter() - started) >= args.duration:
                break
            time.sleep(args.interval)

    for t in targets.values():
        t.close()

    summary = summarize(rows)
    dest = args.summary or (os.path.splitext(args.out)[0] + ".summary.json")
    with open(dest, "w", encoding="utf-8") as f:
        json.dump({"logical_cpus": LOGICAL_CPUS, "interval_s": args.interval,
                   "samples": len(rows), "scenarios": summary},
                  f, ensure_ascii=False, indent=2)
    print(json.dumps({"csv": args.out, "summary": dest,
                      "rows": len(rows), "logical_cpus": LOGICAL_CPUS},
                     ensure_ascii=False))


if __name__ == "__main__":
    main()
