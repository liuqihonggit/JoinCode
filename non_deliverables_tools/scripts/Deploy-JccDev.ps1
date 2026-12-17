# Deploy-JccDev.ps1 — 全量编译 + 无缝部署 jcc（版本目录 + junction 指针）
# 用途: 全量编译所有域后，拷贝主项目 + gh 插件 + rg 插件 + 13 个工具节点 exe 的所有产物
#       到 jcc.d/releases/<branch>-<指纹>/ 这个**全新版本目录**；完成后把 jcc.d/<branch>
#       junction 原子切到新版本。三个主 exe 共享同一套依赖 dll，部署到同一目录确保引用一致；
#       工具节点走 tools/<组>/ 独立目录（各自 deps.json，ADR 0157），委托执行器放 tools/ 根共享一份。
#
# 为什么是版本目录而不是原地覆盖（TASK298）:
#   jcc gh ... --watch 是常驻卫星进程，映射着当前目录里的 DLL；原地 Copy-Item -Force 覆盖
#   被映射的 DLL 会报 "being used by another process"（真机实测，重试 3 次仍失败）。
#   解法是逻辑分支名与物理目录解耦：升级只写新目录 + 切 junction，绝不碰老进程正在用的文件。
#   老进程持有启动时的物理路径，AppContext.BaseDirectory 与按需加载的 DLL 都留在旧版本目录，
#   故升级对运行中的 watch 完全无感；新调用经包装脚本读 junction 自动走新版本。
#
# 用法: pwsh non_deliverables_tools/scripts/Deploy-JccDev.ps1 [-SkipBuild] [-Configuration Debug]
#                                       [-Branch dev] [-RetireOld]
#   -RetireOld  切指针后清理未被任何进程占用的旧版本目录（保留当前版本）。
# 退出码: 0=成功; 1=编译/装配/验证失败
# ADR: 0132（部署流程与卫星项目遗漏），0157（工具节点布局）
# TASK: 0298（无缝升级）
param(
    [switch]$SkipBuild,
    [string]$Configuration = "Debug",
    [string]$Branch = "dev",
    [switch]$RetireOld
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$jccRoot = "C:/Users/54076/bin/jcc.d"
$mainOutDir = "$repoRoot/artifacts/bin/JoinCode/$Configuration/net10.0"
$ghOutDir = "$repoRoot/artifacts/bin/gh/$Configuration/net10.0"
$rgOutDir = "$repoRoot/artifacts/bin/rg/$Configuration/net10.0"

if ($Branch -match '[/\\]|[.]{2}') {
    Write-Host "分支名不合法（不能含路径分隔符或 ..）: $Branch" -ForegroundColor Red
    exit 1
}

# ── 版本目录与 junction 指针 ──────────────────────────────────────────
# 指纹取主项目产物里所有 .dll/.exe 的「数量 + 最大写入时间」，与 Hub 的
# ComputeHubFingerprint 同构（HubLaunchCoordinator.ResolveHubLaunchPath）。
# 内容不变 → 指纹不变 → 复用同一版本目录（不重复写入，也避免无谓切指针）。
function Get-BuildFingerprint {
    param([string]$Dir)
    $maxTicks = 0L; $count = 0
    foreach ($f in Get-ChildItem $Dir -File -ErrorAction SilentlyContinue) {
        if ($f.Extension -in '.dll', '.exe') {
            $count++
            if ($f.LastWriteTimeUtc.Ticks -gt $maxTicks) { $maxTicks = $f.LastWriteTimeUtc.Ticks }
        }
    }
    return ('{0:x}-{1:x}' -f $count, $maxTicks)
}

$releasesRoot = "$jccRoot/releases"
if (-not (Test-Path $releasesRoot)) {
    New-Item -ItemType Directory -Force -Path $releasesRoot | Out-Null
}

$fingerprint = Get-BuildFingerprint -Dir $mainOutDir
$versionName = "$Branch-$fingerprint"
$deployDir = "$releasesRoot/$versionName"
$pointerPath = "$jccRoot/$Branch"

Write-Host "==> 版本目录: $versionName" -ForegroundColor Cyan

# 若该指纹目录已完整（上次部署成功过），直接复用，跳过装配与指针切换。
$reuseVersion = (Test-Path "$deployDir/jcc.exe") -and (Test-Path "$deployDir/jcc.deps.json")
if (-not (Test-Path $deployDir)) {
    New-Item -ItemType Directory -Force -Path $deployDir | Out-Null
}

if (-not $SkipBuild) {
    Write-Host "==> 全量编译..." -ForegroundColor Cyan
    & "$repoRoot/non_deliverables_tools/scripts/Build-AllDomains.ps1" -Configuration $Configuration
    if ($LASTEXITCODE -ne 0) {
        Write-Host "编译失败" -ForegroundColor Red
        exit 1
    }
}

if (-not (Test-Path $mainOutDir)) {
    Write-Host "主项目输出目录不存在: $mainOutDir" -ForegroundColor Red
    exit 1
}

if (-not (Test-Path $deployDir)) {
    New-Item -ItemType Directory -Force -Path $deployDir | Out-Null
}

# 辅助函数: 带重试的单文件拷贝。
# 部署时 jcc/JCC Hub 可能仍在运行，Copy-Item 会因目标 DLL 被占用直接失败；
# 以前只能人工重跑整个脚本（2026-12-11 实测两次）。这里做短退避重试，仍失败才抛。
function Copy-FileWithRetry {
    param([string]$Source, [string]$Destination, [int]$MaxAttempts = 3)
    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        try {
            Copy-Item -LiteralPath $Source -Destination $Destination -Force -ErrorAction Stop
            return
        } catch {
            if ($attempt -eq $MaxAttempts) {
                throw ("复制失败（目标可能被占用，已重试 {0} 次）: {1} -> {2}；{3}" -f $MaxAttempts, $Source, $Destination, $_.Exception.Message)
            }
            Start-Sleep -Seconds 2
        }
    }
}

# 辅助函数: 拷贝项目产物(exe/dll/json/pdb/xml)到部署目录
# RequiredProject 非空表示「这个卫星项目必须已编译」：缺产物时直接失败，不再静默跳过。
# 跳过是会隐藏事故的：部署目录里留着上一次的旧 exe，跑起来才 TypeLoadException
# （实测 jcc rg 就撞上：rg 工程从未编译，dev 目录一直是 11-05 的 jcc-rg.exe，
# 与新版 Abstractions.Primitives 不匹配，一跑就崩在 SearchOutputMode 上）。
function Copy-ProjectArtifacts {
    param([string]$SrcDir, [string]$DstDir, [string]$Label, [string]$RequiredProject = "")
    if (-not (Test-Path $SrcDir)) {
        if ($RequiredProject) {
            Write-Host ("  {0} 输出目录不存在: {1}" -f $Label, $SrcDir) -ForegroundColor Red
            Write-Host "  部署目录里可能还留着旧 exe，跑起来会类型不匹配。先编译：" -ForegroundColor Yellow
            Write-Host ("    dotnet build {0} -c {1}" -f $RequiredProject, $Configuration) -ForegroundColor Yellow
            exit 1
        }
        Write-Host "  $Label 输出目录不存在，跳过" -ForegroundColor Yellow
        return 0
    }
    $files = Get-ChildItem $SrcDir -File | Where-Object {
        $_.Extension -in '.dll', '.exe', '.json', '.pdb', '.xml'
    }
    $copied = 0
    foreach ($f in $files) {
        Copy-FileWithRetry -Source $f.FullName -Destination $DstDir
        $copied++
    }
    Write-Host "  ${Label}: $copied 个文件" -ForegroundColor Green
    # 目录存在但一个产物都没有 = 该工程从未成功编译/产物被清空。
    # 静默复制 0 个文件会把 dev/ 里上一次的旧 exe 留在原地,跑起来才炸(见上方 jcc rg 事故)。
    if ($copied -eq 0 -and $RequiredProject) {
        Write-Host ("  {0} 输出目录为空: {1}" -f $Label, $SrcDir) -ForegroundColor Red
        Write-Host "  部署目录里可能还留着旧 exe，跑起来会类型不匹配。先编译：" -ForegroundColor Yellow
        Write-Host ("    dotnet build {0} -c {1}" -f $RequiredProject, $Configuration) -ForegroundColor Yellow
        exit 1
    }
    return $copied
}

# 辅助函数: 跑一个原生命令并拿回输出与退出码。
# 本脚本 $ErrorActionPreference = "Stop"，被调 exe 正常业务失败时会往 stderr 写诊断，
# 直接 `& $exe ... 2>&1` 会把它变成终止性 NativeCommandError，验证步骤还没判断退出码就中断了。
function Invoke-Capture {
    param([string]$Exe, [string[]]$Arguments)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $output = & $Exe @Arguments 2>&1 | Out-String
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previous
    }
    [pscustomobject]@{ Code = $code; Output = $output }
}

# 版本目录已完整（同指纹重部署，可能正被 watch 占用）→ 跳过拷贝与装配，直接进入验证。
# 这是无缝升级的必要短路：对已加载的版本目录再写一次也会撞 DLL 锁。
if ($reuseVersion) {
    Write-Host "==> 版本目录已完整，复用（跳过拷贝/装配，避免触碰运行中的 DLL）" -ForegroundColor DarkGray
} else {
# ⚠️ 顺序有讲究：先插件，后主项目。
# gh/rg 是卫星项目，它们的输出目录里带着整套引擎 DLL（179 个文件，含 Abstractions.*）。
# 三个 exe 装进同一目录，谁后拷谁的同名 DLL 生效。若主项目先拷、插件后拷，插件里那份
# 可能更旧的 DLL 就会盖掉主项目刚编的 —— 症状是「部署完跑起来还是旧行为」，且没有任何报错。
# 实测踩过：gh 产物里 04:33 的 Abstractions.Primitives.Tools.dll 盖掉主项目 05:08 的版本，
# 导致部署后的 jcc 还在用旧版 node.yaml 校验（拒绝 mode: delegate）。
# 所以：插件先铺，主项目最后覆盖 —— 主项目是真正被消费的入口，必须是最新的那份。
Write-Host "==> 拷贝 gh 插件产物 ($ghOutDir -> $deployDir)..." -ForegroundColor Cyan
$null = Copy-ProjectArtifacts -SrcDir $ghOutDir -DstDir $deployDir -Label "gh 插件" -RequiredProject "modules/tools/gh/gh.csproj"

Write-Host "==> 拷贝 rg 插件产物 ($rgOutDir -> $deployDir)..." -ForegroundColor Cyan
$null = Copy-ProjectArtifacts -SrcDir $rgOutDir -DstDir $deployDir -Label "rg 插件" -RequiredProject "modules/tools/rg/rg.csproj"

# 前置守卫：主项目输出目录里有 JoinCode 编译时顺带拷进去的 jcc-gh.*（CopyJccGhRuntimeFiles 目标）。
# 只重编 gh、没重编 JoinCode 时，下面「主项目最后覆盖」会把刚铺的新插件换成那份旧的 ——
# 症状是「改了 gh 代码、编译成功、部署成功、行为没变」。实测踩过：dev/jcc-gh.dll 20:52 盖掉 21:09。
$ghPluginDll = Join-Path $ghOutDir "jcc-gh.dll"
$mainCopyDll = Join-Path $mainOutDir "jcc-gh.dll"
if ((Test-Path $ghPluginDll) -and (Test-Path $mainCopyDll)) {
    if ((Get-Item $ghPluginDll).LastWriteTime -gt (Get-Item $mainCopyDll).LastWriteTime.AddSeconds(2)) {
        Write-Host "  插件产物比主项目里的副本更新，主项目覆盖会回退插件行为。" -ForegroundColor Red
        Write-Host "  先重编主项目（或去掉 -SkipBuild 走全量）：" -ForegroundColor Yellow
        Write-Host "    dotnet build modules/apps/cli/JoinCode.csproj -c $Configuration" -ForegroundColor Yellow
        exit 1
    }
}

Write-Host "==> 拷贝主项目产物 ($mainOutDir -> $deployDir)..." -ForegroundColor Cyan
$null = Copy-ProjectArtifacts -SrcDir $mainOutDir -DstDir $deployDir -Label "主项目"

# ── 工具节点（ADR 0157）：13 个分组 exe + 委托执行器 ──────────────────
# 布局交给 Pack-ToolNodes.ps1 决定（tools/<组>/ + 委托 exe 在 tools/ 根），
# 这里只负责「装到哪」，避免部署脚本和打包脚本各写一套布局而慢慢对不上。
# jcc 侧无需任何环境变量：ResolveGroupExe 的第 3 条规则就是 <jcc.exe 所在目录>/tools/<组>/。
Write-Host "==> 装配工具节点 (tools/<组>/ -> $deployDir/tools)..." -ForegroundColor Cyan
$packArgs = @{
    TargetDir     = $deployDir
    Configuration = $Configuration
}
if ($SkipBuild) { $packArgs.SkipBuild = $true }
& "$repoRoot/non_deliverables_tools/scripts/Pack-ToolNodes.ps1" @packArgs
if ($LASTEXITCODE -ne 0) {
    Write-Host "  工具节点装配失败（见上方 [build-fail] / [missing]）" -ForegroundColor Red
    exit 1
}
} # end if (-not $reuseVersion)

Write-Host "==> 验证部署..." -ForegroundColor Cyan
$jccExe = "$deployDir/jcc.exe"
$ghDll = "$deployDir/jcc-gh.dll"
$rgExe = "$deployDir/jcc-rg.exe"
$depsJson = "$deployDir/jcc.deps.json"
$missing = @()
if (-not (Test-Path $jccExe)) { $missing += "jcc.exe" }
if (-not (Test-Path $ghDll)) { $missing += "jcc-gh.dll" }
if (-not (Test-Path $rgExe)) { $missing += "jcc-rg.exe" }
if (-not (Test-Path $depsJson)) { $missing += "jcc.deps.json" }
if ($missing.Count -gt 0) {
    Write-Host "  缺失文件: $($missing -join ', ')" -ForegroundColor Red
    exit 1
}
Write-Host "  核心文件: 通过" -ForegroundColor Green

# ── 逐项对账：部署目录里的主项目文件必须与主项目产物逐字节一致 ────────
# ADR 0132 要求部署后验证 DLL 时间戳，根因是「卫星项目同名文件盖掉主项目」这个坑反复出现。
# 只查时间戳/长度不够：实测旧 jcc.exe 与新 jcc.exe 同为 162304 字节但哈希不同，
# 旧 jcc 无 gh 命令节点 → `jcc gh --version` 报「缺少 gh 分组」（TASK134 A1）。改用 SHA256 逐字节对账。
$mismatches = @()
$mainPayload = @(Get-ChildItem $mainOutDir -File | Where-Object { $_.Extension -in '.dll', '.exe', '.json' })
foreach ($f in $mainPayload) {
    $dst = Join-Path $deployDir $f.Name
    if (-not (Test-Path $dst)) {
        $mismatches += "$($f.Name) 未部署"
        continue
    }
    $srcHash = (Get-FileHash -Path $f.FullName -Algorithm SHA256).Hash
    $dstHash = (Get-FileHash -Path $dst -Algorithm SHA256).Hash
    if ($srcHash -ne $dstHash) {
        $mismatches += ("{0} 与产物不一致: 产物 {1} / 部署 {2}" -f $f.Name, $srcHash.Substring(0, 12), $dstHash.Substring(0, 12))
    }
}
if ($mismatches.Count -gt 0) {
    Write-Host ("  主项目产物与部署不一致 {0} 项（多半是卫星项目同名文件后拷覆盖）:" -f $mismatches.Count) -ForegroundColor Red
    $mismatches | Select-Object -First 6 | ForEach-Object { Write-Host "    $_" -ForegroundColor Red }
    exit 1
}
Write-Host ("  主项目 {0} 个文件与产物逐项一致" -f $mainPayload.Count) -ForegroundColor Green

# ── 行为验证：光有文件不算部署成功，得能跑出事来 ────────────────────
# ① 工具节点能被 jcc 以「零环境变量」发现（靠 <jcc 目录>/tools/<组>/ 这条规则）
# ② 委托链路真的解析到 tools/ 根那份 jcc-gh（而不是 PATH 上的旧部署）
# ③ 本地实现工具真能执行并返回 0
$toolsDir = "$deployDir/tools"
$toolGroups = @(Get-ChildItem $toolsDir -Directory -ErrorAction SilentlyContinue)
Write-Host "  工具节点: $($toolGroups.Count) 组，委托执行器: $(if (Test-Path "$toolsDir/jcc-gh.exe") { 'jcc-gh.exe 就位' } else { '缺失' })" -ForegroundColor Green

$githubExe = "$toolsDir/github/jcc-tool-github.exe"
if (Test-Path $githubExe) {
    $probe = Invoke-Capture -Exe $githubExe -Arguments @("--list-local")
    $selfReport = $probe.Output
    if ($selfReport -match 'delegate_path=(\S+)') {
        $delegated = $Matches[1]
        if (Test-Path $delegated) {
            # 必须命中部署目录里的那份，否则说明还在用 PATH 上的旧 exe。
            # 用 GetFullPath 归一化再比：exe 自报的是反斜杠，脚本里的 $toolsDir 是正斜杠。
            $delegatedFull = [System.IO.Path]::GetFullPath($delegated)
            $toolsFull = [System.IO.Path]::GetFullPath($toolsDir)
            if ($delegatedFull.StartsWith($toolsFull, [System.StringComparison]::OrdinalIgnoreCase)) {
                Write-Host "  委托链路: $delegatedFull" -ForegroundColor Green
            } else {
                Write-Host "  委托链路指向部署目录之外: $delegatedFull（应命中 $toolsFull）" -ForegroundColor Red
                exit 1
            }
        } else {
            Write-Host "  委托链路指向的文件不存在: $delegated" -ForegroundColor Red
            exit 1
        }
    } else {
        Write-Host "  github 组未自报 delegate_path（委托 exe 没找到，调用会退出 3）" -ForegroundColor Red
        exit 1
    }
} else {
    Write-Host "  缺少 $githubExe" -ForegroundColor Red
    exit 1
}

$probeFile = "$repoRoot/AGENTS.md"
if (Test-Path "$toolsDir/file/jcc-tool-file.exe") {
    # 必须走 `jcc tool call`：工具组 exe 已嵌入 CLI-AUTH 策略，直接执行会被
    # Auth.Missing 拒绝（退出 126），旧写法 `jcc-tool-file.exe read` 于是永远假失败。
    $readProbe = Invoke-Capture -Exe $jccExe -Arguments @("tool", "call", "file", "read", "--file_path", $probeFile)
    if ($readProbe.Code -eq 0 -and $readProbe.Output -match "AGENTS\.md") {
        Write-Host "  本地工具实跑: file/read -> 0" -ForegroundColor Green
    } else {
        Write-Host "  本地工具实跑失败: file/read -> $($readProbe.Code)" -ForegroundColor Red
        ($readProbe.Output -split "`r?`n" | Select-Object -First 3) | ForEach-Object { Write-Host "    $_" -ForegroundColor Yellow }
        exit 1
    }
}

# jcc 侧零配置发现：不带 JCC_CLI_TOOLS_DIR 也要能列出工具树
# 期望组数/工具数从 cli_groups.yaml 现算，工具增删不再需要改部署脚本
$groupsYaml = Get-Content "$repoRoot/resources/tools/cli_groups.yaml" -Raw
$expectedGroups = ([regex]::Matches($groupsYaml, '(?m)^  - id:\s*\S+')).Count
$expectedTools = 0
foreach ($match in [regex]::Matches($groupsYaml, '(?m)^    tools:\s*(\d+)')) {
    $expectedTools += [int]$match.Groups[1].Value
}
$jccProbe = Invoke-Capture -Exe $jccExe -Arguments @("tool", "tree")
if ($jccProbe.Code -eq 0 -and $jccProbe.Output -match "共\s*$expectedGroups\s*组\s*/\s*$expectedTools\s*个工具") {
    Write-Host "  jcc tool tree: 零环境变量发现 $expectedGroups 组 / $expectedTools 工具" -ForegroundColor Green
} else {
    Write-Host "  jcc tool tree 未按预期发现工具节点（退出码 $($jccProbe.Code)）" -ForegroundColor Red
    ($jccProbe.Output -split "`r?`n" | Select-Object -First 6) | ForEach-Object { Write-Host "    $_" -ForegroundColor Yellow }
    exit 1
}

# 用户实际入口的 gh 命令验证：必须由部署目录的 jcc.exe 路由到 jcc-gh.exe。
# TASK134 A1：C6 曾经的验收只直调 jcc-gh.exe 绕过 CLI，旧 CLI 无 gh 命令节点时照样绿。
# 判据是 `jcc gh --version` exit 0 且输出含 "jcc gh (jcc-gh)"。
$ghProbe = Invoke-Capture -Exe $jccExe -Arguments @("gh", "--version")
if ($ghProbe.Code -eq 0 -and $ghProbe.Output -match 'jcc gh \(jcc-gh\)') {
    Write-Host "  jcc gh --version: 部署入口路由正常" -ForegroundColor Green
} else {
    Write-Host "  jcc gh --version 失败（退出码 $($ghProbe.Code)）—— CLI 路由或 jcc-gh.exe 不同步" -ForegroundColor Red
    ($ghProbe.Output -split "`r?`n" | Select-Object -First 6) | ForEach-Object { Write-Host "    $_" -ForegroundColor Yellow }
    exit 1
}

# 写版本标识文件：包装脚本 `jcc which` / `jcc versions` 读它显示实际版本，
# 不必在 bash 里解析 Windows junction 目标。写新文件不覆盖已加载 DLL，安全。
try {
    [System.IO.File]::WriteAllText("$deployDir/version.txt", "$versionName`n", [System.Text.UTF8Encoding]::new($false))
} catch {
    Write-Host "  版本标识写入失败（不影响部署）: $($_.Exception.Message)" -ForegroundColor Yellow
}

Write-Host "  验证通过" -ForegroundColor Green

# ── 切 junction 指针（无缝升级的关键一步）──────────────────────────────
# $pointerPath（如 jcc.d/dev）应是 junction 指向当前版本目录。
# 三种现状分别处理：
#   ① 已是 junction 且指向本版本 → 无需切换（幂等重部署）
#   ② 已是 junction 指向旧版本 → 删旧 junction + 建新 junction（老版本目录保留给运行中进程）
#   ③ 是首次升级的实体目录（老布局）→ 把实体内容归档为 legacy 版本目录，再建 junction 指回新版本
# 用 .NET Directory.Delete 只删 junction 链接本身（不递归目标），即使目标 DLL 被 watch 锁定也能删。
function Get-JunctionTarget {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($item -and $item.LinkType -eq 'Junction') { return ($item.Target -join ',') }
    return $null
}

$needSwitch = $true
$existingTarget = Get-JunctionTarget -Path $pointerPath
if ($existingTarget) {
    $existingFull = [System.IO.Path]::GetFullPath($existingTarget)
    $deployFull = [System.IO.Path]::GetFullPath($deployDir)
    if ([string]::Equals($existingFull, $deployFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        $needSwitch = $false
        Write-Host "==> 指针已指向 $versionName，无需切换" -ForegroundColor Green
    }
}

if ($needSwitch) {
    # 实体目录（老布局）→ 归档为 legacy 版本，腾出 junction 位置。
    if ((Test-Path -LiteralPath $pointerPath) -and -not $existingTarget) {
        $legacyName = "$Branch-legacy-$(Get-Date -Format 'yyyyMMddHHmmss')"
        $legacyPath = "$releasesRoot/$legacyName"
        Write-Host "==> 首次升级：归档实体目录 $Branch -> $legacyName" -ForegroundColor Cyan
        [System.IO.Directory]::Move($pointerPath, $legacyPath)
        Write-Host "  老布局已归档: $legacyPath（保留给运行中的 watch）" -ForegroundColor DarkGray
    }

    # 先建到临时 junction，再删旧 + rename，把「无指针」窗口压到一次原子 rename。
    $tmpPointer = "$jccRoot/$Branch.pending"
    if (Test-Path -LiteralPath $tmpPointer) { [System.IO.Directory]::Delete($tmpPointer) }
    New-Item -ItemType Junction -Path $tmpPointer -Target $deployDir | Out-Null
    if (Test-Path -LiteralPath $pointerPath) {
        # junction 用 .NET 非递归删除；若是实体目录（上面已 Move 走，正常不会到这里）则拒绝。
        $pi = Get-Item -LiteralPath $pointerPath -Force
        if ($pi.LinkType -ne 'Junction') {
            Write-Host "  指针路径仍是实体目录，拒绝覆盖: $pointerPath" -ForegroundColor Red
            exit 1
        }
        [System.IO.Directory]::Delete($pointerPath)
    }
    [System.IO.Directory]::Move($tmpPointer, $pointerPath)
    Write-Host "==> 指针已切换: $Branch -> $versionName" -ForegroundColor Green
}

# ── 可选：清理未占用的旧版本目录 ──────────────────────────────────────
if ($RetireOld) {
    Write-Host "==> 清理未占用的旧版本..." -ForegroundColor Cyan
    $currentFull = [System.IO.Path]::GetFullPath($deployDir)
    # 被占用判据：任何 jcc / jcc-gh / jcchub 进程的主模块落在版本目录内。
    $inUsePrefixes = @()
    foreach ($procName in @('jcc', 'jcc-gh', 'jcchub')) {
        foreach ($proc in Get-Process -Name $procName -ErrorAction SilentlyContinue) {
            try {
                $mainModule = $proc.MainModule
                $mod = if ($null -ne $mainModule) { $mainModule.FileName } else { $null }
                if ($mod) {
                    $dir = [System.IO.Path]::GetDirectoryName($mod)
                    if ($dir) { $inUsePrefixes += ([System.IO.Path]::GetFullPath($dir).TrimEnd('\') + '\') }
                }
            } catch { <# 无权读取主模块： conservative 跳过，视为占用 #> }
        }
    }
    # 预检：整目录所有文件都能独占打开才允许删。
    # 不能只靠「进程主模块落在目录内」判占用：被映射的 DLL 可能由 ShellExecute 启动的
    # 第三方进程、调试器或另一个用户会话持有，进程名不在白名单里。
    # Directory.Delete(recursive) 遇到被占用文件会「删一半再抛异常」，把旧版本拆坏
    # （Hub 的 CleanupStaleHubCopies 有同样的教训）。必须先整体预检，再一次性删。
    function Test-DirectoryFullyFree {
        param([string]$Dir)
        foreach ($file in [System.IO.Directory]::GetFiles($Dir, '*', [System.IO.SearchOption]::AllDirectories)) {
            $h = $null
            try {
                $h = [System.IO.File]::Open($file, 'Open', 'ReadWrite', 'None')
            } catch {
                return $false
            } finally {
                if ($null -ne $h) { $h.Dispose() }
            }
        }
        return $true
    }

    $retired = 0
    foreach ($rel in Get-ChildItem $releasesRoot -Directory) {
        $relFull = [System.IO.Path]::GetFullPath($rel.FullName)
        if ([string]::Equals($relFull, $currentFull, [System.StringComparison]::OrdinalIgnoreCase)) { continue }
        $occupied = $false
        foreach ($prefix in $inUsePrefixes) {
            if ($relFull.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { $occupied = $true; break }
        }
        if ($occupied) {
            Write-Host "  跳过（进程主模块占用）: $($rel.Name)" -ForegroundColor DarkGray
            continue
        }
        if (-not (Test-DirectoryFullyFree -Dir $rel.FullName)) {
            Write-Host "  跳过（文件被独占锁定，跳过以免删坏）: $($rel.Name)" -ForegroundColor DarkGray
            continue
        }
        try {
            [System.IO.Directory]::Delete($rel.FullName, $true)
            Write-Host "  已清理: $($rel.Name)" -ForegroundColor DarkGray
            $retired++
        } catch {
            Write-Host "  清理失败（跳过）: $($rel.Name) - $($_.Exception.Message)" -ForegroundColor Yellow
        }
    }
    Write-Host "  清理 $retired 个旧版本" -ForegroundColor Green
}

Write-Host "==> 部署完成: $deployDir" -ForegroundColor Green
Write-Host "==> 当前指针: $pointerPath -> $((Get-Item -LiteralPath $pointerPath -Force).Target -join ',')" -ForegroundColor Green
exit 0
