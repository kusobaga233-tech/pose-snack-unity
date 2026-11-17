# -*- coding: utf-8 -*-
"""
设备验收：只读 adb 日志，按判据输出 PASS/FAIL 表。

用法：
  python tools/device-accept.py            # 读当前缓冲区（最近 2000 行）
  python tools/device-accept.py --follow 60 # 跟随 60 秒再判定

判据来源：M7 Boot 六步 + M8 遥控器导航 + 体感帧链路（[3b]/[3c]/[4b]/[4x]/[4e]/[4d]）
只做 `adb logcat -d`（或 -v time 跟随），不写设备、不清缓冲区、不注入输入。
"""
from __future__ import annotations

import argparse
import re
import subprocess
import sys
import time

sys.stdout.reconfigure(encoding="utf-8", errors="replace")

ADB = r"D:\platform-tools\adb.exe"
PKG = "com.youdoo.posesnack"

CHECKS = [
    ("Boot 装配",        r"\[Boot\] GameBootstrap 已装配常驻宿主"),
    ("中文字体",          r"\[UI\] 中文字体：(?P<font>[^·]+)"),
    ("遥控器导航就绪",     r"\[UI\] 遥控器导航：屏幕 (?P<screens>\d+) 个"),
    ("开发键盘已裁掉",     r"开发键盘=关"),
    ("帧服务连接",        r"\[3b\] Frame service connected"),
    ("帧回调注册成功",     r"\[3c\] RegisterFrameCallback returned True"),
    ("model 选择成功",    r"\[3d\]|Applied model selection"),
    ("sink READY",       r"\[4b\].*sink is READY"),
    ("检测到人",          r"\[4x\] FIRST person detected"),
    ("骨骼批次",          r"\[4e\] FIRST multi-person skeleton batch"),
    ("光标样本",          r"\[4d\] FIRST valid cursor sample"),
    ("开始启动",          r"\[Boot\] 开始启动"),
    ("摄像头就绪②",       r"\[Boot\] ② 摄像头已连上"),
    ("识别库③",          r"\[Boot\] ③"),
    ("运行时④",          r"\[Boot\] ④"),
    ("模型⑤",            r"\[Boot\] ⑤"),
    ("人数⑥",            r"\[Boot\] ⑥"),
    ("开局",             r"\[Boot\] (开局|开打|进入对局|开始对局)"),
    ("握手势/自动开局",    r"举手|RaiseConfirmed|ForceStart"),
    ("OK 输入",          r"\[UI\] OK 输入已收到"),
    ("D-pad 输入",       r"\[UI\] D-pad 输入来自"),
    ("Back 输入",        r"\[UI\] Back 输入已收到"),
    ("暂停",             r"\[UI\].*暂停|暂停层"),
    ("逻辑视口",          r"\[UI\] 逻辑视口 (?P<vp>[\d.]+x[\d.]+)（设备 (?P<dev>[\d.]+x[\d.]+)）"),
    ("无 kotlin 崩溃",    r"^(?!.*NoClassDefFoundError).*$"),
]

NEGATIVE = [
    ("NoClassDefFoundError", r"NoClassDefFoundError"),
    ("AndroidServerInfo 初始化失败", r"AndroidServerInfo初始化失败"),
    ("bridge NOT ready", r"\[\d+b\]|bridge NOT ready"),
    ("已取消启动", r"\[Boot\] 已取消启动"),
]


def adb(*args: str) -> str:
    try:
        out = subprocess.run([ADB, *args], capture_output=True, timeout=60)
        return out.stdout.decode("utf-8", "replace") + out.stderr.decode("utf-8", "replace")
    except Exception as e:  # noqa: BLE001
        return f"<adb failed: {e}>"


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--follow", type=int, default=0, help="先跟随 N 秒再判定")
    args = ap.parse_args()

    if args.follow:
        print(f"following logcat for {args.follow}s ... (read-only)")
        subprocess.Popen([ADB, "logcat", "-v", "time", "-s", "Tuanjie:I"],
                         stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        time.sleep(args.follow)

    log = adb("logcat", "-d", "-s", "Tuanjie:I")
    lines = log.splitlines()
    pid = adb("shell", "pidof", PKG).strip()
    print(f"buffer: {len(lines)} lines · app pid: {pid or '<not running>'}")

    vp = dev = None
    print("\n=== 判据 ===")
    for name, pat in CHECKS:
        if name == "无 kotlin 崩溃":
            continue
        hit = None
        for ln in reversed(lines):
            m = re.search(pat, ln)
            if m:
                hit = m
                break
        if name == "逻辑视口" and hit:
            vp, dev = hit.group("vp"), hit.group("dev")
            print(f"  PASS  {name:<16} {vp}  (设备 {dev})")
            continue
        if name == "中文字体" and hit:
            print(f"  PASS  {name:<16} {hit.group('font').strip()}")
            continue
        if name == "遥控器导航就绪" and hit:
            print(f"  PASS  {name:<16} {hit.group('screens')} 屏")
            continue
        print(f"  {'PASS' if hit else '----'}  {name}")

    print("\n=== 反例（出现即问题）===")
    for name, pat in NEGATIVE:
        n = sum(1 for ln in lines if re.search(pat, ln))
        print(f"  {'WARN' if n else 'OK  '}  {name:<28} 命中 {n} 次")

    print("\n=== 4K 检查 ===")
    size = adb("shell", "wm", "size").strip()
    modes = adb("shell", "dumpsys", "display").count("3840")
    print(f"  display: {size.replace(chr(10), ' ')}")
    print(f"  3840 出现次数(display dump): {modes}  → {'支持/出现过 4K' if modes else '无 4K 模式，硬性测不了'}")
    if vp:
        print(f"  app 逻辑视口: {vp} · 设备: {dev}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
