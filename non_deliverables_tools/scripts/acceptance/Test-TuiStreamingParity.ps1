<#
.SYNOPSIS
    流式路径实机验收（Windows Terminal）：正文不重复、工具输出行号有分隔、PgUp 真能翻页。

.DESCRIPTION
    为什么必须单开一套、而且必须在 Windows Terminal 里跑：
      conhost 会被 StreamingPreviewPolicy 关掉逐字流式（cursor-up 会 yank 视口），
      于是"每段正文在工具边界定格成一项、回合收尾再来一条全文聚合消息"这条链路
      在 conhost 验收里根本走不到 —— 正文重复的缺陷在那里看不见（TASK180 就是在 WT 里才看到）。
      本套用 wt.exe 起真机 TUI（WT_SESSION 非空 → 流式开启），把这条链路拉进验收。

    断言不看屏幕文字，看**文件**：
      宿主在 JCC_TUI_TRANSCRIPT_TRACE=1 时把 ctrl+o 详情页的最终上屏行落到
      <install>/transcript-lines.txt。TASK179 §7 的结论是"往终端写中文不可测"，
      读侧不受限 —— 所以正文出现几次、行号与内容之间有没有分隔，都从这份文本数。
      PgUp 是否真的滚动只能看画面，用逐像素差异（img_diff.py）判。

    验收链条：
      mock_llm.py scenario=parity → wt 起 jcc.exe → 投 prompt → read→edit→收尾
      → ctrl+o → 读 transcript-lines.txt → 断言「唯一标记出现 1 次」「1    TODO 有 4 空格」
      → g 回顶 → PgDn → 截图逐像素比对（画面必须变）。

.PARAMETER Port
    mock 端点端口（默认 18330，与 Page 18250 / Diff 18260 错开）。

.PARAMETER TimeoutSec
    总入口会追加该参数；本套按阶段各自设超时。
#>
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [int]$Port = 18330,
    [int]$TimeoutSec = 60,
    [switch]$NoBuild
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Acceptance.Common.ps1")

$repoRoot = Get-AcceptanceRepoRoot
if (-not [System.IO.Path]::IsPathRooted($Exe)) { $Exe = Join-Path $repoRoot $Exe }
if (-not $NoBuild -and -not (Test-Path $Exe)) {
    throw "找不到 jcc.exe：$Exe（先跑 build/build.ps1 -Fast）"
}
# 构建新鲜度守卫（TASK181 — TASK180 曾拿 12-04 的旧二进制对比，把"已修好的分区底色"判成缺陷）
Assert-ExeFresh -Exe $Exe

$mock = Join-Path $repoRoot "non_deliverables_tools/scripts/tui_acceptance/mock_llm.py"
$wtDriver = Join-Path $repoRoot "non_deliverables_tools/scripts/acceptance/wt_driver.py"
$imgDiff = Join-Path $repoRoot "non_deliverables_tools/scripts/acceptance/img_diff.py"
$workDir = Join-Path $repoRoot ".xxx/tui"
$shapeDir = Join-Path $workDir "workdir-parity"
$appData = Join-Path $workDir "appdata"
$installDir = Split-Path -Parent $Exe
$linesFile = Join-Path $installDir "transcript-lines.txt"
$evidenceRoot = New-AcceptanceRunDir
$mockLog = Join-Path $workDir "mock-parity.out"
$mockErrors = Join-Path $workDir "mock-parity.errors.log"

foreach ($dir in @($workDir, $shapeDir)) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
}

# 夹具由脚本自己写：parity 剧本的 old_string 要与它逐字符一致
[System.IO.File]::WriteAllLines((Join-Path $shapeDir "notes.txt"),
    [string[]]@("TODO: wire retry budget", "lines: 42", "status: draft"),
    [System.Text.UTF8Encoding]::new($false))

function Invoke-Wt {
    param([Parameter(ValueFromRemainingArguments)][string[]]$DriverArgs)
    $out = & python -I $wtDriver @DriverArgs 2>&1
    if ($LASTEXITCODE -ne 0) { throw "wt_driver $($DriverArgs -join ' ') 失败：$out" }
    return ($out | Where-Object { $_ -is [string] } | Out-String).Trim()
}

function Find-ParityWindow {
    param([int]$TimeoutSec = 45)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        try {
            foreach ($line in ((Invoke-Wt list) -split "\r?\n")) {
                if ($line -match "hwnd=(\d+).*title='[^']*JoinCode") { return [int]$Matches[1] }
            }
        } catch { }
        Start-Sleep -Milliseconds 600
    }
    return 0
}

function Get-Turns {
    param([string]$Log)
    if (-not (Test-Path $Log)) { return 0 }
    return @(Get-Content $Log -Encoding utf8 -ErrorAction SilentlyContinue |
        Where-Object { $_ -match '"path": "/chat/completions"' }).Count
}

$mockProc = $null
$hwnd = 0
$failures = 0
try {
    # ── 夹具卫生：清同类残留 + 端口必须是干净的 ────────────────────────
    $stale = @(Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -match "mock_llm.py $Port" })
    $staleNote = if ($stale.Count -gt 0) { "swept=" + (($stale.ProcessId) -join ",") } else { "swept=none" }
    foreach ($s in $stale) { Stop-Process -Id $s.ProcessId -Force -ErrorAction SilentlyContinue }
    Add-Content -Path (Join-Path $workDir "mock-hygiene.log") -Encoding utf8 `
        -Value ("{0} port={1} {2} scenario=parity" -f (Get-Date -Format "s"), $Port, $staleNote) -ErrorAction SilentlyContinue

    Start-Sleep -Milliseconds 300
    $holder = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
    if ($holder) {
        $hp = Get-CimInstance Win32_Process -Filter "ProcessId = $($holder.OwningProcess)" -ErrorAction SilentlyContinue
        throw "端口 :$Port 被外来进程占用（pid=$($holder.OwningProcess) name=$($hp.Name)），拒绝在此端口上验收"
    }

    Remove-Item -Force -ErrorAction SilentlyContinue $mockLog, $mockErrors, (Join-Path $workDir "mock-requests.jsonl"), $linesFile
    $env:JCC_TUI_WORK = $workDir
    $mockProc = Start-Process python -ArgumentList @("-I", $mock, "$Port", "parity") `
        -NoNewWindow -PassThru -RedirectStandardOutput $mockLog `
        -RedirectStandardError $mockErrors
    $ready = $false
    for ($i = 0; $i -lt 40; $i++) {
        try {
            $code = & curl.exe -s -o NUL -w "%{http_code}" --max-time 2 "http://127.0.0.1:$Port/v1/models"
            if ($code -eq "200") { $ready = $true; break }
        } catch { }
        Start-Sleep -Milliseconds 250
    }
    if (-not $ready) { throw "mock 端点未就绪（:$Port）— 见 $mockLog" }
    $logText = if (Test-Path $mockLog) { Get-Content $mockLog -Raw -Encoding utf8 -ErrorAction SilentlyContinue } else { "" }
    if (-not ($logText -match "listening 127\.0\.0\.1:$Port\b" -and $logText -match "scenario=parity")) {
        throw ":$Port 的应答不是本次启动的 parity 场景 mock（$mockLog 缺 listening/scenario 行）— 疑似端口被复用"
    }

    # ── CASE 1：替身零异常（端到端里的"夹具没坏"基础项）────────────────
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $errText = if (Test-Path $mockErrors) { (Get-Content $mockErrors -Raw -Encoding utf8) } else { "" }
    if ([string]::IsNullOrWhiteSpace($errText)) {
        Write-CaseResult -CaseId "TUI-PARITY-MOCK-CLEAN" -Status PASS -DurationMs $sw.ElapsedMilliseconds -Evidence "mock-parity.errors.log" -Detail "无异常记录 $staleNote"
    } else {
        Write-CaseResult -CaseId "TUI-PARITY-MOCK-CLEAN" -Status FAIL -DurationMs $sw.ElapsedMilliseconds -Evidence "mock-parity.errors.log" `
            -Detail ($errText -replace "\s+", " ").Substring(0, [math]::Min(160, $errText.Length))
        $failures++
    }

    # ── 起真机 TUI（Windows Terminal — 流式路径只在这里开）─────────────
    $env:JCC_APP_DATA_FOLDER = $appData
    $env:TUI_MOCK_KEY = "sk-mock-not-real"
    $env:JCC_ALLOW_DIRECT_FALLBACK = "1"
    $env:JCC_ENDPOINT = "http://127.0.0.1:$Port"
    $env:JCC_VENDOR = "deepseek"
    $env:JCC_TUI_TRANSCRIPT_TRACE = "1"
    $env:MSYS_NO_PATHCONV = "1"

    $baseline = Get-Turns -Log (Join-Path $workDir "mock-requests.jsonl")
    Start-Process wt.exe -ArgumentList @(
        "-w", "new", "--size", "120,40", "--title", "JCC-PARITY",
        "cmd", "/c", "cd /d `"$shapeDir`" && `"$Exe`" --trust") | Out-Null
    $hwnd = Find-ParityWindow -TimeoutSec 60
    if ($hwnd -eq 0) { throw "WT 窗口未就绪（title 未出现 JoinCode）" }
    Start-Sleep -Milliseconds 1500

    Invoke-Wt type $hwnd "please read then edit notes" | Out-Null
    Invoke-Wt keys $hwnd enter | Out-Null

    # parity 剧本固定三趟：read → edit → 收尾。等不到就抛，绝不"等不及也往下跑"。
    $deadline = (Get-Date).AddSeconds(150)
    $turns = 0
    while ((Get-Date) -lt $deadline) {
        $turns = (Get-Turns -Log (Join-Path $workDir "mock-requests.jsonl")) - $baseline
        if ($turns -ge 3) { break }
        Start-Sleep -Milliseconds 500
    }
    if ($turns -lt 3) { throw "mock 在 150s 内只跑了 $turns 趟（需 3）— 见 $(Join-Path $workDir 'mock-requests.jsonl')" }
    Start-Sleep -Milliseconds 2500

    # ── 进详情页（快照在此刻拍摄 → 探针落盘）──────────────────────────
    Invoke-Wt keys $hwnd ctrl+o | Out-Null
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline -and -not (Test-Path $linesFile)) { Start-Sleep -Milliseconds 300 }
    if (-not (Test-Path $linesFile)) { throw "详情页投影未落盘：$linesFile（JCC_TUI_TRANSCRIPT_TRACE 未生效？）" }
    $lines = Get-Content $linesFile -Encoding utf8

    # ── CASE 2：正文只出现一次（聚合消息不得与各段重复投影）─────────────
    # 流式路径的缺陷形态：tool_call 边界把每段定格成项，回合收尾的全文聚合消息再落一项，
    # 于是同一段正文在详情页出现两遍（顶部一份、下面按段各一份）。
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $marker = "unique-body-token"
    $hits = @($lines | Where-Object { $_ -match [regex]::Escape($marker) }).Count
    if ($hits -eq 1) {
        Write-CaseResult -CaseId "TUI-PARITY-NO-DUP" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "lines" -Detail "$marker x$hits（正文只投影一次）"
    } else {
        Write-CaseResult -CaseId "TUI-PARITY-NO-DUP" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "lines" -Detail "$marker 出现 $hits 次（应为 1 — 聚合消息与分段重复投影）"
        $failures++
    }

    # ── CASE 3：工具输出行号与内容之间有分隔（制表符展开）───────────────
    # 真机形态曾是 `1TODO: wire retry budget` —— '\t' 在详情页逐格写屏时零宽被跳过。
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $tabLine = @($lines | Where-Object { $_ -match "1 +TODO: wire retry budget$" })
    $glued = @($lines | Where-Object { $_ -match "1TODO: wire retry budget$" })
    if ($tabLine.Count -ge 1 -and $glued.Count -eq 0) {
        Write-CaseResult -CaseId "TUI-PARITY-TAB-GAP" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "lines" -Detail ("行号后有空格：" + $tabLine[0].Trim())
    } else {
        Write-CaseResult -CaseId "TUI-PARITY-TAB-GAP" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "lines" -Detail "制表符未展开或仍粘连：有分隔 $($tabLine.Count) 行 / 粘连 $($glued.Count) 行"
        $failures++
    }

    # ── CASE 4：引擎注入块与文件内容分开（TASK181 D5）───────────────────
    # 真机形态曾是：`<system-reminder>…malware…</system-reminder>` 和文件内容铺在同一块
    # 青绿底色里，读者以为文件里就写着这段话。现在要求：有边界标注（说清"非文件内容"）、
    # 标签本身不上屏、注入原文仍在（保真 — 不删字，只降噪）。
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $markerLine = @($lines | Where-Object { $_ -match "引擎注入提示\s+\d+\s+行" })
    $rawTags = @($lines | Where-Object { $_ -match "<system-reminder>|</system-reminder>" })
    $injectBody = @($lines | Where-Object { $_ -match "considered malware" })
    $saysNotFile = @($markerLine | Where-Object { $_ -match "非文件内容" })
    if ($markerLine.Count -ge 1 -and $rawTags.Count -eq 0 -and $injectBody.Count -ge 1 -and $saysNotFile.Count -ge 1) {
        Write-CaseResult -CaseId "TUI-PARITY-INJECT-SPLIT" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "lines" -Detail ("注入块已标注且原文保留：" + $markerLine[0].Trim())
    } else {
        Write-CaseResult -CaseId "TUI-PARITY-INJECT-SPLIT" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "lines" -Detail "标注 $($markerLine.Count) 行/原文 $($injectBody.Count) 行/残留标签 $($rawTags.Count) 行（标注≥1、原文≥1、标签=0）"
        $failures++
    }

    # ── CASE 5：PgUp/PgDn 真的翻页（逐像素差异 — 不滚则画面逐像素相同）──
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $caseDir = New-CaseEvidenceDir -CaseId "TUI-PARITY-PAGE-KEYS" -Root $evidenceRoot
    # 回顶用命名键 home，不用 type "g"：字母是"打进去"的，输入框拿到焦点时会被
    # 当成正文吃掉（实测过一次 g 失效 → 基线落在半途，PgUp 明明回到了顶部却报 48.7% 误差）。
    # home 走 KeyKind.Home → 直接落到轮首，与焦点在哪无关。
    Invoke-Wt keys $hwnd home | Out-Null
    Invoke-Wt keys $hwnd home | Out-Null
    Start-Sleep -Milliseconds 600
    $topPng = Join-Path $caseDir "top.png"
    Invoke-Wt shot $hwnd $topPng | Out-Null
    Invoke-Wt keys $hwnd pgdn | Out-Null
    Start-Sleep -Milliseconds 700
    $nextPng = Join-Path $caseDir "pagedown.png"
    Invoke-Wt shot $hwnd $nextPng | Out-Null
    $ratio = (& python -I $imgDiff $topPng $nextPng 2>&1 | Out-String).Trim()
    $m = [regex]::Match($ratio, "ratio=([0-9.]+)")
    $r = if ($m.Success) { [double]$m.Groups[1].Value } else { 0 }
    # 反向再翻回来：只有"画面变了"还不够（拖窗口、重绘也会变），
    # PgUp 必须把视口送回原处 —— 这样断言的才是**方向**，不是"有变化"。
    Invoke-Wt keys $hwnd pgup | Out-Null
    Start-Sleep -Milliseconds 700
    $backPng = Join-Path $caseDir "pgup-back.png"
    Invoke-Wt shot $hwnd $backPng | Out-Null
    $back = (& python -I $imgDiff $topPng $backPng 2>&1 | Out-String).Trim()
    $b = [regex]::Match($back, "ratio=([0-9.]+)")
    $rb = if ($b.Success) { [double]$b.Groups[1].Value } else { 1 }
    if ($r -ge 0.02 -and $rb -lt 0.05) {
        Write-CaseResult -CaseId "TUI-PARITY-PAGE-KEYS" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "down=$r,up=$rb" -Detail "PgDn 差异 $([math]::Round($r * 100, 1))% / PgUp 回到原画面误差 $([math]::Round($rb * 100, 1))% | $caseDir"
    } else {
        Write-CaseResult -CaseId "TUI-PARITY-PAGE-KEYS" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "down=$r,up=$rb" -Detail "翻页键未生效或方向错：PgDn 差异 $([math]::Round($r * 100, 1))%（需≥2%）/ PgUp 回位误差 $([math]::Round($rb * 100, 1))%（需<5%）| $caseDir"
        $failures++
    }
}
catch {
    Write-CaseResult -CaseId "TUI-PARITY-ABORT" -Status FAIL -DurationMs 0 -Evidence "exception" -Detail ($_ | Out-String).Trim()
    $failures++
}
finally {
    if ($hwnd -ne 0) { try { Invoke-Wt close $hwnd | Out-Null } catch { } }
    if ($mockProc -and -not $mockProc.HasExited) { Stop-Process -Id $mockProc.Id -Force -ErrorAction SilentlyContinue }
    Remove-Item Env:JCC_TUI_WORK -ErrorAction SilentlyContinue
}

if ($failures -gt 0) { exit 1 }
exit 0
