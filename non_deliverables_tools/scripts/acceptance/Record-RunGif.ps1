#requires -Version 7.0
<#
.SYNOPSIS
    用 FFmpeg 录制一次真实启动的 GIF（纵深防御验收 · 启动前即录制）。

.DESCRIPTION
    录制顺序保证画面连续、不遗漏启动瞬间：
      1. 以固定标题开一个独立控制台窗口，窗口内先空等约 1 秒（jcc 尚未启动）；
      2. FFmpeg gdigrab 按窗口标题开始抓屏；
      3. 同一个窗口里启动 jcc —— 录制起点早于进程启动点，启动、输出、退出全程连续；
      4. jcc 退出码由批处理落到证据文件；FFmpeg 到时收尾并生成调色板 GIF。
    禁止降级：抓不到 ffmpeg 或抓不到窗口一律 FAIL 并保留 ffmpeg 日志，
    不得改成「进程跑完后把 stdout 画成图」的事后摆拍。

    ffmpeg 查找顺序：环境变量 JCC_FFMPEG → D:\tools\ffmpeg\bin（机器级共享）→ PATH
    → 仓库内 .xxx/tools/**/ffmpeg.exe（历史本地缓存）。
    所有候选都要过一道 gdigrab 能力检查，报告里那个 4.1 构建就是缺它才被跳过的。
    共享目录的安装方式（官方 gyan.dev 包）：
      多连接分段下载 https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip
      解出 bin/ffmpeg.exe 与 bin/ffprobe.exe 到 D:\tools\ffmpeg\bin\，并把该目录加进用户 PATH。

.PARAMETER Exe
    jcc.exe 路径。
.PARAMETER Arguments
    传给 exe 的参数。
.PARAMETER DurationSec
    最长录制秒数（进程提前退出也录满，便于看到退出后的静止画面）。
.PARAMETER OutFile
    GIF 输出路径（默认 .xxx/records/<时间戳>-run.gif）。
.PARAMETER Fps
    采样帧率（默认 10）。
#>
[CmdletBinding()]
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [string[]]$Arguments = @("-p", "hi"),
    [int]$DurationSec = 8,
    [string]$OutFile,
    [int]$Fps = 10
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$repoRoot = Get-AcceptanceRepoRoot
if (-not [System.IO.Path]::IsPathRooted($Exe)) { $Exe = Join-Path $repoRoot $Exe }
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$recordDir = Join-Path $repoRoot ".xxx/records"
New-Item -ItemType Directory -Force -Path $recordDir | Out-Null
if (-not $OutFile) { $OutFile = Join-Path $recordDir "$stamp-run.gif" }
$evidenceDir = New-CaseEvidenceDir -CaseId "$stamp-gif"
$ffmpegLog = Join-Path $evidenceDir "ffmpeg.log"
$exitFile = Join-Path $evidenceDir "jcc-exitcode.txt"
$batchFile = Join-Path $evidenceDir "run-jcc.cmd"

function Find-Ffmpeg {
    $candidates = @()
    if ($env:JCC_FFMPEG) { $candidates += $env:JCC_FFMPEG }
    # 机器级共享安装（2026-12-06 从 .xxx/tools 迁出 — 所有项目共用）
    $shared = "D:\tools\ffmpeg\bin\ffmpeg.exe"
    if (Test-Path $shared) { $candidates += $shared }
    $onPath = Get-Command ffmpeg -ErrorAction SilentlyContinue
    if ($onPath) { $candidates += $onPath.Source }
    $toolsDir = Join-Path $repoRoot ".xxx/tools"
    if (Test-Path $toolsDir) {
        $candidates += @(Get-ChildItem -Path $toolsDir -Recurse -Filter "ffmpeg*.exe" -File -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -ieq "ffmpeg.exe" } | Select-Object -ExpandProperty FullName)
    }
    foreach ($c in $candidates) {
        # 必须带 gdigrab：PyPI 镜像里 imageio-ffmpeg 自带的是 2018 年的 4.1 构建，没有窗口抓屏能力
        $devices = & $c -hide_banner -devices 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0 -and $devices -match "gdigrab") { return $c }
    }
    return $null
}

function Test-GifFrames {
    param([string]$Path)
    # 用 WPF 解码器回读实际帧数（System.Drawing 对带时间维的 GIF 只报 1，不足以作证）。
    try {
        Add-Type -AssemblyName PresentationCore
        $stream = [System.IO.File]::OpenRead($Path)
        $decoder = [System.Windows.Media.Imaging.GifBitmapDecoder]::new(
            $stream,
            [System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
            [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
        $count = $decoder.Frames.Count
        $stream.Dispose()
        return $count
    } catch {
        return 0
    }
}

function Stop-IfRunning {
    param($Process)
    if ($Process -and -not $Process.HasExited) {
        & taskkill.exe /PID $Process.Id /T /F *> $null
        $Process.WaitForExit(5000) | Out-Null
    }
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$ffmpeg = Find-Ffmpeg
if (-not $ffmpeg) {
    $sw.Stop()
    Write-CaseResult -CaseId "GIF" -Status "FAIL" -DurationMs $sw.ElapsedMilliseconds -Evidence "N/A" `
        -Detail "未找到带 gdigrab 的 ffmpeg（已查 JCC_FFMPEG、PATH、.xxx/tools）。下载见脚本头部说明。"
    exit 1
}

# ── 1. 独立控制台窗口 + 批处理：先空等，再跑 jcc，最后把退出码落盘 ──
# 退出码必须在批处理里逐行展开（%errorlevel% 按执行期取值），不能拼成单行命令（会在解析期提前展开）。
$title = "JCC-ACCEPT-$stamp-$PID"
$quotedArgs = ($Arguments | ForEach-Object { if ($_ -match '[\s"&|<>^]') { '"' + ($_ -replace '"', '') + '"' } else { $_ } }) -join " "
$batch = @(
    "@echo off",
    "rem 空等约 1 秒：让 FFmpeg 先于 jcc 抓到这个窗口，保证录制起点早于进程启动点",
    "ping -n 2 127.0.0.1 >nul",
    "`"$Exe`" $quotedArgs",
    "echo %errorlevel% > `"$exitFile`"",
    "rem jcc 退出后保持窗口不关：窗口一关 gdigrab 就报 error 8 中断录制。由父脚本收尾时关闭。",
    "ping -n 300 127.0.0.1 >nul"
) -join "`r`n"
[System.IO.File]::WriteAllText($batchFile, $batch, [System.Text.Encoding]::Default)

$windowProc = $null
$ffmpegProc = $null
$jccExit = $null
try {
    $windowProc = Start-Process -FilePath "cmd.exe" `
        -ArgumentList @("/c", "start", "`"$title`"", "cmd.exe", "/c", "`"$batchFile`"") -WorkingDirectory $repoRoot -PassThru
    $windowProc.WaitForExit(5000) | Out-Null   # start 命令本身立即返回，窗口由新 cmd 持有

    # ── 2. FFmpeg 按标题抓屏（此刻窗口已在、jcc 未启动） → 无损中间文件 ──
    # 两段式：抓屏阶段只做缩放并强制统一像素格式。gdigrab 逐帧在 bgra/bgr0 间抖动，若直接接
    # palettegen/paletteuse，调色板链每帧都重配置 —— 实测 6 秒只出 6 帧、画面纯绿。调色板留到第 4 步离线生成。
    $capture = Join-Path $evidenceDir "capture.mkv"
    $ffmpegArgs = @("-y", "-hide_banner", "-loglevel", "info", "-f", "gdigrab", "-draw_mouse", "0",
        "-framerate", "$Fps", "-i", "title=$title", "-t", "$DurationSec",
        "-vf", "format=bgr0,scale=960:-2:flags=lanczos", "-c:v", "ffv1", "-level", "3", "`"$capture`"")
    $ffmpegProc = Start-Process -FilePath $ffmpeg -ArgumentList $ffmpegArgs -PassThru `
        -RedirectStandardError $ffmpegLog -WindowStyle Hidden

    # ── 3. 等 jcc 退出码落盘（批处理在 jcc 之后才写） ──
    $deadline = (Get-Date).AddSeconds($DurationSec + 30)
    while ((Get-Date) -lt $deadline -and -not (Test-Path $exitFile)) { Start-Sleep -Milliseconds 200 }
    if (Test-Path $exitFile) {
        $jccExit = [int]((Get-Content $exitFile -Raw).Trim())
    }

    if (-not $ffmpegProc.WaitForExit(($DurationSec + 40) * 1000)) {
        throw "FFmpeg 超过预期时长未结束"
    }
    if ($ffmpegProc.ExitCode -ne 0) {
        throw "FFmpeg 退出码 $($ffmpegProc.ExitCode)"
    }
} catch {
    Stop-IfRunning $ffmpegProc
    $sw.Stop()
    $logTail = if (Test-Path $ffmpegLog) { ((Get-Content $ffmpegLog -Tail 6) -join " / ") } else { "" }
    Write-CaseResult -CaseId "GIF" -Status "FAIL" -DurationMs $sw.ElapsedMilliseconds -Evidence $ffmpegLog `
        -Detail ("录制失败: {0} | ffmpeg: {1}" -f $_.Exception.Message, $logTail)
    exit 1
} finally {
    Stop-IfRunning $ffmpegProc
    Stop-IfRunning $windowProc
    # 关闭标题窗口（cmd /c 在 jcc 退出后本应自退；仍在则说明 jcc 挂住，按超时处理）
    Get-Process -Name "cmd" -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -eq $title } |
        ForEach-Object { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
}
$sw.Stop()

# ── 4. 离线生成调色板 GIF ──
$paletteLog = Join-Path $evidenceDir "ffmpeg-palette.log"
$vf = "fps=$Fps,split[s0][s1];[s0]palettegen=max_colors=128[p];[s1][p]paletteuse=dither=bayer:bayer_scale=4"
$paletteProc = Start-Process -FilePath $ffmpeg -PassThru -WindowStyle Hidden -RedirectStandardError $paletteLog `
    -ArgumentList @("-y", "-hide_banner", "-loglevel", "error", "-i", "`"$capture`"", "-vf", $vf, "`"$OutFile`"")
if (-not $paletteProc.WaitForExit(120000)) { Stop-IfRunning $paletteProc }

# ── 5. 校验产物 ──
if (-not (Test-Path $OutFile) -or (Get-Item $OutFile).Length -eq 0) {
    Write-CaseResult -CaseId "GIF" -Status "FAIL" -DurationMs $sw.ElapsedMilliseconds -Evidence $ffmpegLog `
        -Detail "未产出 GIF 或文件为空"
    exit 1
}
$frames = Test-GifFrames -Path $OutFile
$sizeKb = [int]((Get-Item $OutFile).Length / 1KB)
# 帧数必须与录制时长匹配（约 Fps × DurationSec）：事后摆拍或只录到静止画面都过不了这一关。
$minFrames = [int]($Fps * $DurationSec * 0.7)
if ($jccExit -eq $null) {
    Write-CaseResult -CaseId "GIF" -Status "FAIL" -DurationMs $sw.ElapsedMilliseconds -Evidence $OutFile `
        -Detail "jcc 在录制窗口内未退出（疑似挂住）| ffmpeg=$ffmpeg"
    exit 1
}
$status = if ($frames -ge $minFrames) { "PASS" } else { "FAIL" }
Write-CaseResult -CaseId "GIF" -Status $status -DurationMs $sw.ElapsedMilliseconds -Evidence $OutFile `
    -Detail ("后端=ffmpeg-gdigrab(窗口标题={0})，录制={1}s@{2}fps，回读帧={3}（下限{4}），{5}KB，jcc退出码={6}，args=[{7}]" -f `
        $title, $DurationSec, $Fps, $frames, $minFrames, $sizeKb, $jccExit, ($Arguments -join " "))
if ($status -eq "FAIL") { exit 1 }
exit 0
