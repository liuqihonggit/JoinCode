# Build-AllDomains.ps1 — 全仓编译检查（防复发 B，TASK070 CI #959 事故）
# 用途: 跨域契约变更（接口新增成员/协议扩展/共享 DTO 变更）后，本地全量编译 16 域 + 卫星项目，
#       不等 CI 就暴露其他域的实现遗漏（如 fake 实现漏 CS0535）。
#
# 性能约定（对齐 CI）:
#   - 一次 MSBuild 调用构建「临时总解决方案」，共享依赖只编一次；不再逐项目 foreach dotnet build。
#   - 默认 Fast 模式：JccAnalyzers 开、内置 NET 分析器关、生成文件不落盘（EmitCompilerGeneratedFiles=false）。
#     生成文件落盘是本机最大的隐藏成本（实测 62s → 16s），只有调试源生成器时才需要打开。
#   - -Full 恢复全部分析器与生成文件落盘（提交前/发布前用）。
#   - 默认多进程 -m；构建日志写到 .xxx/logs/build，失败可回看。
#
# 用法（日常优先按需，别动不动跑全量）:
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed
#       只编译 git 改动涉及的 csproj，秒级。AI 助手日常改代码后用这个。
#       *** 契约面改动（interfaces/ models/ Directory.Build.*）会自动升级为全仓编译 ***。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -LastCommit
#       连同最近一次提交一起算改动范围（刚提交完想复核时用）。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -Since HEAD~3
#       把最近 N 次提交纳入改动范围，复核刚做完的一批改动。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -NoAnalyzers
#       按需编译且关闭 JCC/NET 分析器，最快。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1
#       完整全仓（默认 Fast）：JoinCode.slnx + native_tui/native_gui（UI 域不在 JoinCode.slnx 内）。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Full
#       完整全仓 + 全部分析器 + 生成文件落盘（提交前/发布前）。
#   pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Dev
#       完整全仓的瘦身版（JoinCode.Dev.slnx），用于日常迭代。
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
    [switch]$Full,
    [switch]$Dev,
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

# === 模式 → MSBuild 属性（对齐 build/build.ps1 与 CI contract-compile） ===
if ($Full) {
    $modeName = "Full"
    $analyzerArgs = @(
        "/p:JccAnalyzers=true",
        "/p:EnableNETAnalyzers=true",
        "/p:AnalysisLevel=latest",
        "/p:EmitCompilerGeneratedFiles=true"
    )
} elseif ($NoAnalyzers) {
    $modeName = "Fast(no-analyzers)"
    $analyzerArgs = @(
        "/p:JccAnalyzers=false",
        "/p:EnableNETAnalyzers=false",
        "/p:AnalysisLevel=none",
        "/p:EmitCompilerGeneratedFiles=false"
    )
} else {
    $modeName = "Fast"
    $analyzerArgs = @(
        "/p:JccAnalyzers=true",
        "/p:EnableNETAnalyzers=false",
        "/p:AnalysisLevel=none",
        "/p:EmitCompilerGeneratedFiles=false"
    )
}

# 构建期公共参数:
#   -m                多进程（CI 同款）
#   SkipJccHostSync   编译检查不搬运 jcc.exe，避免与 CLI 清理 tree-sitter 临时 DLL 的 Copy 竞态
# 不传 -nodeReuse:false：保留 MSBuild 节点复用，实测同一改动集 17.5s → 9s。
$commonBuildArgs = @("-m", "/p:SkipJccHostSync=true")

# 契约面/资源面路径 — 命中即代表「别人怎么实现/消费我」或「生成器输入」变了，按需编译不构成验证：
#   - 接口/模型层：只编接口项目永远绿，断裂发生在实现方（含 test/ 下的 fake），只有编实现方才报 CS0535；
#   - resources/**/*.yaml|json：服务/节点/插件/提示词等生成器 AdditionalFiles，改 YAML 不编就等于没验；
#   - *.slnx：方案结构变化可能引入新项目依赖边。
$script:ContractSurfacePattern = '[./](interfaces|models)/|Directory\.Build\.(props|targets)$|^resources/.*\.(ya?ml|json)$|\.slnx$'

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

function Get-ProjectsFromSolution {
    param([string]$SolutionPath)
    if (-not (Test-Path $SolutionPath)) { return @() }
    $fullPath = [System.IO.Path]::GetFullPath((Join-Path $repoRoot $SolutionPath))
    $solutionDir = Split-Path -Parent $fullPath
    $xml = [xml](Get-Content -LiteralPath $fullPath -Raw)
    $projects = @()
    foreach ($node in $xml.SelectNodes("//Project")) {
        if ($null -eq $node.Path) { continue }
        $projects += [System.IO.Path]::GetFullPath((Join-Path $solutionDir $node.Path))
    }
    return $projects
}

function New-TempSolution {
    param([string[]]$Projects, [string]$Name)

    $buildDir = Join-Path $repoRoot ".xxx/build"
    New-Item -ItemType Directory -Path $buildDir -Force | Out-Null
    $slnxPath = Join-Path $buildDir ($Name + ".slnx")
    $lines = @("<Solution>")
    foreach ($project in ($Projects | Sort-Object -Unique)) {
        $relative = [System.IO.Path]::GetRelativePath($buildDir, $project).Replace("\", "/")
        $lines += "  <Project Path=`"$relative`" />"
    }
    $lines += "</Solution>"
    Set-Content -LiteralPath $slnxPath -Value $lines -Encoding utf8
    return $slnxPath
}

function Invoke-BuildProjects {
    param([string[]]$Projects, [string]$Name)

    $projects = @($Projects | Where-Object { $_ } | Sort-Object -Unique)
    if ($projects.Count -eq 0) {
        Write-Host "无项目需要编译。" -ForegroundColor Green
        return 0
    }

    $slnx = New-TempSolution -Projects $projects -Name $Name
    $logDir = Join-Path $repoRoot ".xxx/logs/build"
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
    $log = Join-Path $logDir ("{0}-{1}.log" -f (Get-Date -Format "yyyyMMdd-HHmmss"), $Name)

    Write-Host ""
    Write-Host "[build] 模式=$modeName 项目=$($projects.Count) 配置=$Configuration" -ForegroundColor Cyan
    Write-Host "[build] 临时解决方案: $slnx" -ForegroundColor DarkGray

    $buildSw = [System.Diagnostics.Stopwatch]::StartNew()
    # -v m 让 226 个项目的编译过程持续有输出（避免看起来「卡住」），日志同时落盘。
    & $script:dotnetExe build $slnx -c $Configuration --no-restore --nologo -v m @commonBuildArgs @analyzerArgs 2>&1 |
        Tee-Object -FilePath $log | Out-Null
    $buildCode = $LASTEXITCODE
    $buildSw.Stop()

    # 缺 project.assets.json 只说明没 restore 过（新工程/干净树），不是代码坏了：
    # 自动 restore 一次再重试，不把「没还原」冒充「编译失败」，也不让每次日常编译都付 restore 税。
    if ($buildCode -ne 0 -and (Select-String -Path $log -Pattern "NETSDK1004|project.assets.json" -Quiet)) {
        Write-Host "[build] 检测到未还原项目，自动 restore 后重试一次..." -ForegroundColor Yellow
        $restoreSw = [System.Diagnostics.Stopwatch]::StartNew()
        & $script:dotnetExe restore $slnx --nologo -v q 2>&1 | Tee-Object -FilePath ($log + ".restore.log") | Out-Null
        $restoreCode = $LASTEXITCODE
        $restoreSw.Stop()
        if ($restoreCode -ne 0) {
            Write-Host "[build] restore 失败（$($restoreSw.Elapsed.ToString('mm\:ss\.ff'))），日志: $log.restore.log" -ForegroundColor Red
            return $restoreCode
        }
        $buildSw = [System.Diagnostics.Stopwatch]::StartNew()
        & $script:dotnetExe build $slnx -c $Configuration --no-restore --nologo -v m @commonBuildArgs @analyzerArgs 2>&1 |
            Tee-Object -FilePath $log | Out-Null
        $buildCode = $LASTEXITCODE
        $buildSw.Stop()
        Write-Host "[build] restore $($restoreSw.Elapsed.ToString('mm\:ss\.ff')) + build $($buildSw.Elapsed.ToString('mm\:ss\.ff'))" -ForegroundColor DarkGray
    }

    if ($buildCode -ne 0) {
        Write-Host "[build] 编译失败（$($buildSw.Elapsed.ToString('mm\:ss\.ff'))），日志: $log" -ForegroundColor Red
        $errors = @(Select-String -Path $log -Pattern "error" | Select-Object -First 30)
        if ($errors.Count -eq 0) {
            Write-Host "    无直接 error 行（可能被 MSB4181/级联失败掩盖），请查看日志" -ForegroundColor Yellow
        }
        $errors | ForEach-Object { Write-Host "    $_" -ForegroundColor Yellow }
        return $buildCode
    }

    Write-Host "[build] 通过：$($projects.Count) 个项目，用时 $($buildSw.Elapsed.ToString('mm\:ss\.ff'))" -ForegroundColor Green
    Write-Host "[build] 日志: $log" -ForegroundColor DarkGray
    return 0
}

# 按需编译 — 日常默认推荐路径
if ($Changed) {
    $changedFiles = @(Get-ChangedFiles -Root $repoRoot)
    $contractHits = @($changedFiles | Where-Object { $_ -match $script:ContractSurfacePattern })
    if ($contractHits.Count -gt 0) {
        Write-Host "[全仓] 改动命中契约面/资源生成输入 $($contractHits.Count) 个文件 — 自动升级全仓编译。" -ForegroundColor Yellow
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
    $projects | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
    $code = Invoke-BuildProjects -Projects $projects -Name "changed"
    Pop-Location
    exit $code
}

# 完整全仓 — 默认覆盖 JoinCode.slnx + native_tui/native_gui（这两个域不在 JoinCode.slnx 内，
# 遗漏会放过跨域契约漂移：TASK099 B7 实测 GoalEngine/INodeRegistry 成员变更只被 UI 域编译暴露）
if ($Domains -eq "") {
    $mainSolution = if ($Dev) { "build/sln/JoinCode.Dev.slnx" } else { "build/sln/JoinCode.slnx" }
    $projects = @()
    $projects += Get-ProjectsFromSolution -SolutionPath $mainSolution
    $projects += Get-ProjectsFromSolution -SolutionPath "native_tui/native_tui.slnx"
    # 工具节点(13 组 exe)以 Analyzer 形式引用 CliPermission.Analyzer，但它不在 JoinCode.slnx 里，
    # 加入临时解决方案作为项目依赖，避免干净树 CS0006。
    $projects += (Join-Path $repoRoot "modules/generators/cli_permission_analyzer/CliPermission.Analyzer.csproj")
    # GUI 测试域不在 JoinCode.slnx 内。
    $projects += (Join-Path $repoRoot "native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj")
    $projects += (Join-Path $repoRoot "native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj")

    $code = Invoke-BuildProjects -Projects $projects -Name "full"
    Pop-Location
    exit $code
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
$projects = @()
foreach ($sln in $allSolutions) {
    # modules/<domain>/module.slnx 的域在第二段；native_tui/native_tui.slnx 在第一段。
    $domain = if ($sln -like "modules/*") { ($sln -split "/")[1] } else { ($sln -split "/")[0] }
    if ((Test-Path $sln) -and ($wanted -contains $domain)) {
        $projects += Get-ProjectsFromSolution -SolutionPath $sln
    }
}
foreach ($t in $csprojTargets) {
    if ((Test-Path $t.Target) -and ($wanted -contains $t.Domain)) {
        $projects += (Join-Path $repoRoot $t.Target)
    }
}

if ($projects.Count -eq 0) {
    Write-Host "指定的域没有可编译项目: $Domains" -ForegroundColor Red
    Pop-Location
    exit 1
}

$code = Invoke-BuildProjects -Projects $projects -Name ("domains-" + ($wanted -join "_"))
Pop-Location
exit $code
