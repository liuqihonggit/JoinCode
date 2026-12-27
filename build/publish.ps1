[CmdletBinding()]
param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",

    [string]$OutputDir = "",

    [int]$MaxCpuCount = 0
)

$ErrorActionPreference = "Stop"
$rootDir = Split-Path $PSScriptRoot -Parent
# 路径随 ADR-0149 的目录重组搬过：src/JoinCode → modules/apps/cli。
# Dream 已改为 JoinCode 的 ProjectReference（进程内插件），不再有独立 exe 需要单独发布。
$mainProject = "$rootDir\modules\apps\cli\JoinCode.csproj"
$hubProject = "$rootDir\modules\services\hub\Hub.csproj"
$perceptionDaemonProject = "$rootDir\modules\services\perception_daemon\PerceptionDaemon.csproj"
$guiProject = "$rootDir\native_gui\apps\NativeGui.Host\NativeGui.Host.csproj"
$updaterProject = "$rootDir\modules\apps\updater\JccUpdate.csproj"

if (-not (Test-Path $mainProject)) {
    Write-Host "找不到主项目: $mainProject" -ForegroundColor Red
    exit 1
}

if (-not $OutputDir) {
    $OutputDir = "$rootDir\publish\$Runtime"
}

$cpuArg = if ($MaxCpuCount -gt 0) { "-m:$MaxCpuCount" } else { "" }

Write-Host "=== JoinCode NativeAOT Publish ===" -ForegroundColor Cyan
Write-Host "  Runtime : $Runtime" -ForegroundColor Gray
Write-Host "  Output  : $OutputDir" -ForegroundColor Gray
Write-Host "  MaxCPU  : $(if ($MaxCpuCount -gt 0) { $MaxCpuCount } else { 'auto' })" -ForegroundColor Gray
Write-Host ""

$commonPublishProps = @(
    "-p:SelfContained=true",
    "-p:TrimMode=full",
    "-p:InvariantGlobalization=true",
    "-p:DebugType=none",
    "-p:DebugSymbols=false",
    "-p:GenerateDocumentationFile=false",
    "-p:PublishReleaseWithDebugInfo=false"
)

Write-Host "=== Step 1: Publish jcc (NativeAOT) ===" -ForegroundColor Cyan
$jccArgs = @(
    $mainProject,
    "-c", "Release",
    "-r", $Runtime,
    "-o", $OutputDir,
    "--nologo"
) + $commonPublishProps
if ($cpuArg) { $jccArgs += $cpuArg }
& dotnet publish @jccArgs

if ($LASTEXITCODE -ne 0) {
    Write-Host "FAILED: publish jcc" -ForegroundColor Red
    exit 1
}

Write-Host "=== Step 2: Publish jcchub (NativeAOT, 与 jcc 同目录) ===" -ForegroundColor Cyan
# 为什么必须一起发：JoinCode.csproj 对 Hub 是 ReferenceOutputAssembly=false，
# 只会把它编出来但不会带进 jcc 的发布目录。而 Program.FindHubExecutable 只查
# 「jcc.exe 同目录」和「开发 artifacts/bin/Hub 布局」两处 —— 少了这一步，干净机器上
# 首次 `jcc -p` 会直接报「Hub 服务不可达」并 exit=1（真机复现：exit=1 / 3116ms）。
$hubArgs = @(
    $hubProject,
    "-c", "Release",
    "-r", $Runtime,
    "-o", $OutputDir,
    "--nologo"
) + $commonPublishProps
if ($cpuArg) { $hubArgs += $cpuArg }
& dotnet publish @hubArgs

if ($LASTEXITCODE -ne 0) {
    Write-Host "FAILED: publish jcchub" -ForegroundColor Red
    exit 1
}

Write-Host "=== Step 2b: Publish jccperception (NativeAOT, 与 jcc 同目录) ===" -ForegroundColor Cyan
$daemonArgs = @(
    $perceptionDaemonProject,
    "-c", "Release",
    "-r", $Runtime,
    "-o", $OutputDir,
    "--nologo"
) + $commonPublishProps
if ($cpuArg) { $daemonArgs += $cpuArg }
& dotnet publish @daemonArgs

if ($LASTEXITCODE -ne 0) {
    Write-Host "FAILED: publish jccperception" -ForegroundColor Red
    exit 1
}

if ($Runtime -eq "win-x64") {
    Write-Host "=== Step 2c: Publish jcc-gui (NativeAOT, 与 jcc 同目录) ===" -ForegroundColor Cyan
    # 桌面客户端（系统托盘常驻）：放同目录，发布包内双击 jcc-gui.exe 即弹出桌面窗口。
    $guiArgs = @(
        $guiProject,
        "-c", "Release",
        "-r", $Runtime,
        "-o", $OutputDir,
        "--nologo"
    ) + $commonPublishProps
    if ($cpuArg) { $guiArgs += $cpuArg }
    & dotnet publish @guiArgs

    if ($LASTEXITCODE -ne 0) {
        Write-Host "FAILED: publish jcc-gui" -ForegroundColor Red
        exit 1
    }
} else {
    Write-Host "=== Step 2c: skip jcc-gui (Windows x64 only, Runtime=$Runtime) ===" -ForegroundColor Yellow
}

if ($Runtime.StartsWith("win-")) {
    Write-Host "=== Step 2d: Publish jcc-update (NativeAOT 自更新器, 与 jcc 同目录) ===" -ForegroundColor Cyan
    $updaterArgs = @(
        $updaterProject,
        "-c", "Release",
        "-r", $Runtime,
        "-o", $OutputDir,
        "--nologo"
    ) + $commonPublishProps
    if ($cpuArg) { $updaterArgs += $cpuArg }
    & dotnet publish @updaterArgs

    if ($LASTEXITCODE -ne 0) {
        Write-Host "FAILED: publish jcc-update" -ForegroundColor Red
        exit 1
    }
}

Write-Host "=== Step 3: Clean debug artifacts ===" -ForegroundColor Cyan
$removedCount = 0
Get-ChildItem $OutputDir -Include "*.pdb","*.xml" -Recurse | ForEach-Object {
    Remove-Item $_.FullName -Force
    $removedCount++
}
if ($removedCount -gt 0) {
    Write-Host "  Removed $removedCount debug files (pdb/xml)" -ForegroundColor Gray
}

$exeName = if ($Runtime.StartsWith("win-")) { "jcc.exe" } else { "jcc" }
$exePath = Join-Path $OutputDir $exeName
$hubExeName = if ($Runtime.StartsWith("win-")) { "jcchub.exe" } else { "jcchub" }
$hubExePath = Join-Path $OutputDir $hubExeName
$daemonExeName = if ($Runtime.StartsWith("win-")) { "jccperception.exe" } else { "jccperception" }
$daemonExePath = Join-Path $OutputDir $daemonExeName
$guiExeName = if ($Runtime.StartsWith("win-")) { "jcc-gui.exe" } else { "jcc-gui" }
$guiExePath = Join-Path $OutputDir $guiExeName

$allOk = $true

if (Test-Path $exePath) {
    $fileInfo = Get-Item $exePath
    $sizeMB = [math]::Round($fileInfo.Length / 1MB, 2)
    Write-Host "  jcc    : $exePath ($sizeMB MB)" -ForegroundColor Green
} else {
    Write-Host "  ERROR: jcc not found at $exePath" -ForegroundColor Red
    $allOk = $false
}

# Hub 缺失是可运行性缺陷，不是「警告」：少了它，-p 在干净机器上必然 exit=1。
if (Test-Path $hubExePath) {
    $hubInfo = Get-Item $hubExePath
    $hubSizeMB = [math]::Round($hubInfo.Length / 1MB, 2)
    Write-Host "  jcchub : $hubExePath ($hubSizeMB MB)" -ForegroundColor Green
} else {
    Write-Host "  ERROR: jcchub not found at $hubExePath — 该包在干净机器上无法启动会话" -ForegroundColor Red
    $allOk = $false
}

# 感知独立进程缺失时查询端显式降级，但 L2 实时感知能力不可用。
if (Test-Path $daemonExePath) {
    $daemonInfo = Get-Item $daemonExePath
    $daemonSizeMB = [math]::Round($daemonInfo.Length / 1MB, 2)
    Write-Host "  jccperception : $daemonExePath ($daemonSizeMB MB)" -ForegroundColor Green
} else {
    Write-Host "  ERROR: jccperception not found at $daemonExePath — 该包缺少实时感知独立进程" -ForegroundColor Red
    $allOk = $false
}

if ($Runtime -eq "win-x64") {
    if (Test-Path $guiExePath) {
        $guiInfo = Get-Item $guiExePath
        $guiSizeMB = [math]::Round($guiInfo.Length / 1MB, 2)
        Write-Host "  jcc-gui : $guiExePath ($guiSizeMB MB)" -ForegroundColor Green
    } else {
        Write-Host "  ERROR: jcc-gui not found at $guiExePath — 该包缺少桌面客户端（右下角托盘常驻窗口）" -ForegroundColor Red
        $allOk = $false
    }
}

if ($Runtime.StartsWith("win-")) {
    $updaterExeName = "jcc-update.exe"
    $updaterExePath = Join-Path $OutputDir $updaterExeName
    if (Test-Path $updaterExePath) {
        $updaterInfo = Get-Item $updaterExePath
        $updaterSizeMB = [math]::Round($updaterInfo.Length / 1MB, 2)
        Write-Host "  jcc-update : $updaterExePath ($updaterSizeMB MB)" -ForegroundColor Green
    } else {
        Write-Host "  ERROR: jcc-update not found at $updaterExePath — 该包缺少自更新器（/upgrade apply 无法安装整包）" -ForegroundColor Red
        $allOk = $false
    }
}

$totalSizeMB = [math]::Round((Get-ChildItem $OutputDir -Recurse | Measure-Object -Property Length -Sum).Sum / 1MB, 2)
$fileCount = (Get-ChildItem $OutputDir -File -Recurse).Count

Write-Host ""
if ($allOk) {
    Write-Host "=== Publish completed successfully ===" -ForegroundColor Green
} else {
    Write-Host "=== Publish FAILED: 产物不完整 ===" -ForegroundColor Red
}
Write-Host "  Total   : $totalSizeMB MB ($fileCount files)" -ForegroundColor Gray
Write-Host ""
if (-not $allOk) {
    exit 1
}
Write-Host "  启动耗时门禁: .\scripts\bench-startup.ps1 -Exe `"$exePath`"" -ForegroundColor Cyan
Write-Host ""
Write-Host "  To use globally, add to PATH:" -ForegroundColor Yellow
Write-Host "    `$env:PATH += `";$OutputDir`"" -ForegroundColor White
