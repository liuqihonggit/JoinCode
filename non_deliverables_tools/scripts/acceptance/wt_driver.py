"""参考实现（Claude Code）与 jcc 的终端渲染对比驱动器 —— 两边的窗口都由 Windows Terminal 启动。

为什么不用 tui_driver.py：那个驱动器给 jcc 单开一个 conhost 控制台、走 CONIN$ 投递输入，
是「真机验收」的路径。本脚本要对比的是**用户实际看到的样子**（WT + ConPTY），
且 claude 本身是 Node GUI-less TUI，只有 WT 这一条真实路径。

关键实现点（踩过的坑）：
  - 窗口按类名 CASCADIA_HOSTING_WINDOW_CLASS 枚举；WT 的窗口标题会被应用改（claude→"✳ Claude Code"），
    不能按标题定位。
  - SetForegroundWindow 对非前台进程会静默失败 → 按键发给了别的窗口（实测把 prompt 打进了 claude）。
    必须 AttachThreadInput 到当前前台线程后再抢焦点，并回读 GetForegroundWindow 校验。
  - gdigrab 只抓屏幕：窗口被遮挡就抓错内容，所以 shot 前先置顶；窗口最小化时抓帧会失败。
  - PgUp 在 jcc 的转录里无效（它只认 ↑/↓ 与鼠标），滚动一律用 up/down 键。

用法:
  python wt_driver.py list
  python wt_driver.py shot <hwnd> out.png
  python wt_driver.py keys <hwnd> [down enter ctrl+o up ...]
  python wt_driver.py type <hwnd> "ascii text"
  python wt_driver.py wheel <hwnd> 8          # 正数向上
  python wt_driver.py resize <hwnd> 1600 1030
  python wt_driver.py min|max <hwnd>
  python wt_driver.py close <hwnd>
"""
import ctypes
import os
import subprocess
import sys
import time
from ctypes import wintypes

user32 = ctypes.windll.user32
k32 = ctypes.windll.kernel32
try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)
except Exception:
    pass

WANT_CLASS = "CASCADIA_HOSTING_WINDOW_CLASS"


FFMPEG_SHARED_PATHS = (
    r"D:\tools\ffmpeg\bin\ffmpeg.exe",  # 机器级共享安装（所有项目共用）
)


def _ffmpeg():
    """按 环境变量 → 机器级共享目录 → 仓库内 .xxx/tools → PATH 的顺序解析 ffmpeg。

    共享目录排在工程缓存**之前**：工程内 `.xxx/tools` 可能还留着早期下载的老构建
    （历史上就有过 4.1、**不支持 gdigrab**，截图直接失败），os.walk 的遍历顺序
    不保证，谁先被选中全凭运气 —— 这正是"偶发截图失败"的来源。机器级安装是唯一
    可信来源，只有它缺失时才回落到工程缓存。
    """
    if os.environ.get("JCC_FFMPEG"):
        return os.environ["JCC_FFMPEG"]
    for shared in FFMPEG_SHARED_PATHS:
        if os.path.isfile(shared):
            return shared
    p = os.path.abspath(__file__)
    for _ in range(6):
        p = os.path.dirname(p)
        tools = os.path.join(p, ".xxx", "tools")
        if os.path.isdir(tools):
            for root, _, files in os.walk(tools):
                if "ffmpeg.exe" in files:
                    return os.path.join(root, "ffmpeg.exe")
    return "ffmpeg"


FFMPEG = _ffmpeg()
WM_CLOSE = 0x0010
KEYEVENTF_KEYUP = 0x0002
KEYEVENTF_UNICODE = 0x0004
VK = {"enter": 0x0D, "esc": 0x1B, "tab": 0x09, "down": 0x28, "up": 0x26, "left": 0x25, "right": 0x27,
      "space": 0x20, "backspace": 0x08, "pgup": 0x21, "pgdn": 0x22, "home": 0x24, "end": 0x23}


def windows():
    out = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def cb(h, _):
        if not user32.IsWindowVisible(h):
            return True
        buf = ctypes.create_unicode_buffer(256)
        user32.GetClassNameW(h, buf, 256)
        if buf.value != WANT_CLASS:
            return True
        r = wintypes.RECT()
        user32.GetWindowRect(h, ctypes.byref(r))
        t = ctypes.create_unicode_buffer(256)
        user32.GetWindowTextW(h, t, 256)
        out.append((h, t.value, (r.left, r.top, r.right - r.left, r.bottom - r.top)))
        return True

    user32.EnumWindows(cb, 0)
    return out


def force_focus(h):
    """抢焦点并校验。返回是否真的拿到了前台。"""
    user32.ShowWindow(h, 9)
    fg = user32.GetForegroundWindow()
    tid_fg = user32.GetWindowThreadProcessId(fg, None)
    tid_me = k32.GetCurrentThreadId()
    user32.AttachThreadInput(tid_me, tid_fg, True)
    user32.BringWindowToTop(h)
    user32.SetForegroundWindow(h)
    user32.AttachThreadInput(tid_me, tid_fg, False)
    time.sleep(0.3)
    return user32.GetForegroundWindow() == h


def press(vk, ctrl=False):
    if ctrl:
        user32.keybd_event(0x11, 0, 0, 0)
    user32.keybd_event(vk, 0, 0, 0)
    time.sleep(0.03)
    user32.keybd_event(vk, 0, KEYEVENTF_KEYUP, 0)
    if ctrl:
        user32.keybd_event(0x11, 0, KEYEVENTF_KEYUP, 0)


def type_text(text):
    for ch in text:
        user32.keybd_event(0, ord(ch), KEYEVENTF_UNICODE, 0)
        user32.keybd_event(0, ord(ch), KEYEVENTF_UNICODE | KEYEVENTF_KEYUP, 0)
        time.sleep(0.012)


def shot(h, png):
    # 抓屏前必须确认目标窗口真的在最前，否则抓出来的图会混进别人的像素。
    # 只设 TOPMOST + SWP_NOACTIVATE 不够：当另一个窗口正处于前台时，DWM 依然
    # 会把它画在上面（实测浏览器盖住了终端右半，导致"PgUp 回位误差 50%"的假红）。
    # 所以：抢焦点（带校验）→ 再叠 TOPMOST → 复验前台，最多三轮。
    foreground = False
    for _ in range(3):
        force_focus(h)
        user32.SetWindowPos(h, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010)  # TOPMOST|NOSIZE|NOACTIVATE
        time.sleep(0.45)
        foreground = user32.GetForegroundWindow() == h
        if foreground:
            break
    if not foreground:
        sys.exit("抓屏前没拿到前台：画面可能被别的窗口遮挡，拒绝产出不可信的截图")
    # 取 rect 必须在抬升之后：还原/最大化会改尺寸，早取会按旧矩形裁切
    rc = next(rc for hh, _, rc in windows() if hh == h)
    x, y, w, ht = rc
    subprocess.run([FFMPEG, "-y", "-loglevel", "error", "-f", "gdigrab", "-framerate", "1",
                    "-offset_x", str(x), "-offset_y", str(y), "-video_size", f"{w}x{ht}",
                    "-i", "desktop", "-frames:v", "1", png], check=True)
    print(png)


def main():
    cmd = sys.argv[1]
    if cmd == "list":
        for h, t, rc in windows():
            print(f"hwnd={h} rect={rc} title={t!r}")
        return
    h = int(sys.argv[2])
    if cmd == "close":
        user32.PostMessageW(h, WM_CLOSE, 0, 0)
        return
    if cmd == "min":
        user32.ShowWindow(h, 6)
        return
    if cmd == "max":
        user32.ShowWindow(h, 3)
        time.sleep(0.8)
        return
    if cmd == "resize":
        user32.SetWindowPos(h, 0, 0, 0, int(sys.argv[3]), int(sys.argv[4]), 0x0004 | 0x0010)
        time.sleep(0.8)
        return
    if cmd == "shot":
        shot(h, sys.argv[3])
        return
    ok = force_focus(h)
    print("foreground_ok=", ok)
    if not ok:
        sys.exit("焦点没抢到：按键会打到别的窗口，拒绝继续")
    if cmd == "type":
        type_text(sys.argv[3])
        print("typed", len(sys.argv[3]))
        return
    if cmd == "wheel":
        n = int(sys.argv[3])
        for _ in range(abs(n)):
            user32.mouse_event(0x0800, 0, 0, 120 if n > 0 else -120, 0)
            time.sleep(0.05)
        print("wheel", n)
        return
    for name in sys.argv[3:]:
        if name.startswith("ctrl+") and len(name) == 6:
            press(ord(name[5].upper()), ctrl=True)
        else:
            press(VK[name])
        time.sleep(0.15)
    print("sent", sys.argv[3:])


main()
