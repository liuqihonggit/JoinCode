# Build-AllDomains.ps1 — 全仓编译检查（防复发 B，TASK070 CI #959 事故）
# 用途: 跨域契约变更（接口新增成员/协议扩展/共享 DTO 变更）后，本地全量编译 16 域 + 卫星项目，
#       不等 CI 就暴露其他域的实现遗漏（如 fake 实现漏 CS0535）。
#
# 用法（日常优先按需，别动不动跑全量）:
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed
#       只编译 git 改动涉及的 csproj，秒级。AI 助手日常改代码后用这个。
#       *** 契约面改动（interfaces/ models/ Directory.Build.*）会自动升级为全仓编译 ***：
#       按需模式只编「改动文件所在的 csproj」，看不到实现方/消费方（测试 fake 尤甚），
#       IEventConsumer 加一个可选参数 → 接口项目绿、4 个测试 fake CS0535、CI 9 个 job 同时红（PR #723）就是这条路。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -LastCommit
#       连同最近一次提交一起算改动范围（刚提交完想复核时用）。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -Since HEAD~3
#       把最近 N 次提交纳入改动范围，复核刚做完的一批改动。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -NoAnalyzers
#       按需编译且关闭 JCC/NET 分析器与生成文件落盘，最快。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1
#       完整全仓（分钟级）：JoinCode.slnx + native_tui/native_gui（UI 域不在 JoinCode.slnx 内，默认一并编译）。
#       跨域契约变更 / CI 前才用。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -NoAnalyzers
#       全仓但关分析器，明显提速；编译器错误（CS0535 等）仍会暴露。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Domains a,b,c
#       按域编译（16 域 slnx + 卫星项目）。
# 退出码: 0=全部成功; 1=存在失败
param(
    [string]$Domains = "",
    [string]$Configuration = "Debug",
    [string]$Since = "",
    [switch]$Changed,
    [switch]$LastCommit,
    [switch]$NoAnalyzers,
    [switch]$IncludeUntracked
)

$ErrorActionPreference = "Continue"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $repoRoot

function Resolve-ToolPath {
    param([string]$Name, [string[]]$Candidates)
    $cmd = Get-Command $Name -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -ne $cmd) { return $cmd.Source }
    foreach ($candidate in $Candidates) {
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    return $null
}

$script:dotnetExe = Resolve-ToolPath -Name 'dotnet' -Candidates @('C:\Program Files\dotnet\dotnet.exe')
$script:gitExe = Resolve-ToolPath -Name 'git' -Candidates @('C:\Program Files\Git\cmd\git.exe')
if ($null -eq $script:dotnetExe) {
    Write-Host "[GEN065] 找不到 dotnet 可执行文件：PATH 与常见安装路径均不可用。请安装 .NET SDK 或把 dotnet 加入 PATH。" -ForegroundColor Red
    Pop-Location
    exit 1
}
if ($Changed -and $null -eq $script:gitExe) {
    Write-Host "[GEN065] -Changed 模式需要 git：PATH 与常见安装路径均不可用。请安装 Git 或把 git 加入 PATH。" -ForegroundColor Red
    Pop-Location
    exit 1
}

$analyzerArgs = @()
if ($NoAnalyzers) {
    $analyzerArgs = @(
        "/p:JccAnalyzers=false",
        "/p:EnableNETAnalyzers=false",
        "/p:EnforceCodeStyleInBuild=false",
        "/p:EmitCompilerGeneratedFiles=false"
    )
}

# 契约面路径 — 命中即代表「别人怎么实现/消费我」变了，按需编译不构成验证：
# 只编接口项目永远绿，断裂发生在实现方（含 test/ 下的 fake），只有编实现方才报 CS0535。
$script:ContractSurfacePattern = '[./](interfaces|models)/|Directory\.Build\.(props|targets)$'

function Get-ChangedFiles {
    param([string]$Root)

    $files = @()
    $files += @(& $script:gitExe diff --name-only --diff-filter=ACMR HEAD)
    $files += @(& $script:gitExe diff --name-only --diff-filter=ACMR --cached)
    if ($LastCommit) {
        $files += @(& $script:gitExe diff --name-only --diff-filter=ACMR HEAD~1 HEAD)
    }
    if (-not [string]::IsNullOrWhiteSpace($Since)) {
        $files += @(& $script:gitExe diff --name-only --diff-filter=ACMR $Since HEAD)
    }
    if ($IncludeUntracked) {
        $files += @(& $script:gitExe ls-files --others --exclude-standard)
    }
    return @($files | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object -Unique)
}

function Get-ChangedProjectPaths {
    param([string]$Root, [string[]]$ChangedFiles)

    $projects = @()
    foreach ($file in $ChangedFiles) {
        if ([string]::IsNullOrWhiteSpace($file)) { continue }
        if ($file -notmatch '\.(cs|csproj|props|targets)$') { continue }
        $full = Join-Path $Root $file
        $dir = Split-Path -Parent $full
        while ($dir -and $dir.Length -ge $Root.Length) {
            $candidate = Get-ChildItem -Path $dir -Filter *.csproj -File -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($null -ne $candidate) {
                $projects += $candidate.FullName
                break
            }
            $parent = Split-Path -Parent $dir
            if ($parent -eq $dir) { break }
            $dir = $parent
        }
    }
    return @($projects | Sort-Object -Unique)
}

function Invoke-BuildTarget {
    param([string]$Target, [string[]]$ExtraArgs, [string[]]$AnalyzerArgs)

    Write-Host ">>> dotnet build $Target ..." -ForegroundColor Cyan
    $buildArgs = @("build", $Target, "-c", $Configuration, "--nologo", "-v", "q") + $ExtraArgs + $AnalyzerArgs
    $log = Join-Path $env:TEMP ("jcc_build_" + [guid]::NewGuid().ToString("N") + ".log")
    & $script:dotnetExe @buildArgs 2>&1 | Tee-Object -FilePath $log | Out-Null
    $code = $LASTEXITCODE

    # NETSDK1004「缺少 project.assets.json」= 只是没 restore 过(--no-restore / 新加项目),
    # 不是编译错误。旧行为: 整仓 20+ 项目一起红、刷 30 行报错、Deploy 中途退出把 dev/ 留成半残。
    # 现在: 检测到就自动 restore 一次再重试,不让「没还原」冒充「代码坏了」。
    if ($code -ne 0 -and (Select-String -Path $log -Pattern "NETSDK1004" -Quiet)) {
        Write-Host "    检测到 NETSDK1004(缺 project.assets.json),自动 restore 后重试一次..." -ForegroundColor Yellow
        & $script:dotnetExe restore $Target --nologo -v q 2>&1 | Out-Null
        & $script:dotnetExe @buildArgs 2>&1 | Tee-Object -FilePath $log | Out-Null
        $code = $LASTEXITCODE
    }

    if ($code -ne 0) {
        $errors = @(Select-String -Path $log -Pattern "error" | Select-Object -First 30)
        if ($errors.Count -eq 0) {
            Write-Host "    无直接 error 行（可能被 MSB4181/级联失败掩盖），请查看日志" -ForegroundColor Yellow
        }
        $errors | ForEach-Object { Write-Host "    $_" -ForegroundColor Yellow }
        Write-Host "    日志: $log" -ForegroundColor Yellow
    }
    return $code
}

# 按需编译 — 日常默认推荐路径
if ($Changed) {
    $changedFiles = @(Get-ChangedFiles -Root $repoRoot)
    $contractHits = @($changedFiles | Where-Object { $_ -match $script:ContractSurfacePattern })
    if ($contractHits.Count -gt 0) {
        Write-Host "[契约面] 改动命中接口/模型层 $($contractHits.Count) 个文件 — 按需模式看不到实现方（fake/消费方），自动升级全仓编译。" -ForegroundColor Yellow
        $contractHits | Select-Object -First 5 | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkYellow }
        $Changed = $false
        $Domains = ""
    }
}

if ($Changed) {
    $projects = @(Get-ChangedProjectPaths -Root $repoRoot -ChangedFiles $changedFiles)
    if ($projects.Count -eq 0) {
        Write-Host "无源码改动，跳过编译。" -ForegroundColor Green
        Pop-Location
        exit 0
    }
    Write-Host "按需编译 $($projects.Count) 个项目:" -ForegroundColor Cyan
    $failed = @()
    foreach ($project in $projects) {
        $code = Invoke-BuildTarget -Target $project -ExtraArgs @() -AnalyzerArgs $analyzerArgs
        if ($code -ne 0) { $failed += $project }
    }
    if ($failed.Count -gt 0) {
        Write-Host "失败项目: $($failed -join ', ')" -ForegroundColor Red
        Pop-Location
        exit 1
    }
    Write-Host "按需编译全部通过 ($($projects.Count) 个项目)" -ForegroundColor Green
    Pop-Location
    exit 0
}

# 完整全仓 — 默认覆盖 JoinCode.slnx + native_tui/native_gui（这两个域不在 JoinCode.slnx 内，
# 遗漏会放过跨域契约漂移：TASK099 B7 实测 GoalEngine/INodeRegistry 成员变更只被 UI 域编译暴露）
if ($Domains -eq "") {
    $fullTargets = @(
        # 工具节点(13 组 exe)以 Analyzer 形式引用 CliPermission.Analyzer,但它不在 JoinCode.slnx 里,
        # 干净树上先编一遍,否则装配工具节点时 CS0006「找不到 CliPermission.Analyzer.dll」整组失败。
        @{ Domain = "generators"; Target = "modules/generators/cli_permission_analyzer/CliPermission.Analyzer.csproj"; Extra = @() },
        @{ Domain = "solution";   Target = "build/sln/JoinCode.slnx"; Extra = @("--no-restore") },
        @{ Domain = "native_tui"; Target = "native_tui/native_tui.slnx"; Extra = @() },
        @{ Domain = "native_gui"; Target = "native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj"; Extra = @() },
        @{ Domain = "native_gui"; Target = "native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj"; Extra = @() }
    )
    $fullResults = @()
    $fullFailed = @()
    foreach ($t in $fullTargets) {
        $code = Invoke-BuildTarget -Target $t.Target -ExtraArgs $t.Extra -AnalyzerArgs $analyzerArgs
        $ok = $code -eq 0
        $fullResults += [pscustomobject]@{ Domain = $t.Domain; Target = $t.Target; Ok = $ok }
        if (-not $ok) { $fullFailed += $t.Target }
    }
    Write-Host ""
    Write-Host "===== 编译结果 =====" -ForegroundColor Cyan
    $fullResults | Format-Table Domain, Ok -AutoSize | Out-String | Write-Host
    if ($fullFailed.Count -gt 0) {
        Write-Host "失败 target: $($fullFailed -join ', ')" -ForegroundColor Red
        Pop-Location
        exit 1
    }
    Write-Host "全部通过" -ForegroundColor Green
    Pop-Location
    exit 0
}

# 按域编译模式
$allSolutions = @(
    "modules/abstractions/module.slnx",
    "modules/async_primitives/module.slnx",
    "modules/collections/module.slnx",
    "modules/cognition/module.slnx",
    "modules/composition/module.slnx",
    "modules/generators/module.slnx",
    "modules/guard/module.slnx",
    "modules/llm/module.slnx",
    "modules/mcp/module.slnx",
    "modules/perception/module.slnx",
    "modules/persistence/module.slnx",
    "modules/plugins/module.slnx",
    "modules/services/module.slnx",
    "modules/storage/module.slnx",
    "modules/tools/module.slnx",
    "modules/apps/module.slnx",
    "native_tui/native_tui.slnx"
)

$csprojTargets = @(
    @{ Domain = "test";       Target = "test/unit/host.tests/Host.Tests.csproj" },
    @{ Domain = "native_gui"; Target = "native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj" },
    @{ Domain = "native_gui"; Target = "native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj" }
)

$wanted = $Domains.Split(",") | ForEach-Object { $_.Trim() }
$targets = @()
foreach ($sln in $allSolutions) {
    if ((Test-Path $sln) -and ($wanted -contains ($sln -split "/")[0])) {
        $targets += @{ Domain = ($sln -split "/")[0]; Target = $sln }
    }
}
$targets += $csprojTargets | Where-Object { (Test-Path $_.Target) -and ($wanted -contains $_.Domain) }

$results = @()
$failed = @()
foreach ($t in $targets) {
    $code = Invoke-BuildTarget -Target $t.Target -ExtraArgs @() -AnalyzerArgs $analyzerArgs
    $ok = $code -eq 0
    $results += [pscustomobject]@{ Domain = $t.Domain; Target = $t.Target; Ok = $ok }
    if (-not $ok) { $failed += $t.Target }
}

Write-Host ""
Write-Host "===== 编译结果 =====" -ForegroundColor Cyan
$results | Format-Table Domain, Ok -AutoSize | Out-String | Write-Host
if ($failed.Count -gt 0) {
    Write-Host "失败 solution: $($failed -join ', ')" -ForegroundColor Red
    Pop-Location
    exit 1
}
Write-Host "全部通过" -ForegroundColor Green
Pop-Location
exit 0
