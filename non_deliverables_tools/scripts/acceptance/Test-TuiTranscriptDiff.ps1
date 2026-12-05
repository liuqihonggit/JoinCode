<#
.SYNOPSIS
    详情页 diff 分区真机验收：read → edit 产生的 structuredPatch 必须按增删分色铺满整行。

.DESCRIPTION
    为什么单开一套而不并进 Test-TuiTranscriptPage：
    那套依赖 rich 场景「四趟请求」的编排（工具调用 → 正文+闸门 → 闸门 → 收尾），
    在同一个 mock 里塞 diff 会同时改动编排与等待策略，7 条既有 CASE 一起变不稳 ——
    一个夹具只服务一种剧本，失败时才定位得到。

    验收链条（全部真机，不靠单测）：
      mock_llm.py scenario=diff  → 真实 jcc.exe TUI → read notes.txt（满足写前读）
      → edit notes.txt（产出 structuredPatch）→ ctrl+o 进详情页 → 搜索定位到补丁行
      → 读屏幕文本 + 采样行右缘像素 → 断言「增行绿 / 删行红 / 上下文无底色」。

    像素而非属性表：conhost 4bit 属性表会把 34,92,43 与 122,41,54 量化成同一档，
    只有 gdigrab 采到真实 RGB 才能证明配色落到了屏幕上。

.PARAMETER Port
    mock 端点端口（默认 18260，与 Test-TuiTranscriptPage 的 18250 错开）。

.PARAMETER MockSlow
    工具结果后的停顿秒数（给键鼠留活动窗口）。

.PARAMETER TimeoutSec
    总入口会追加该参数；本套内部按阶段各自设超时。
#>
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [int]$Port = 18260,
    [double]$MockSlow = 1.5,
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

$driver = Join-Path $repoRoot "non_deliverables_tools/scripts/tui_acceptance/tui_driver.py"
$mock = Join-Path $repoRoot "non_deliverables_tools/scripts/tui_acceptance/mock_llm.py"
$workDir = Join-Path $repoRoot ".xxx/tui"
$shapeDir = Join-Path $workDir "workdir-diff"
$appData = Join-Path $workDir "appdata"
$evidenceRoot = New-AcceptanceRunDir
$mockLog = Join-Path $workDir "mock-diff.out"
$mockErrors = Join-Path $workDir "mock-errors.log"

foreach ($dir in @($workDir, $shapeDir)) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
}

# 夹具必须由脚本自己写：diff 的 old_string 要与之逐字符一致，残留文件会让 edit 直接失败，
# 而失败长得像「产品不支持 diff」——夹具问题必须与产品问题可区分。
$notesPath = Join-Path $shapeDir "notes.txt"
[System.IO.File]::WriteAllLines($notesPath, [string[]]@("hello from notes", "second line for diff context"),
    [System.Text.UTF8Encoding]::new($false))

function Invoke-Driver {
    param([Parameter(ValueFromRemainingArguments)][string[]]$DriverArgs)
    $out = & python -I $driver @DriverArgs 2>&1
    if ($LASTEXITCODE -ne 0) { throw "tui_driver $($DriverArgs -join ' ') 失败：$out" }
    return ($out | Where-Object { $_ -is [string] } | Out-String).Trim()
}

function Wait-TuiWindow {
    param([int]$TimeoutSec = 40)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        try {
            $info = Invoke-Driver place
            if ($info -match "title='[^']*JoinCode") { return $info }
        } catch { }
        Start-Sleep -Milliseconds 700
    }
    return $null
}

function Get-ScreenRows {
    $raw = Invoke-Driver attr 0 120 --raw
    $rows = @{}
    foreach ($line in ($raw -split "\r?\n")) {
        $m = [regex]::Match($line, "^row=(\d+)\t(.*)$")
        if ($m.Success) { $rows[[int]$m.Groups[1].Value] = $m.Groups[2].Value }
    }
    return $rows
}

function Get-RowGeometry {
    $info = Invoke-Driver place
    $m = [regex]::Match($info, "rect=\((-?\d+),(-?\d+)\)-\((-?\d+),(-?\d+)\) size=(\d+)x(\d+)")
    if (-not $m.Success) { throw "拿不到窗口几何：$info" }
    $top = [int]$m.Groups[2].Value
    $height = [int]$m.Groups[6].Value
    $rows = (Get-ScreenRows).Count
    if ($rows -le 0) { throw "读不到屏幕行数" }
    $titleBar = 31
    $rowHeight = [math]::Floor(($height - $titleBar) / $rows)
    $width = [int]$m.Groups[5].Value
    return @{ Top = $top + $titleBar; RowHeight = $rowHeight; Rows = $rows; Width = $width }
}

function Get-RowColor {
    param([hashtable]$Geometry, [int]$Row, [int]$X = -1)
    if ($X -lt 0) { $X = $Geometry.Width - 40 }
    $y = $Geometry.Top + $Geometry.RowHeight * $Row + [math]::Floor($Geometry.RowHeight / 2)
    $rgb = Invoke-Driver px $X $y
    if ($rgb -notmatch "^(\d+),(\d+),(\d+)$") { throw "像素采样失败：$rgb" }
    return $rgb
}

# 逐字搜到补丁行 —— 搜索栏每敲一个字都会 JumpToNearestMatch，视口被**内容**拉过去，
# 位置与机器快慢无关；这比"进页面就假设补丁在视口内"稳。
function Find-TextRow {
    param([string]$Needle, [int]$MaxRows, [int]$From = 1, [int]$To = -1)
    if ($To -lt 0) { $To = $MaxRows }
    $rows = Get-ScreenRows
    foreach ($k in ($rows.Keys | Sort-Object)) {
        if ([int]$k -ge $From -and [int]$k -lt $To -and $rows[$k] -match [regex]::Escape($Needle)) { return [int]$k }
    }
    return -1
}

# 色相（0-360）—— 用来看"红"和"绿"是不是真的在色相上分开，而不是明度不同。
function Get-Hue {
    param([string]$Rgb)
    $p = $Rgb -split ","
    $r = [int]$p[0] / 255.0; $g = [int]$p[1] / 255.0; $b = [int]$p[2] / 255.0
    $mx = [math]::Max($r, [math]::Max($g, $b)); $mn = [math]::Min($r, [math]::Min($g, $b))
    $d = $mx - $mn
    if ($d -eq 0) { return 0 }
    if ($mx -eq $r) { $h = 60 * ((($g - $b) / $d) % 6) }
    elseif ($mx -eq $g) { $h = 60 * ((($b - $r) / $d) + 2) }
    else { $h = 60 * ((($r - $g) / $d) + 4) }
    if ($h -lt 0) { $h += 360 }
    return $h
}

function Get-Turns {
    param([string]$Log)
    if (-not (Test-Path $Log)) { return 0 }
    return @(Get-Content $Log -Encoding utf8 -ErrorAction SilentlyContinue |
        Where-Object { $_ -match '"path": "/chat/completions"' }).Count
}

$mockProc = $null
$failures = 0
try {
    # ── 夹具卫生：清同类残留 + 端口必须是干净的（与 Test-TuiTranscriptPage 同策略）──
    $stale = @(Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -match "mock_llm.py $Port" })
    $staleNote = if ($stale.Count -gt 0) { "swept=" + (($stale.ProcessId) -join ",") } else { "swept=none" }
    foreach ($s in $stale) { Stop-Process -Id $s.ProcessId -Force -ErrorAction SilentlyContinue }
    Add-Content -Path (Join-Path $workDir "mock-hygiene.log") -Encoding utf8 `
        -Value ("{0} port={1} {2} scenario=diff" -f (Get-Date -Format "s"), $Port, $staleNote) -ErrorAction SilentlyContinue

    Start-Sleep -Milliseconds 300
    $holder = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
    if ($holder) {
        $hp = Get-CimInstance Win32_Process -Filter "ProcessId = $($holder.OwningProcess)" -ErrorAction SilentlyContinue
        throw "端口 :$Port 被外来进程占用（pid=$($holder.OwningProcess) name=$($hp.Name)），拒绝在此端口上验收"
    }

    Remove-Item -Force -ErrorAction SilentlyContinue $mockErrors
    Remove-Item -Force -ErrorAction SilentlyContinue $mockLog
    $env:MOCK_SLOW = "$MockSlow"
    $mockProc = Start-Process python -ArgumentList @("-I", $mock, "$Port", "diff") `
        -NoNewWindow -PassThru -RedirectStandardOutput $mockLog `
        -RedirectStandardError (Join-Path $workDir "mock-diff.err")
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
    if (-not ($logText -match "listening 127\.0\.0\.1:$Port\b" -and $logText -match "scenario=diff")) {
        throw ":$Port 的应答不是本次启动的 diff 场景 mock（$mockLog 缺 listening/scenario 行）— 疑似端口被复用"
    }

    # ── CASE 1：夹具零异常 ──────────────────────────────────────────────
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $errText = if (Test-Path $mockErrors) { (Get-Content $mockErrors -Raw -Encoding utf8) } else { "" }
    if ([string]::IsNullOrWhiteSpace($errText)) {
        Write-CaseResult -CaseId "TUI-DIFF-MOCK-CLEAN" -Status PASS -DurationMs $sw.ElapsedMilliseconds -Evidence "mock-errors.log" -Detail "无异常记录 $staleNote"
    } else {
        Write-CaseResult -CaseId "TUI-DIFF-MOCK-CLEAN" -Status FAIL -DurationMs $sw.ElapsedMilliseconds -Evidence "mock-errors.log" `
            -Detail ($errText -replace "\s+", " ").Substring(0, [math]::Min(160, $errText.Length))
        $failures++
    }

    # ── 起真机 TUI，跑 read → edit ──────────────────────────────────────
    try { Invoke-Driver kill | Out-Null } catch { }
    Start-Sleep -Milliseconds 800
    $env:MSYS_NO_PATHCONV = "1"
    Invoke-Driver launch --cols 0 --lines 0 --cwd $shapeDir `
        --env "JCC_APP_DATA_FOLDER=$appData" `
        --env "TUI_MOCK_KEY=sk-mock-not-real" `
        --env "JCC_ALLOW_DIRECT_FALLBACK=1" `
        --env "JCC_ENDPOINT=http://127.0.0.1:$Port" `
        --env "JCC_VENDOR=deepseek" -- --trust | Out-Null

    $win = Wait-TuiWindow -TimeoutSec 45
    if (-not $win) { throw "TUI 窗口未就绪（title 未变成 JoinCode）" }

    $reqLog = Join-Path $workDir "mock-requests.jsonl"
    $baseline = Get-Turns -Log $reqLog

    Invoke-Driver type "please read then edit notes" | Out-Null
    Invoke-Driver key enter | Out-Null

    # diff 场景固定三趟：read → edit → 收尾正文。等不到就直接抛，绝不"等不及也往下跑"。
    $deadline = (Get-Date).AddSeconds(150)
    $turns = -1
    while ((Get-Date) -lt $deadline) {
        $turns = (Get-Turns -Log $reqLog) - $baseline
        if ($turns -ge 3) { break }
        Start-Sleep -Milliseconds 500
    }
    if ($turns -lt 3) { throw "mock 在 150s 内只跑了 $turns 趟（需 3）— 见 $reqLog" }
    Start-Sleep -Milliseconds 2500

    # ── CASE 2：补丁真的落到了详情页（增行/删行/上下文行各出现一次）──────
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Invoke-Driver key ctrl+o | Out-Null
    Start-Sleep -Milliseconds 1200
    Invoke-Driver type "/hello from DIFF patch" | Out-Null   # 搜索定位，视口被内容拉过去
    Start-Sleep -Milliseconds 900
    $geo = Get-RowGeometry
    $rows = Get-ScreenRows
    $addRow = Find-TextRow -Needle "+hello from DIFF patch" -MaxRows ($geo.Rows - 2)
    $delRow = Find-TextRow -Needle "-hello from notes" -MaxRows ($geo.Rows - 2)
    # 上下文行必须**紧邻**补丁行找：read 工具结果的正文里也有同一句
    # （"second line for diff context" 就是夹具原文），全屏找会命中读取结果那一行，
    # 断言就从"上下文行不着色"悄悄变成"读取结果行不着色"。
    $ctxFrom = if ($addRow -ge 0 -and $delRow -ge 0) { [math]::Max(1, [math]::Min($addRow, $delRow) - 1) } else { 1 }
    $ctxRow = Find-TextRow -Needle "second line for diff context" -MaxRows ($geo.Rows - 2) `
        -From $ctxFrom -To ($ctxFrom + 6)
    $shot = Join-Path (New-CaseEvidenceDir -CaseId "TUI-DIFF-PARTITIONS" -Root $evidenceRoot) "diff.png"
    Invoke-Driver shot $shot | Out-Null
    if ($addRow -ge 0 -and $delRow -ge 0 -and $ctxRow -ge 0) {
        Write-CaseResult -CaseId "TUI-DIFF-PATCH-CONTENT" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "rows" -Detail "add=$addRow del=$delRow ctx=$ctxRow | $shot"
    } else {
        Write-CaseResult -CaseId "TUI-DIFF-PATCH-CONTENT" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "rows" -Detail "补丁行缺失：add=$addRow del=$delRow ctx=$ctxRow（edit 是否真的产出 structuredPatch？）| $shot"
        $failures++
    }

    # ── CASE 3：增行绿、删行红、上下文行无底色（像素 + 通道方向）──────────
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Invoke-Driver place | Out-Null          # 采样前必须置前：被压住会采到别人的像素
    $headerC = Get-RowColor -Geometry $geo -Row 0
    $addC = if ($addRow -ge 0) { Get-RowColor -Geometry $geo -Row $addRow } else { $null }
    $delC = if ($delRow -ge 0) { Get-RowColor -Geometry $geo -Row $delRow } else { $null }
    $ctxC = if ($ctxRow -ge 0) { Get-RowColor -Geometry $geo -Row $ctxRow } else { $null }
    $addRgb = if ($addC) { $addC -split "," } else { @(0, 0, 0) }
    $delRgb = if ($delC) { $delC -split "," } else { @(0, 0, 0) }
    # 通道方向而不是"和某个常量相等"：颜色可以调，但"增行偏绿、删行偏红"是语义，
    # 调色不该把这层语义调没。红/绿判断同时锁住"两块不是只差明度"。
    $addIsGreen = $addC -and ([int]$addRgb[1] -gt [int]$addRgb[0])
    $delIsRed = $delC -and ([int]$delRgb[0] -gt [int]$delRgb[1])
    if ($addIsGreen -and $delIsRed -and $addC -ne $headerC -and $delC -ne $headerC) {
        Write-CaseResult -CaseId "TUI-DIFF-SIGNAL" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "add=$addC" -Detail "del=$delC ctx=$ctxC header=$headerC"
    } else {
        Write-CaseResult -CaseId "TUI-DIFF-SIGNAL" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "add=$addC" -Detail "增删行未按绿/红区分：add=$addC（绿=$addIsGreen）del=$delC（红=$delIsRed）ctx=$ctxC header=$headerC"
        $failures++
    }

    # ── CASE 4：红绿在色相上真的分开（≥60°），不是同一色系的明度差 ─────────
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    if ($addC -and $delC) {
        $addHue = Get-Hue -Rgb $addC
        $delHue = Get-Hue -Rgb $delC
        $gap = [math]::Abs($addHue - $delHue)
        if ($gap -gt 180) { $gap = 360 - $gap }
        if ($gap -ge 60) {
            Write-CaseResult -CaseId "TUI-DIFF-HUE-GAP" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
                -Evidence "gap=$([math]::Round($gap))" -Detail "add=$addC($([math]::Round($addHue))°) del=$delC($([math]::Round($delHue))°)"
        } else {
            Write-CaseResult -CaseId "TUI-DIFF-HUE-GAP" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
                -Evidence "gap=$([math]::Round($gap))" -Detail "增删色相差仅 $([math]::Round($gap))°（<60°）— 肉眼读不出红绿之分：add=$addC del=$delC"
            $failures++
        }
    } else {
        Write-CaseResult -CaseId "TUI-DIFF-HUE-GAP" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "gap=na" -Detail "增行或删行未定位，无法比较色相（add=$addC del=$delC）"
        $failures++
    }

    # ── CASE 5：上下文行不能也被染色（否则整块同色 = 没有分区）────────────
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    if ($ctxC -and $ctxC -ne $addC -and $ctxC -ne $delC) {
        Write-CaseResult -CaseId "TUI-DIFF-CONTEXT-PLAIN" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "ctx=$ctxC" -Detail "与 add=$addC del=$delC 均不同（上下文行不着色）"
    } else {
        Write-CaseResult -CaseId "TUI-DIFF-CONTEXT-PLAIN" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "ctx=$ctxC" -Detail "上下文行底色与增/删行相同（add=$addC del=$delC）— 整块染成一色，分区失去意义"
        $failures++
    }
} finally {
    try { Invoke-Driver key esc | Out-Null } catch { }
    try { Invoke-Driver key q | Out-Null } catch { }
    try { Invoke-Driver kill | Out-Null } catch { }
    if ($mockProc -and -not $mockProc.HasExited) {
        try { Stop-Process -Id $mockProc.Id -Force -ErrorAction SilentlyContinue } catch { }
    }
    Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -match "mock_llm.py $Port" } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}

exit ([int]($failures -gt 0))
