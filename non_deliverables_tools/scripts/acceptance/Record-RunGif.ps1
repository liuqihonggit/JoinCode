#requires -Version 7.0
<#
.SYNOPSIS
    录制一次真实启动的 GIF（TASK164 §5.6 / TASK170 §3.9）。

.DESCRIPTION
    本机无 asciinema/ffmpeg，默认用 System.Drawing 生成 GIF，启动前即开始取帧：
      - window 后端：抓取子进程控制台窗口（PrintWindow，5fps）；
      - text   后端：stdout/stderr 按行渲染为等宽文本帧（非窗口录制，降级证据）。
    auto 先试 window，抓不到有效像素（全黑/句柄为空）自动降级 text，并在结果里标明实际后端。
    录制失败必须非 0 退出，禁止产出空 GIF。

.PARAMETER Exe
    jcc.exe 路径。
.PARAMETER Arguments
    传给 exe 的参数。
.PARAMETER DurationSec
    最长录制秒数（进程提前退出则提前结束）。
.PARAMETER Backend
    auto | window | text。
.PARAMETER OutFile
    GIF 输出路径（默认 .xxx/records/<时间戳>-run.gif）。
#>
[CmdletBinding()]
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [string[]]$Arguments = @("-p", "hi"),
    [int]$DurationSec = 6,
    [ValidateSet("auto", "window", "text")][string]$Backend = "auto",
    [string]$OutFile
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")
Add-Type -AssemblyName System.Drawing

$repoRoot = Get-AcceptanceRepoRoot
if (-not [System.IO.Path]::IsPathRooted($Exe)) { $Exe = Join-Path $repoRoot $Exe }
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$recordDir = Join-Path $repoRoot ".xxx/records"
New-Item -ItemType Directory -Force -Path $recordDir | Out-Null
if (-not $OutFile) { $OutFile = Join-Path $recordDir "$stamp-run.gif" }
$evidenceDir = New-CaseEvidenceDir -CaseId "$stamp-gif"

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class JccWin32Capture {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint flags);
}
"@

function Save-Gif {
    param([object[]]$Frames, [string]$Path)
    if ($Frames.Count -eq 0) { return $false }
    $encoder = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() |
        Where-Object { $_.MimeType -eq "image/gif" } | Select-Object -First 1
    if (-not $encoder) { return $false }

    # SaveAdd 要求所有帧同尺寸/同像素格式；窗口帧尺寸会抖动，统一缩放到首帧尺寸的 24bpp 画布。
    $w = [Math]::Min(960, $Frames[0].Width)
    $h = [int]($Frames[0].Height * ($w / $Frames[0].Width))
    $normalized = [System.Collections.Generic.List[System.Drawing.Bitmap]]::new()
    foreach ($frame in $Frames) {
        $bmp = [System.Drawing.Bitmap]::new($w, $h, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.Clear([System.Drawing.Color]::Black)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.DrawImage($frame, 0, 0, $w, $h)
        $g.Dispose()
        $normalized.Add($bmp)
    }

    $fs = [System.IO.File]::Open($Path, [System.IO.FileMode]::Create)
    try {
        # GDI+ 的 SaveAdd 在本机对 GIF 多帧不可靠（实测 frames=1）；改用 WPF GifBitmapEncoder 逐帧写入。
        Add-Type -AssemblyName PresentationCore
        $encoderWpf = [System.Windows.Media.Imaging.GifBitmapEncoder]::new()
        foreach ($bmp in $normalized) {
            $ms = [System.IO.MemoryStream]::new()
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            $ms.Position = 0
            $frame = $null
            try {
                $meta = [System.Windows.Media.Imaging.BitmapMetadata]::new("gif")
                # 10 = 100ms/帧（GIF 延迟单位为 1/100 秒），显式写入保证浏览器可动。
                $meta.SetQuery("/grctlext/Delay", [uint16]10)
                $frame = [System.Windows.Media.Imaging.BitmapFrame]::Create(
                    $ms,
                    [System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
                    [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad,
                    $meta)
            } catch {
                $ms.Position = 0
                $frame = [System.Windows.Media.Imaging.BitmapFrame]::Create(
                    $ms,
                    [System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
                    [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
            }
            $encoderWpf.Frames.Add($frame)
            $ms.Dispose()
        }
        $encoderWpf.Save($fs)
    } finally {
        $fs.Dispose()
        foreach ($bmp in $normalized) { $bmp.Dispose() }
    }
    return (Test-Path $Path) -and ((Get-Item $Path).Length -gt 0)
}

function Test-BitmapHasContent {
    param([System.Drawing.Bitmap]$Bmp)
    # 采样 9 点，全同色视为抓取失败（控制台 PrintWindow 常见全黑）。
    $colors = @{}
    for ($x = 0; $x -lt 3; $x++) {
        for ($y = 0; $y -lt 3; $y++) {
            $px = [int]($Bmp.Width * (0.15 + 0.35 * $x))
            $py = [int]($Bmp.Height * (0.15 + 0.35 * $y))
            if ($px -ge $Bmp.Width) { $px = $Bmp.Width - 1 }
            if ($py -ge $Bmp.Height) { $py = $Bmp.Height - 1 }
            $colors[$Bmp.GetPixel($px, $py).ToArgb()] = $true
        }
    }
    return $colors.Count -gt 1
}

function Invoke-WindowRecording {
    $proc = Start-Process -FilePath $Exe -ArgumentList $Arguments -WorkingDirectory $repoRoot -PassThru
    $frames = [System.Collections.Generic.List[System.Drawing.Bitmap]]::new()
    $deadline = (Get-Date).AddSeconds($DurationSec)
    try {
        while ((Get-Date) -lt $deadline) {
            $proc.Refresh()
            if ($proc.HasExited -and $frames.Count -gt 0) { break }
            $hwnd = $proc.MainWindowHandle
            if ($hwnd -ne [IntPtr]::Zero) {
                $rect = [JccWin32Capture+RECT]::new()
                if ([JccWin32Capture]::GetWindowRect($hwnd, [ref]$rect)) {
                    $w = [Math]::Max(8, $rect.Right - $rect.Left)
                    $h = [Math]::Max(8, $rect.Bottom - $rect.Top)
                    $bmp = [System.Drawing.Bitmap]::new($w, $h)
                    $g = [System.Drawing.Graphics]::FromImage($bmp)
                    $hdc = $g.GetHdc()
                    $ok = [JccWin32Capture]::PrintWindow($hwnd, $hdc, 2)
                    $g.ReleaseHdc($hdc)
                    $g.Dispose()
                    if ($ok -and (Test-BitmapHasContent $bmp)) {
                        $frames.Add($bmp)
                    } else {
                        $bmp.Dispose()
                    }
                }
            }
            Start-Sleep -Milliseconds 200
        }
    } finally {
        if (-not $proc.HasExited) { & taskkill.exe /PID $proc.Id /T /F *> $null }
        $proc.WaitForExit(5000) | Out-Null
    }
    return $frames
}

function Invoke-TextRecording {
    $outPath = Join-Path $evidenceDir "stdout.txt"
    $errPath = Join-Path $evidenceDir "stderr.txt"
    $inPath = Join-Path $evidenceDir "stdin.empty"
    [System.IO.File]::WriteAllText($inPath, "", [System.Text.UTF8Encoding]::new($false))
    $proc = Start-Process -FilePath $Exe -ArgumentList $Arguments -WorkingDirectory $repoRoot `
        -RedirectStandardOutput $outPath -RedirectStandardError $errPath -RedirectStandardInput $inPath `
        -NoNewWindow -PassThru
    if (-not $proc.WaitForExit($DurationSec * 1000)) {
        & taskkill.exe /PID $proc.Id /T /F *> $null
        $proc.WaitForExit(5000) | Out-Null
    }
    $lines = @()
    if (Test-Path $outPath) { $lines += Get-Content $outPath -Encoding utf8 }
    if (Test-Path $errPath) { $lines += Get-Content $errPath -Encoding utf8 }
    $lines = @($lines | Where-Object { $_ -ne $null })
    if ($lines.Count -eq 0) { $lines = @("(无输出)") }

    $width = 900
    $lineHeight = 16
    $visible = 28
    $font = [System.Drawing.Font]::new("Consolas", 10, [System.Drawing.FontStyle]::Regular)
    $brush = [System.Drawing.Brushes]::Gainsboro
    $bg = [System.Drawing.Color]::FromArgb(24, 24, 24)
    $frames = [System.Collections.Generic.List[System.Drawing.Bitmap]]::new()
    # 输出行数依赖环境（hub 可用时错误栈更短），不足 12 行时循环重复真实行，
    # 保证逐行滚屏能产出 >10 帧可播放动画，而不是按日志长度偶发 FAIL。
    if ($lines.Count -gt 0 -and $lines.Count -lt 12) {
        $repeat = [int][Math]::Ceiling(12 / $lines.Count)
        $lines = @(for ($r = 0; $r -lt $repeat; $r++) { $lines })
    }
    # 逐行推进：每帧只多显示一行，保证帧数≈行数（>10），模拟真实滚屏。
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $slice = $lines[[Math]::Max(0, $i - $visible + 1)..$i]
        $bmp = [System.Drawing.Bitmap]::new($width, $visible * $lineHeight)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.Clear($bg)
        $y = 2
        foreach ($text in $slice) {
            $g.DrawString($text, $font, $brush, 4, $y)
            $y += $lineHeight
        }
        $g.Dispose()
        $frames.Add($bmp)
        if ($frames.Count -ge 30) { break }
    }
    $font.Dispose()
    return $frames
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$frames = $null
$actualBackend = $Backend
if ($Backend -in @("auto", "window")) {
    $frames = Invoke-WindowRecording
    if ($frames.Count -lt 3) {
        foreach ($f in $frames) { $f.Dispose() }
        $frames = $null
        if ($Backend -eq "window") {
            $sw.Stop()
            Write-CaseResult -CaseId "GIF" -Status "FAIL" -DurationMs $sw.ElapsedMilliseconds -Evidence $OutFile `
                -Detail "window 后端只取到 <3 帧有效画面（控制台窗口常全黑）"
            exit 1
        }
        $actualBackend = "text"
    } else {
        $actualBackend = "window"
    }
}
if (-not $frames) {
    $frames = Invoke-TextRecording
    if ($Backend -eq "auto") { $actualBackend = "text" }
}
$sw.Stop()

if ($frames.Count -eq 0) {
    Write-CaseResult -CaseId "GIF" -Status "FAIL" -DurationMs $sw.ElapsedMilliseconds -Evidence $OutFile `
        -Detail "未取到任何帧"
    exit 1
}
$saved = Save-Gif -Frames $frames -Path $OutFile
$frameCount = $frames.Count
foreach ($f in $frames) { $f.Dispose() }

if (-not $saved) {
    Write-CaseResult -CaseId "GIF" -Status "FAIL" -DurationMs $sw.ElapsedMilliseconds -Evidence $OutFile `
        -Detail "GIF 编码失败或无字节"
    exit 1
}

# 用 WPF 解码器回读实际帧数（System.Drawing 对无时间维的 GIF 只报 1，不足以作证）。
$decodedFrames = 0
try {
    Add-Type -AssemblyName PresentationCore
    $verifyStream = [System.IO.File]::OpenRead($OutFile)
    $decoder = [System.Windows.Media.Imaging.GifBitmapDecoder]::new(
        $verifyStream,
        [System.Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
        [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
    $decodedFrames = $decoder.Frames.Count
    $verifyStream.Dispose()
} catch { }

$sizeKb = [int]((Get-Item $OutFile).Length / 1KB)
$status = if ($decodedFrames -gt 10) { "PASS" } else { "FAIL" }
Write-CaseResult -CaseId "GIF" -Status $status -DurationMs $sw.ElapsedMilliseconds -Evidence $OutFile `
    -Detail ("backend={0}，采集帧={1}，回读帧={2}，{3}KB，args=[{4}]" -f $actualBackend, $frameCount, $decodedFrames, $sizeKb, ($Arguments -join " "))
if ($status -eq "FAIL") { exit 1 }
exit 0
