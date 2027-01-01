"""TASK175 真机 TUI 驱动器 — 在独立控制台窗口启动 jcc，投递真实键鼠消息、截图与屏幕缓冲取证。

为什么需要它：合成鼠标记录不会被 conhost 转成 VT 输入序列，TUI 走原始 VT 输入泵，
所以鼠标必须直接写 SGR 序列（DEC 1006）；键盘则写 CONIN$ 的 INPUT_RECORD。
「调用同一个方法」不算证据——本驱动器全程操作真实 exe 窗口，不经过单元测试替身。

关键实现点（防回归）：
  - SGR 终点符：无按钮移动 b=35 必须发 'M'，发 'm' 会被解析成 Release（hover 失效）；
  - attr/bg 子命令直接读屏幕缓冲字符属性，客观取证下划线/背景色，不依赖截图时机。

用法: python tui_driver.py <子命令> ...
  launch [--cols 140 --lines 45] [--cwd DIR] [--env K=V]... -- <jcc 参数...>  开窗口启动 TUI
  type "文本"          逐字符投递
  key enter|esc|tab|ctrl+o|ctrl+c|up|down|...   投递按键
  click COL ROW        投递鼠标点击（字符坐标，0 起）
  hover COL ROW        只移动鼠标（验证下划线 hover）
  wheel COL ROW N      滚轮（N>0 向上）
  shot out.png         抓一帧（FFmpeg gdigrab）
  record out.mkv SECS  录制 SECS 秒（FFV1 无损）
  attr ROW [WIDTH]     读屏幕缓冲行文本 + 下划线属性位（0x8000）
  bg ROW [WIDTH]       读屏幕缓冲行背景色索引（验证展开块底色；注意 4bit 量化）
  px X Y               采样屏幕像素 → "r,g,b"（验证底色差异的唯一可靠手段）
  place / kill         定位窗口 / 关闭窗口

定位：窗口按 .xxx/tui/pid.txt 里的进程 ID 找（TUI 会自行改控制台标题）。
工作目录：默认工程根/.xxx/tui，可用 JCC_TUI_WORK 覆盖。
依赖：仓库内 .xxx/tools/ffmpeg-gyan/ffmpeg.exe（带 gdigrab）；Windows Console API。
退出：子命令失败以非零码退出并打印原因。
"""
import argparse
import ctypes
import os
import subprocess
import sys
import unicodedata
import time
from ctypes import wintypes
from pathlib import Path

def _find_repo() -> Path:
    """从脚本位置向上找含 .git 的工程根（适配本目录被提升为交付脚本后的新层级）。"""
    p = Path(__file__).resolve()
    for candidate in (p.parent, *p.parents):
        if (candidate / ".git").exists():
            return candidate
    return p.parents[2]


REPO = Path(os.environ.get("JCC_REPO", str(_find_repo())))
WORK = Path(os.environ.get("JCC_TUI_WORK", str(REPO / ".xxx" / "tui")))
def _ffmpeg():
    """环境变量 → 机器级共享安装 → 工程内 .xxx/tools（兼容）→ PATH。

    共享目录排在工程缓存之前：工程内可能留着早期下载的老构建（历史上是 4.1，
    没有 gdigrab，截图必失败），rglob 选到哪一份全凭运气。
    """
    if os.environ.get("JCC_FFMPEG"):
        return os.environ["JCC_FFMPEG"]
    shared = Path(r"D:\tools\ffmpeg\bin\ffmpeg.exe")
    if shared.is_file():
        return str(shared)
    local = next(iter((REPO / ".xxx" / "tools").rglob("ffmpeg.exe")), None)
    return str(local) if local else "ffmpeg"


FFMPEG = _ffmpeg()
user32 = ctypes.windll.user32
WM_KEYDOWN, WM_KEYUP, WM_CHAR = 0x100, 0x101, 0x102
WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP = 0x200, 0x201, 0x202
WM_RBUTTONDOWN, WM_RBUTTONUP = 0x204, 0x205
VK = {"enter": 0x0D, "esc": 0x1B, "tab": 0x09, "up": 0x26, "down": 0x28, "left": 0x25, "right": 0x27,
      "backspace": 0x08, "delete": 0x2E, "home": 0x24, "end": 0x23, "pgup": 0x21, "pgdn": 0x22, "space": 0x20}
VK.update({f"f{i}": 0x6F + i for i in range(1, 13)})


def console_pid() -> int:
    p = WORK / "pid.txt"
    return int(p.read_text(encoding="utf-8")) if p.exists() else 0


def input_console_pid() -> int:
    """按键/读屏要附加的控制台：WT 模式取批处理记下的 cmd PID，其余模式与窗口所有者同一个。"""
    p = WORK / "console-pid.txt"
    return int(p.read_text(encoding="utf-8").strip()) if p.exists() else console_pid()


def hwnd() -> int:
    pid = console_pid()
    # WT 模式（launch-wt）窗口属于 WindowsTerminal.exe，pid 记为 0，按 title.txt 的唯一标题找
    title = (WORK / "title.txt").read_text(encoding="utf-8").strip() if pid == 0 and (WORK / "title.txt").exists() else None
    found = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def cb(h, _):
        owner = wintypes.DWORD()
        user32.GetWindowThreadProcessId(h, ctypes.byref(owner))
        # 只要顶层可见窗口；TUI 进程自己不是窗口所有者，控制台窗口属于启动它的 cmd
        if not user32.IsWindowVisible(h) or user32.GetAncestor(h, 2) != h:
            return True
        if title is not None:
            if win_title(h) == title:
                found.append(h)
        elif owner.value == pid:
            found.append(h)
        return True

    user32.EnumWindows(cb, 0)
    return found[0] if found else 0


def wait_hwnd(secs: float = 20) -> int:
    end = time.time() + secs
    while time.time() < end:
        h = hwnd()
        if h:
            return h
        time.sleep(0.1)
    sys.exit(f"未找到 pid={console_pid()} 的控制台窗口")


def win_title(h: int) -> str:
    n = user32.GetWindowTextLengthW(h)
    buf = ctypes.create_unicode_buffer(n + 1)
    user32.GetWindowTextW(h, buf, n + 1)
    return buf.value


def wait_titled_hwnd(title: str, secs: float = 20) -> int:
    """启动阶段按标题找窗口（标题带时间戳，唯一）；找到后记下 pid，之后一律按 pid 定位。"""
    found = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def cb(h, _):
        if user32.IsWindowVisible(h) and win_title(h) == title:
            found.append(h)
        return True

    end = time.time() + secs
    while time.time() < end:
        user32.EnumWindows(cb, 0)
        if found:
            return found[0]
        time.sleep(0.1)
    sys.exit(f"未找到标题为 {title} 的窗口")


def need_hwnd() -> int:
    return hwnd() or sys.exit("窗口不存在")


def launch(a):
    ap = argparse.ArgumentParser()
    ap.add_argument("--cols", type=int, default=140)
    ap.add_argument("--lines", type=int, default=45)
    ap.add_argument("--cwd", default=str(REPO))
    ap.add_argument("--exe", default=None,
                    help="要启动的程序；默认构建产物里的 jcc.exe。"
                         "与参考实现（claude 等）同屏对比时指向对方可执行文件，"
                         "这样两边走完全相同的「新控制台 + 真实控制台句柄」启动路径。")
    ap.add_argument("--env", action="append", default=[], help="额外环境变量 K=V，可重复")
    ap.add_argument("args", nargs="*", default=[])
    # parse_known_args：jcc 自身的开关（--trust 等）不该由驱动器校验。
    # 另：调用方经 PowerShell 传递时 "--" 分隔符会被吞掉，只认 parse_args 会直接报
    # "unrecognized arguments: --trust"（验收脚本曾经因此起不来）。
    ns, extra = ap.parse_known_args(a)
    ns.args = list(ns.args) + list(extra)
    WORK.mkdir(parents=True, exist_ok=True)
    exe = Path(ns.exe) if ns.exe else REPO / "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe"
    jcc_args = " ".join(f'"{x}"' if " " in x else x for x in ns.args)
    # 批处理按字节写：write_text 在 Windows 上会把 \r\n 再翻译成 \r\r\n
    envs = [f"set {e}" for e in ns.env]
    # cols/lines 传 0 表示不改控制台尺寸 —— 与真实用户「开一个 cmd 敲 jcc」一致（默认 9001 行回滚缓冲区）。
    lines = ["@echo off"] + ([] if ns.cols <= 0 else [f"mode con: cols={ns.cols} lines={ns.lines}"])
    lines += [f'cd /d "{ns.cwd}"', *envs,
              f'"{exe}" {jcc_args}', f'echo %errorlevel% > "{WORK / "exit.txt"}"', "ping -n 600 127.0.0.1 >nul"]
    batch = WORK / "run.cmd"
    batch.write_bytes(("\r\n".join(lines) + "\r\n").encode("utf-8"))
    (WORK / "exit.txt").unlink(missing_ok=True)
    # 启动器必须让 jcc 拿到「新控制台自己的」标准句柄。实测：
    #   - Python Popen 总是设置 STARTF_USESTDHANDLES，子进程继承本进程的管道/NUL/NULL 句柄 →
    #     stdin 不是终端（jcc 以退出码 3 拒绝交互），或输出落不到窗口（像素与缓冲区全空）；
    #   - PowerShell Start-Process 不重定向时不继承句柄，新控制台进程得到真正的控制台句柄。
    title = f"JCC-TUI-{int(time.time())}"
    (WORK / "title.txt").write_text(title, encoding="utf-8")
    ps = (f"$a = @('/c','start','\"{title}\"','cmd.exe','/c','\"{batch}\"'); "
          f"Start-Process -FilePath cmd.exe -ArgumentList $a -WorkingDirectory '{REPO}' | Out-Null")
    # 启动器自身的标准输出不能是空设备：实测 NUL 会被一路继承进新窗口（jcc 输出不可见），
    # 落到普通文件时新窗口才拿到真正的控制台句柄 —— 与 Record-RunGif.ps1 成功录到输出的配置一致。
    with open(WORK / "launcher.out.txt", "wb") as out, open(WORK / "launcher.err.txt", "wb") as err:
        subprocess.run(["pwsh", "-NoProfile", "-Command", ps], cwd=str(REPO), check=True, stdin=subprocess.DEVNULL,
                       stdout=out, stderr=err)
    h = wait_titled_hwnd(title)
    owner = wintypes.DWORD()
    user32.GetWindowThreadProcessId(h, ctypes.byref(owner))
    (WORK / "pid.txt").write_text(str(owner.value), encoding="utf-8")
    time.sleep(1.0)
    user32.ShowWindow(h, 9)
    print(f"hwnd={h} pid={owner.value} title={win_title(h)!r}")


def launch_wt(a):
    """在 Windows Terminal 里启动（Cascadia Mono + 真彩 — 用户实际看到的渲染）。

    WT 窗口属于 WindowsTerminal.exe 而不是控制台宿主，按 pid 找不到；改为写死窗口标题
    （jcc 启动后会改控制台标题，所以用 `--suppressApplicationTitle` 保住我们的标题），
    hwnd() 在 pid 找不到时回退按 title.txt 的标题找。
    """
    ap = argparse.ArgumentParser()
    ap.add_argument("--cols", type=int, default=120)
    ap.add_argument("--lines", type=int, default=36)
    ap.add_argument("--cwd", default=str(REPO))
    ap.add_argument("--env", action="append", default=[])
    ap.add_argument("args", nargs="*", default=[])
    ns, extra = ap.parse_known_args(a)
    ns.args = list(ns.args) + list(extra)
    WORK.mkdir(parents=True, exist_ok=True)
    exe = REPO / "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe"
    jcc_args = " ".join(f'"{x}"' if " " in x else x for x in ns.args)
    envs = [f"set {e}" for e in ns.env]
    # 把本批处理（cmd.exe）的 PID 写下来：WT 模式下窗口属于 WindowsTerminal.exe，但控制台输入缓冲区
    # 属于跑这份批处理的 cmd —— conin()/conout() 用 AttachConsole(这个 pid) 才能在 WT 下注入按键、读屏。
    pid_file = WORK / "console-pid.txt"
    # 写跑这份批处理的 cmd.exe 的 PID（powershell 自己会立刻退出，不能记 $PID）：
    # WT/ConPTY 下窗口属于 WindowsTerminal.exe，但控制台输入输出属于 cmd 的伪控制台。
    lines = ["@echo off", f'cd /d "{ns.cwd}"', *envs,
             f'powershell -NoProfile -Command "$p=(Get-CimInstance Win32_Process -Filter (\'ProcessId=\'+$PID)).ParentProcessId; Set-Content -LiteralPath \'{pid_file}\' -Value $p"',
             f'"{exe}" {jcc_args}', f'echo %errorlevel% > "{WORK / "exit.txt"}"', "ping -n 600 127.0.0.1 >nul"]
    batch = WORK / "run.cmd"
    batch.write_bytes(("\r\n".join(lines) + "\r\n").encode("utf-8"))
    (WORK / "exit.txt").unlink(missing_ok=True)
    pid_file.unlink(missing_ok=True)
    title = f"JCC-WT-{int(time.time())}"
    (WORK / "title.txt").write_text(title, encoding="utf-8")
    (WORK / "pid.txt").write_text("0", encoding="utf-8")
    wt = Path(os.environ.get("LOCALAPPDATA", "")) / "Microsoft" / "WindowsApps" / "wt.exe"
    # --suppressApplicationTitle：jcc 会把控制台标题改成「✳ JoinCode」，保住唯一标题才能按标题找窗口
    # WT 的选项解析：`--size` 必须用 `--size=C,L` 等号形式，否则 `-d` 的值会被它吞掉，
    # 结果工作目录变成「<cwd> cmd.exe /c <batch>」→ 0x80070002 找不到文件。
    subprocess.run([str(wt), "-w", "new", "new-tab", "--title", title, "--suppressApplicationTitle",
                    f"--size={ns.cols},{ns.lines}", "-d", ns.cwd, "cmd.exe", "/c", str(batch)],
                   check=True, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    h = wait_titled_hwnd(title, secs=25)
    time.sleep(1.0)
    user32.ShowWindow(h, 9)
    print(f"hwnd={h} pid=wt title={win_title(h)!r}")


class COORD(ctypes.Structure):
    _fields_ = [("X", ctypes.c_short), ("Y", ctypes.c_short)]


class SMALL_RECT(ctypes.Structure):
    _fields_ = [("Left", ctypes.c_short), ("Top", ctypes.c_short), ("Right", ctypes.c_short), ("Bottom", ctypes.c_short)]


class KEY_EVENT_RECORD(ctypes.Structure):
    _fields_ = [("bKeyDown", wintypes.BOOL), ("wRepeatCount", wintypes.WORD), ("wVirtualKeyCode", wintypes.WORD),
                ("wVirtualScanCode", wintypes.WORD), ("UnicodeChar", wintypes.WCHAR), ("dwControlKeyState", wintypes.DWORD)]


class MOUSE_EVENT_RECORD(ctypes.Structure):
    _fields_ = [("dwMousePosition", COORD), ("dwButtonState", wintypes.DWORD),
                ("dwControlKeyState", wintypes.DWORD), ("dwEventFlags", wintypes.DWORD)]


class EVENT_UNION(ctypes.Union):
    _fields_ = [("KeyEvent", KEY_EVENT_RECORD), ("MouseEvent", MOUSE_EVENT_RECORD), ("pad", ctypes.c_byte * 16)]


class INPUT_RECORD(ctypes.Structure):
    _fields_ = [("EventType", wintypes.WORD), ("Event", EVENT_UNION)]


class CONSOLE_SCREEN_BUFFER_INFO(ctypes.Structure):
    _fields_ = [("dwSize", COORD), ("dwCursorPosition", COORD), ("wAttributes", wintypes.WORD),
                ("srWindow", SMALL_RECT), ("dwMaximumWindowSize", COORD)]


k32 = ctypes.windll.kernel32
k32.CreateFileW.restype = wintypes.HANDLE
k32.CreateFileW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p, wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE]
GENERIC_READ, GENERIC_WRITE, OPEN_EXISTING = 0x80000000, 0x40000000, 3
LEFT_ALT, LEFT_CTRL, SHIFT_PRESSED = 0x0002, 0x0008, 0x0010


def conin():
    """附加到 TUI 所在控制台并打开其输入缓冲区 CONIN$（进程退出时句柄自动释放）。"""
    pid = input_console_pid()
    k32.FreeConsole()
    if not k32.AttachConsole(pid):
        sys.exit(f"AttachConsole({pid}) 失败 err={ctypes.GetLastError()}")
    h = k32.CreateFileW("CONIN$", GENERIC_READ | GENERIC_WRITE, 0x0002, None, OPEN_EXISTING, 0, None)
    if h == ctypes.c_void_p(-1).value:
        sys.exit(f"打开 CONIN$ 失败 err={ctypes.GetLastError()}")
    return h


def conout():
    """附加到 TUI 控制台并打开 CONOUT$，用于读屏幕缓冲字符属性（客观取证 hover 下划线）。"""
    pid = input_console_pid()
    k32.FreeConsole()
    if not k32.AttachConsole(pid):
        sys.exit(f"AttachConsole({pid}) 失败 err={ctypes.GetLastError()}")
    h = k32.CreateFileW("CONOUT$", GENERIC_READ | GENERIC_WRITE, 0x0003, None, OPEN_EXISTING, 0, None)
    if h == ctypes.c_void_p(-1).value:
        sys.exit(f"打开 CONOUT$ 失败 err={ctypes.GetLastError()}")
    return h


class CHAR_INFO(ctypes.Structure):
    class _Char(ctypes.Union):
        _fields_ = [("UnicodeChar", wintypes.WCHAR), ("AsciiChar", ctypes.c_byte)]
    _fields_ = [("Char", _Char), ("Attributes", wintypes.WORD)]


def attr(a):
    """attr ROW [WIDTH]：读取屏幕缓冲第 ROW 行（0起）前 WIDTH 个字符，打印文本与下划线属性位。
    COMMON_LVB_UNDERSCORE=0x8000；用于客观判断 hover 是否生效，不依赖截图时机。"""
    ap = argparse.ArgumentParser()
    ap.add_argument("row", type=int)
    ap.add_argument("width", type=int, nargs="?", default=100)
    ap.add_argument("--raw", action="store_true", help="输出 row=N<TAB>文本（无 repr 引号，供脚本断言）")
    ns = ap.parse_args(a)
    h = conout()
    k32.GetConsoleScreenBufferInfo.restype = wintypes.BOOL
    k32.GetConsoleScreenBufferInfo.argtypes = [wintypes.HANDLE, ctypes.POINTER(CONSOLE_SCREEN_BUFFER_INFO)]
    info = CONSOLE_SCREEN_BUFFER_INFO()
    if not k32.GetConsoleScreenBufferInfo(h, ctypes.byref(info)):
        sys.exit(f"GetConsoleScreenBufferInfo 失败 err={ctypes.GetLastError()}")
    total_rows = info.srWindow.Bottom - info.srWindow.Top + 1
    total_cols = info.srWindow.Right - info.srWindow.Left + 1
    width = min(ns.width, total_cols)
    start = info.srWindow.Top
    buf = (CHAR_INFO * (width * total_rows))()
    read = COORD(0, start)
    size = COORD(width, total_rows)
    rect = SMALL_RECT(0, 0, width - 1, total_rows - 1)
    k32.ReadConsoleOutputW.restype = wintypes.BOOL
    k32.ReadConsoleOutputW.argtypes = [wintypes.HANDLE, ctypes.POINTER(CHAR_INFO), COORD, COORD, ctypes.POINTER(SMALL_RECT)]
    if not k32.ReadConsoleOutputW(h, buf, size, read, ctypes.byref(rect)):
        sys.exit(f"ReadConsoleOutputW 失败 err={ctypes.GetLastError()}")
    for r in range(total_rows):
        row = buf[r * width:(r + 1) * width]
        text = _cells_to_text(row)
        under = [i for i, c in enumerate(row) if c.Attributes & 0x8000]
        mark = f" underline={under[0]}..{under[-1]}({len(under)})" if under else ""
        # 行号按视口位置（0 = 视口首行）输出，断言才稳定：缓冲区滚动后 srWindow.Top 不为 0，
        # 直接印缓冲行号会让"首行"变成 37 这种值。
        if ns.raw:
            print(f"row={r}	{text}")
        else:
            print(f"row={r}{mark} text={text!r}")


def _cells_to_text(row):
    """CHAR_INFO 行 → 文本：跳过宽字符尾格与空单元。
    宽字符（CJK）在缓冲里占两格且**两格同值**，直接拼会得到"按按"/"第第"，
    断言和肉眼都被骗；制表符/零宽也不该原样吐出来。"""
    out = []
    skip_next = False
    for c in row:
        if skip_next:
            skip_next = False
            continue
        ch = c.Char.UnicodeChar
        if ch == "\x00":
            continue
        out.append(ch)
        if unicodedata.east_asian_width(ch) in ("W", "F"):
            skip_next = True
    return "".join(out).rstrip()


def bg(a):
    """bg ROW [WIDTH]：读取屏幕缓冲行各单元格的背景色（ANSI 256 色索引或 RGB），
    用于客观验证 ctrl+o 展开块背景。输出格式：row=N bg=((r,g,b),...) text=..."""
    ap = argparse.ArgumentParser()
    ap.add_argument("row", type=int)
    ap.add_argument("width", type=int, nargs="?", default=100)
    ns = ap.parse_args(a)
    h = conout()
    k32.GetConsoleScreenBufferInfo.restype = wintypes.BOOL
    k32.GetConsoleScreenBufferInfo.argtypes = [wintypes.HANDLE, ctypes.POINTER(CONSOLE_SCREEN_BUFFER_INFO)]
    info = CONSOLE_SCREEN_BUFFER_INFO()
    if not k32.GetConsoleScreenBufferInfo(h, ctypes.byref(info)):
        sys.exit(f"GetConsoleScreenBufferInfo 失败 err={ctypes.GetLastError()}")
    total_cols = info.srWindow.Right - info.srWindow.Left + 1
    width = min(ns.width, total_cols)
    # 与 attr 一致：一次读整个视口，避免单行 RECT 坐标换算（本机单行读 err=534）
    total_rows = info.srWindow.Bottom - info.srWindow.Top + 1
    start = info.srWindow.Top
    if ns.row < start or ns.row >= start + total_rows:
        sys.exit(f"row {ns.row} 越界（视口 {start}..{start + total_rows - 1}）")
    buf = (CHAR_INFO * (width * total_rows))()
    read = COORD(0, start)
    size = COORD(width, total_rows)
    rect = SMALL_RECT(0, 0, width - 1, total_rows - 1)
    k32.ReadConsoleOutputW.restype = wintypes.BOOL
    k32.ReadConsoleOutputW.argtypes = [wintypes.HANDLE, ctypes.POINTER(CHAR_INFO), COORD, COORD, ctypes.POINTER(SMALL_RECT)]
    if not k32.ReadConsoleOutputW(h, buf, size, read, ctypes.byref(rect)):
        sys.exit(f"ReadConsoleOutputW 失败 err={ctypes.GetLastError()}")
    row = buf[(ns.row - start) * width:(ns.row - start + 1) * width]
    attrs = [c.Attributes for c in row]
    # 前景低 4 位 + 背景高 4 位；0 = 默认黑底
    bgvals = [(a >> 4) & 0xF for a in attrs]
    distinct = sorted(set(bgvals))
    text = "".join(c.Char.UnicodeChar for c in row).rstrip()
    print(f"row={ns.row} bg_values={distinct} bg_first20={bgvals[:20]} text={text!r}")


def write_records(h, recs):
    n = wintypes.DWORD()
    arr = (INPUT_RECORD * len(recs))(*recs)
    if not k32.WriteConsoleInputW(h, arr, len(recs), ctypes.byref(n)):
        sys.exit(f"WriteConsoleInput 失败 err={ctypes.GetLastError()}")


def key_rec(vk, ch, down, ctrl=0):
    return INPUT_RECORD(0x0001, EVENT_UNION(KeyEvent=KEY_EVENT_RECORD(1 if down else 0, 1, vk, 0, ch, ctrl)))


def send_keys(vk, ch, ctrl=0):
    h = conin()
    write_records(h, [key_rec(vk, ch, True, ctrl), key_rec(vk, ch, False, ctrl)])


def char_rect():
    """字符格像素尺寸：客户区尺寸 ÷ 窗口列行数。"""
    h = need_hwnd()
    r = wintypes.RECT()
    user32.GetClientRect(h, ctypes.byref(r))
    k32.GetConsoleScreenBufferInfo.restype = wintypes.BOOL
    k32.GetConsoleScreenBufferInfo.argtypes = [wintypes.HANDLE, ctypes.POINTER(CONSOLE_SCREEN_BUFFER_INFO)]
    info = CONSOLE_SCREEN_BUFFER_INFO()
    k32.GetConsoleScreenBufferInfo(conin(), ctypes.byref(info))
    cols = info.srWindow.Right - info.srWindow.Left + 1
    rows = info.srWindow.Bottom - info.srWindow.Top + 1
    return r.right / cols, r.bottom / rows


def is_wt_mode() -> bool:
    """WT（ConPTY）模式：窗口属于 WindowsTerminal.exe，外部进程无法 AttachConsole 注入或读屏，
    只能走窗口消息（WM_CHAR）与屏幕截图。"""
    return console_pid() == 0


def wm_char(text: str):
    """WT 模式按键通道：把字符以 WM_CHAR 投给 WT 顶层窗口（需窗口在前台）。
    回车 / ESC / 退格 以控制字符传入，WT 会翻译成对应按键。"""
    h = need_hwnd()
    user32.SetForegroundWindow(h)
    time.sleep(0.05)
    for ch in text:
        user32.PostMessageW(h, WM_CHAR, ord(ch), 1)
        time.sleep(0.02)


def type_text(text: str):
    """逐字符写入 Unicode 键事件（CONIN$ 输入缓冲区）；WT 模式改走 WM_CHAR。"""
    if is_wt_mode():
        wm_char(text)
        return
    h = conin()
    recs = []
    for ch in text:
        recs.append(key_rec(0, ch, True))
        recs.append(key_rec(0, ch, False))
    write_records(h, recs)


def key(name: str):
    """投递组合键：enter / esc / tab / ctrl+o / ctrl+c 等。

    Ctrl 组合键必须走**控制字符记录**（uChar = code & 0x1F，VK=0），而不是「字母 + LEFT_CTRL」：
    conhost 的 VT 输入泵不会把合成出来的 Ctrl+字母键事件翻译成控制字符，应用侧等于什么都没收到
    （真机表现为按 ctrl+o 不切换，只能靠点击进入）。与鼠标「直写 SGR」是同一条教训。
    """
    n = name.lower()
    if is_wt_mode():
        # WT 模式一律翻译成字符 / VT 序列经 WM_CHAR 投递（jcc 原始输入泵直接解析这些序列）
        wt_named = {"enter": "\r", "esc": "\x1b", "tab": "\t", "space": " ", "backspace": "\b", "delete": "\x7f",
                    "up": "\x1b[A", "down": "\x1b[B", "right": "\x1b[C", "left": "\x1b[D",
                    "home": "\x1b[H", "end": "\x1b[F", "pgup": "\x1b[5~", "pgdn": "\x1b[6~"}
        if n == "shift+tab":
            wm_char("\x1b[Z")
        elif n.startswith("ctrl+") and len(n) == 6:
            wm_char(chr(ord(n[5]) & 0x1F))
        elif n.startswith("alt+") and len(n) == 5:
            wm_char("\x1b" + n[4])
        elif n in wt_named:
            wm_char(wt_named[n])
        else:
            sys.exit(f"WT 模式不支持的按键: {name}")
        return
    if n.startswith("ctrl+") and len(n) == 6:
        send_keys(0, chr(ord(n[5]) & 0x1F), LEFT_CTRL)
    elif n == "shift+tab":
        send_keys(VK["tab"], "\t", SHIFT_PRESSED)
    elif n.startswith("alt+") and len(n) == 5:
        # Alt+字母：conhost 同样不翻译「字母 + LEFT_ALT」合成记录，按真实终端行为直写 ESC + 字符。
        send_keys(0, "\x1b", LEFT_ALT)
        send_keys(0, n[4], LEFT_ALT)
    elif n in VK:
        # 每个 VK 必须配对字符码：KEY_EVENT_RECORD.uChar 要求恰好 1 个字符，
        # 给空串会直接 TypeError（backspace 曾因此崩在驱动侧，被误当成产品不吃退格）。
        char = {
            "enter": "\r",
            "tab": "\t",
            "esc": "\x1b",
            "space": " ",
            "backspace": "\b",
            "delete": "\x7f",
            # 方向键 / 翻页键不带字符：真实控制台的 KeyEvent 里 uChar 是 NUL。
            # 传空串会 TypeError（见上），所以显式给 "\x00"。
            "up": "\x00",
            "down": "\x00",
            "left": "\x00",
            "right": "\x00",
            "home": "\x00",
            "end": "\x00",
            "pgup": "\x00",
            "pgdn": "\x00",
        }.get(n, "")
        send_keys(VK[n], char)
    elif len(name) == 1:
        type_text(name)
    else:
        sys.exit(f"不支持的按键: {name}")


def send_mouse(cx, cy, kind):
    """按字符坐标（窗口客户区内，0 起）写 SGR 鼠标序列（DEC 1006）。
    TUI 在 Windows 上走原始 VT 输入泵：conhost 不会把合成的鼠标记录转成序列，直接写序列才是真实路径。
    kind: move | press | release | drag | wheelup | wheeldown"""
    cb = {"move": 35, "press": 0, "release": 0, "drag": 32, "wheelup": 64, "wheeldown": 65}[kind]
    # SGR 终点：M = 按下/运动，m = 抬起。无按钮移动(b=35)必须发 M，发 m 会被解析成 Release 而非 Move。
    term = "m" if kind == "release" else "M"
    h = conin()
    for ch in f"[<{cb};{cx + 1};{cy + 1}{term}":
        write_records(h, [key_rec(0, ch, True), key_rec(0, ch, False)])


def click(a):
    """click COL ROW：在字符坐标处按下并抬起左键。"""
    ap = argparse.ArgumentParser()
    ap.add_argument("col", type=int)
    ap.add_argument("row", type=int)
    ns = ap.parse_args(a)
    send_mouse(ns.col, ns.row, "move")
    time.sleep(0.08)
    send_mouse(ns.col, ns.row, "press")
    time.sleep(0.08)
    send_mouse(ns.col, ns.row, "release")


def hover(a):
    """hover COL ROW：只移动鼠标。"""
    ap = argparse.ArgumentParser()
    ap.add_argument("col", type=int)
    ap.add_argument("row", type=int)
    ns = ap.parse_args(a)
    send_mouse(ns.col, ns.row, "move")


def wheel(a):
    """wheel COL ROW [notches，正=向上]"""
    ap = argparse.ArgumentParser()
    ap.add_argument("col", type=int)
    ap.add_argument("row", type=int)
    ap.add_argument("notches", type=int, nargs="?", default=3)
    ns = ap.parse_args(a)
    delta = 120 if ns.notches > 0 else -120
    for _ in range(abs(ns.notches)):
        send_mouse(ns.col, ns.row, "wheelup" if delta > 0 else "wheeldown")
        time.sleep(0.04)


def _grab_args():
    # 按窗口当前所在的真实屏幕矩形抓取，不强制把窗口搬到左上角：
    # 旧实现固定 offset=(0,0)，导致每次截图前 place() 都把用户窗口挪到原点，
    # 真机验收肉眼可见「窗口跳一下到左上角」，且录到的不是用户实际摆放位置。
    h = need_hwnd()
    r = wintypes.RECT()
    user32.GetWindowRect(h, ctypes.byref(r))
    sw, sh = user32.GetSystemMetrics(0), user32.GetSystemMetrics(1)
    left = max(0, min(r.left, sw - 1))
    top = max(0, min(r.top, sh - 1))
    right = max(left + 1, min(r.right + 4, sw))
    bottom = max(top + 1, min(r.bottom + 4, sh))
    return ["-offset_x", str(left), "-offset_y", str(top),
            "-video_size", f"{right - left}x{bottom - top}", "-i", "desktop"]


def px(a):
    """采样屏幕像素 — 用来客观验证"底色真的不同"，不靠肉眼。

    为什么不读控制台属性表：conhost 只有 4bit 颜色属性，深色底（55,55,55 / 48,72,82 /
    52,58,78）会被量化成同一个索引，读出来的 bg 值无法区分。像素才是最终呈现。
    用法：px X Y  →  输出 "r,g,b"（屏幕绝对坐标）。"""
    ap = argparse.ArgumentParser()
    ap.add_argument("x", type=int)
    ap.add_argument("y", type=int)
    ns, _ = ap.parse_known_args(a)
    png = WORK / "px-probe.png"
    raw = WORK / "px-probe.raw"
    subprocess.run([FFMPEG, "-hide_banner", "-loglevel", "error", "-y", "-f", "gdigrab", "-draw_mouse", "0",
                    *_grab_args(), "-frames:v", "1", str(png)], check=True)
    subprocess.run([FFMPEG, "-hide_banner", "-loglevel", "error", "-y", "-i", str(png),
                    "-vf", f"crop=1:1:{ns.x}:{ns.y}", "-f", "rawvideo", "-pix_fmt", "rgb24", str(raw)], check=True)
    data = raw.read_bytes()
    print(f"{data[0]},{data[1]},{data[2]}")


def shot(a):
    ap = argparse.ArgumentParser()
    ap.add_argument("out")
    ns, _ = ap.parse_known_args(a)
    subprocess.run([FFMPEG, "-hide_banner", "-loglevel", "error", "-y", "-f", "gdigrab", "-draw_mouse", "0",
                    *_grab_args(), "-frames:v", "1", ns.out], check=True)
    print(ns.out)


def record(a):
    ap = argparse.ArgumentParser()
    ap.add_argument("out")
    ap.add_argument("secs", type=float)
    ns, _ = ap.parse_known_args(a)
    subprocess.run([FFMPEG, "-hide_banner", "-loglevel", "error", "-y", "-f", "gdigrab", "-draw_mouse", "0",
                    "-framerate", "10", *_grab_args(), "-t", str(ns.secs),
                    "-vf", "format=bgr0", "-c:v", "ffv1", "-level", "3", ns.out], check=True)


def place(a):
    """还原并置前窗口；不再默认把窗口搬到屏幕原点。

    截图/录屏已按窗口实际矩形抓取，保留用户窗口位置；只有显式传入 x y w h
    时才移动/调整窗口（验收需要固定几何时使用）。
    """
    h = need_hwnd()
    r = wintypes.RECT()
    user32.GetWindowRect(h, ctypes.byref(r))
    # 从后台会话启动的窗口常处于最小化（矩形 0x0，gdigrab 直接失败）：先还原。
    # 不改尺寸：拖动 conhost 窗口大小会让控制台列数变化，画面出现与产品无关的花屏。
    user32.ShowWindow(h, 9)
    # 置前：gdigrab 抓的是整块桌面，窗口被浏览器/终端压住时采样到的就是别人的像素
    # （验收里表现为"底色读出来是白色"这种假失败）。
    user32.SetForegroundWindow(h)
    user32.BringWindowToTop(h)
    args = list(a) if isinstance(a, (list, tuple)) else []
    if len(args) >= 4:
        x, y, w, hh = map(int, args[:4])
        user32.SetWindowPos(h, 0, x, y, w, hh, 0x0004)
    user32.GetWindowRect(h, ctypes.byref(r))
    print(f"hwnd={h} rect=({r.left},{r.top})-({r.right},{r.bottom}) size={r.right - r.left}x{r.bottom - r.top} "
          f"screen={user32.GetSystemMetrics(0)}x{user32.GetSystemMetrics(1)} title={win_title(h)!r}")


def kill(_a):
    pid = console_pid()
    if not pid:
        # WT 模式：窗口属于 WindowsTerminal.exe，不能按 pid 杀树（会连用户其它 WT 窗口一起关）；只关这一个窗口
        h = hwnd()
        if h:
            user32.PostMessageW(h, 0x0010, 0, 0)  # WM_CLOSE
            print("closed wt window", h)
        return
    subprocess.run(["taskkill", "/PID", str(pid), "/T", "/F"], capture_output=True)
    print("killed", pid)


if __name__ == "__main__":
    cmd, rest = sys.argv[1], sys.argv[2:]
    {"launch": launch, "launch-wt": launch_wt, "type": lambda a: type_text(a[0]), "key": lambda a: key(a[0]), "click": click, "hover": hover,
     "wheel": wheel, "place": place, "shot": shot, "record": record, "attr": attr, "bg": bg, "px": px, "kill": kill}[cmd](rest)
