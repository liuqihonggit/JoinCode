#!/usr/bin/env python
"""两张 PNG 的像素差异比例（真机断言用 — 不依赖 OCR/读屏）。

用法：python img_diff.py a.png b.png [阈值]
输出：ratio=0.123（差异像素占全屏比例）

为什么需要它：转录页按 PgUp 是否真的滚动了，只能从"画面变了"看出来。
读屏（conhost 属性表）在 WT 窗口里拿不到，OCR 又引入模型误差 ——
逐像素比对是这里唯一无假设的证据：滚动必然改变画面，不滚则逐像素相同。
"""
import os
import subprocess
import sys

DEFAULT_FFMPEG = r"D:\project\w3\.xxx\tools\ffmpeg-gyan\ffmpeg.exe"


def raw_rgb(path):
    ffmpeg = os.environ.get("JCC_FFMPEG") or DEFAULT_FFMPEG
    out = subprocess.run(
        [ffmpeg, "-loglevel", "error", "-i", path, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"],
        capture_output=True, check=True).stdout
    return out


def main():
    a, b = sys.argv[1], sys.argv[2]
    threshold = int(sys.argv[3]) if len(sys.argv) > 3 else 16
    ra, rb = raw_rgb(a), raw_rgb(b)
    if len(ra) != len(rb):
        print("ratio=1.000")
        print("尺寸不同（窗口被改过）", file=sys.stderr)
        return 0
    total = len(ra) // 3
    diff = 0
    for i in range(0, len(ra), 3):
        if (abs(ra[i] - rb[i]) > threshold
                or abs(ra[i + 1] - rb[i + 1]) > threshold
                or abs(ra[i + 2] - rb[i + 2]) > threshold):
            diff += 1
    print(f"ratio={diff / total:.3f}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
