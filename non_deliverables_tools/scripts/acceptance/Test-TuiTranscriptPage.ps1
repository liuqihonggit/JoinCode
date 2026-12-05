#requires -Version 7.0
<#
.SYNOPSIS
    transcript（ctrl+o 详情页）真机验收 — 把「首行是否可见」「分区底色是否真的不同」
    「搜索命中是否有可见反馈」「夹具是否零异常」固化成可重跑断言。

.DESCRIPTION
    TASK175 后续。为什么需要这一层：
      · 单测能验渲染函数，但验不了「整帧比终端高一行 → 首行被顶进 scrollback」这类
        只有真实控制台才会暴露的缺陷（真机表现：详情页永远看不到「按 ESC 退出」）；
      · 底色差异也不能靠控制台属性表读（conhost 4bit 量化会把 55,55,55 / 48,72,82 /
        52,58,78 压成同一个索引），必须采样像素。

    流程：起确定性 mock → 起真实 jcc TUI → 发一条会触发工具往返的消息 → **等 mock 侧跑完四趟
    请求**（不靠固定 sleep：TASK177 之前用 `MockSlow*4` 猜，机器一忙就猜短，ctrl+o 拿到的快照
    里只有「用户消息 + 注入摘要」两行 —— 详情页看着是空的，而 CASE 全 PASS，因为断言只查了
    "第一行有底色"）→ ctrl+o 进详情页 → 读屏幕文本 + 采样像素 → 校验；最后做搜索并读 footer 徽章。
    全程用仓库内 tui_driver.py（真实键鼠注入 + 控制台缓冲读取 + 像素采样）。

.PARAMETER Exe
    jcc.exe 路径（相对路径按工程根解析）。

.PARAMETER Port
    mock 端点端口（默认 18250 — 避开日常手测的 18150）。

.PARAMETER NoBuild
    跳过前置 jcc 存在性检查（假定已构建）。

.NOTES
    前置：jcc 必须已用 build/build.ps1 -Fast 全量构建；重建前必须先关掉正在跑的 TUI
    （exe 被占用会让构建报 MSB4181）。
#>
[CmdletBinding()]
param(
    [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
    [int]$Port = 18250,
    [double]$MockSlow = 3.0,
    # 总入口 Run-Acceptance 会给每个 suite 追加 -TimeoutSec（统一签名）；本脚本内部不按它裁剪，
    # 但**必须接受**这个参数，否则 pwsh 直接报"找不到参数"、整个 suite 静默零输出。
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
$shapeDir = Join-Path $workDir "workdir"
$appData = Join-Path $workDir "appdata"
$evidenceRoot = New-AcceptanceRunDir
$mockLog = Join-Path $workDir "mock-server.out"
$mockErrors = Join-Path $workDir "mock-errors.log"

foreach ($dir in @($workDir, $shapeDir)) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
}

# ── 夹具文件必须由脚本自己写，不能靠上一次手工残留 ───────────────────────────
# 此前 notes.txt 只存在于是我手动诊断时留下的：read 工具「恰好」读到了它，
# 干净机器上会读失败，rich 场景退化成一条错误结果（CASE 会以完全不同的理由红，
# 而人很难从"内容缺失"反推"夹具根本没建"）。
$notesPath = Join-Path $shapeDir "notes.txt"
# 用 .NET 直写无 BOM UTF-8：PS 5.1 的 -Encoding utf8 会加 BOM，PS 7 才有 utf8NoBOM，
# 套件在哪个宿主下跑不该改变夹具字节。
[System.IO.File]::WriteAllLines($notesPath, [string[]]@("hello from notes", "second line for diff context"),
    [System.Text.UTF8Encoding]::new($false))

# ── 驱动封装：所有子命令都走 python -I（隔离环境变量污染），失败即抛 ───────────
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
    # --raw：row=N<TAB>文本。不用 repr 输出 —— 文本里带单引号时 Python 会切成双引号，
    # 正则一崩就是"整屏读不到"；Out-String 还会给每行补 CR。
    $raw = Invoke-Driver attr 0 120 --raw
    $rows = @{}
    foreach ($line in ($raw -split "\r?\n")) {
        $m = [regex]::Match($line, "^row=(\d+)\t(.*)$")
        if ($m.Success) { $rows[[int]$m.Groups[1].Value] = $m.Groups[2].Value }
    }
    return $rows
}

# 行高/首行基线：直接从窗口几何推（窗口贴屏幕原点，标题栏 + 1 行下沿）
function Get-RowGeometry {
    $info = Invoke-Driver place
    $m = [regex]::Match($info, "rect=\((-?\d+),(-?\d+)\)-\((-?\d+),(-?\d+)\) size=(\d+)x(\d+)")
    if (-not $m.Success) { throw "拿不到窗口几何：$info" }
    $top = [int]$m.Groups[2].Value
    $height = [int]$m.Groups[6].Value
    $rows = (Get-ScreenRows).Count
    if ($rows -le 0) { throw "读不到屏幕行数" }
    # 客户区 = 窗口高 − 标题栏；标题栏按 31px 估（Win10/11 经典 conhost），
    # 行高由剩余高度均分 — 只用于采样"行中心"，容差 ±4px 足够。
    $titleBar = 31
    $rowHeight = [math]::Floor(($height - $titleBar) / $rows)
    $width = [int]$m.Groups[5].Value
    return @{ Top = $top + $titleBar; RowHeight = $rowHeight; Rows = $rows; Width = $width }
}

function Get-RowColor {
    param([hashtable]$Geometry, [int]$Row, [int]$X = -1)
    # 底色是**满行铺底**，所以行内任意横坐标都能采到它；但单点会踩到文字/光标/滚动条，
    # 也会在"本窗口被别的窗口压住一角"时采到别人的像素（真机出现过 250,252,254 的整屏白）。
    # 因此取多点众数：卡片底色占整行绝大多数，单点噪声不可能成为众数。
    $y = $Geometry.Top + $Geometry.RowHeight * $Row + [math]::Floor($Geometry.RowHeight / 2)
    $xs = if ($X -ge 0) {
        @($X)
    } else {
        @([int]($Geometry.Width * 0.15), [int]($Geometry.Width * 0.45),
          [int]($Geometry.Width * 0.75), ($Geometry.Width - 40))
    }
    $votes = @{}
    foreach ($px in $xs) {
        $rgb = Invoke-Driver px $px $y
        if ($rgb -notmatch "^(\d+),(\d+),(\d+)$") { throw "像素采样失败：$rgb" }
        if (-not $votes.ContainsKey($rgb)) { $votes[$rgb] = 0 }
        $votes[$rgb] = $votes[$rgb] + 1
    }
    return ($votes.GetEnumerator() | Sort-Object -Property Value -Descending | Select-Object -First 1).Key
}

# 等 mock 侧请求数到量 — 这是"这一轮真的跑完了"的确定性信号（fixture 侧计数，
# 不受 UI 绘制节奏影响）。rich 场景固定四趟：工具调用 → 正文+闸门 → 闸门 → 收尾。
function Wait-MockTurns {
    param([string]$Log, [int]$Baseline, [int]$Turns = 4, [int]$TimeoutSec = 120)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        if (Test-Path $Log) {
            $done = @(Get-Content $Log -Encoding utf8 -ErrorAction SilentlyContinue |
                Where-Object { $_ -match '"path": "/chat/completions"' }).Count
            if ($done - $Baseline -ge $Turns) { return $done }
        }
        Start-Sleep -Milliseconds 500
    }
    return -1
}


$mockProc = $null
$failures = 0
try {
    # ── 夹具：确定性 mock 端点 ──────────────────────────────────────────
    # 清扫上一次跑漏下的同类 mock —— 要把"扫掉了谁"记下来：泄漏本身是证据（说明前一轮
    # 的收尾没兜住），静默清掉等于把线索一起扔了，下次还会踩同一个坑。
    $stale = @(Get-CimInstance Win32_Process |
        Where-Object { $_.CommandLine -match "mock_llm.py $Port" })
    $staleNote = if ($stale.Count -gt 0) { "swept=" + (($stale.ProcessId) -join ",") } else { "swept=none" }
    foreach ($s in $stale) { Stop-Process -Id $s.ProcessId -Force -ErrorAction SilentlyContinue }
    Add-Content -Path (Join-Path $workDir "mock-hygiene.log") -Encoding utf8 `
        -Value ("{0} port={1} {2}" -f (Get-Date -Format "s"), $Port, $staleNote) -ErrorAction SilentlyContinue

    # 端口必须是干净的：上一次诊断跑漏下的 mock 或任何外来进程占着 :Port 时，
    # 就绪探测会拿到一个"别人的 200" → 后面的断言全打在错误的夹具上（假 PASS 或假 FAIL）。
    # 清掉自己的同类进程后仍被占用，就 fail fast 并指名道姓，别让它伪装成产品问题。
    Start-Sleep -Milliseconds 300
    $holder = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
    if ($holder) {
        $hp = Get-CimInstance Win32_Process -Filter "ProcessId = $($holder.OwningProcess)" -ErrorAction SilentlyContinue
        throw "端口 :$Port 被外来进程占用（pid=$($holder.OwningProcess) name=$($hp.Name)），拒绝在此端口上验收——换个 -Port 或先关掉它"
    }

    Remove-Item -Force -ErrorAction SilentlyContinue $mockErrors
    Remove-Item -Force -ErrorAction SilentlyContinue $mockLog
    $env:MOCK_SLOW = "$MockSlow"
    $mockProc = Start-Process python -ArgumentList @("-I", $mock, "$Port", "rich") `
        -NoNewWindow -PassThru -RedirectStandardOutput $mockLog `
        -RedirectStandardError (Join-Path $workDir "mock-server.err")
    $ready = $false
    for ($i = 0; $i -lt 40; $i++) {
        try {
            $code = & curl.exe -s -o NUL -w "%{http_code}" --max-time 2 "http://127.0.0.1:$Port/v1/models"
            if ($code -eq "200") { $ready = $true; break }
        } catch { }
        Start-Sleep -Milliseconds 250
    }
    if (-not $ready) {
        # 就绪探测两件事：HTTP 200 只说明"有人应答"，日志里有本端口的 listening 行才说明
        # 「应答的是我们刚起来的这个 mock」。少了后半句，别人的服务也能冒充夹具。
        throw "mock 端点未就绪（:$Port）— 见 $mockLog"
    }
    $logText = if (Test-Path $mockLog) { Get-Content $mockLog -Raw -Encoding utf8 -ErrorAction SilentlyContinue } else { "" }
    if (-not ($logText -match "listening 127\.0\.0\.1:$Port\b")) {
        throw ":$Port 有 200 应答，但不是本次启动的 mock（$mockLog 无 listening 行）— 疑似端口被复用"
    }

    # ── CASE 1：夹具自身零异常（异常必须留痕，不能静默成"产品报错"）────────
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $errText = if (Test-Path $mockErrors) { (Get-Content $mockErrors -Raw -Encoding utf8) } else { "" }
    if ([string]::IsNullOrWhiteSpace($errText)) {
        Write-CaseResult -CaseId "TUI-MOCK-CLEAN" -Status PASS -DurationMs $sw.ElapsedMilliseconds -Evidence "mock-errors.log" -Detail "无异常记录 $staleNote"
    } else {
        Write-CaseResult -CaseId "TUI-MOCK-CLEAN" -Status FAIL -DurationMs $sw.ElapsedMilliseconds -Evidence "mock-errors.log" -Detail ($errText -replace "\s+", " ").Substring(0, [math]::Min(160, $errText.Length))
        $failures++
    }

    # ── 起真实 TUI 并跑一轮工具往返 ─────────────────────────────────────
    try { Invoke-Driver kill | Out-Null } catch { }
    Start-Sleep -Milliseconds 800
    Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $workDir "exit.txt")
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
    $baseline = 0
    if (Test-Path $reqLog) {
        $baseline = @(Get-Content $reqLog -Encoding utf8 -ErrorAction SilentlyContinue |
            Where-Object { $_ -match '"path": "/chat/completions"' }).Count
    }

    Invoke-Driver type "please read notes" | Out-Null
    Invoke-Driver key enter | Out-Null
    $turns = Wait-MockTurns -Log $reqLog -Baseline $baseline -Turns 4 -TimeoutSec 120
    if ($turns -lt 0) { throw "mock 在 120s 内没跑完四趟请求（当前 $turns）— 见 $reqLog" }
    Start-Sleep -Milliseconds 2500   # 请求已收尾，给最后一帧绘制留时间

    # ── CASE 2：ctrl+o 进详情页，首行必须可见（帧高 off-by-one 回归）──────
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Invoke-Driver key ctrl+o | Out-Null
    Start-Sleep -Milliseconds 1200
    Invoke-Driver key g | Out-Null          # 滚到顶（进入时停在底部）
    Start-Sleep -Milliseconds 800
    $rows = Get-ScreenRows
    $head = $rows[0]
    if ($head -match "按 ESC 退出") {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-HEADER" -Status PASS -DurationMs $sw.ElapsedMilliseconds -Evidence "row0" -Detail $head
    } else {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-HEADER" -Status FAIL -DurationMs $sw.ElapsedMilliseconds -Evidence "row0" -Detail "首行不是 ESC 提示：'$head'（帧高比视口高一行 → 首行被顶出）"
        $failures++
    }

    # ── CASE 3：详情页**真的有内容**（TASK177 补位，TASK179 加固）──────────
    # 旧断言只在第一行找底色，页面只剩「用户消息 + 注入摘要」两行也照样 PASS ——
    # 截图交给人看才发现是空的。
    #
    # 这里**不再**要求"四个指纹同屏"：那是把"内容存在"暗绑到"内容总高度 < 一屏"，
    # 夹具加一行文件内容就能把它挤红（本轮就是这样红的：缺 round_gate，
    # 而 round_gate 明明在快照里，只是被挤到视口外）。
    # 改成用搜索逐条查证：搜索栏每敲一个字都 JumpToNearestMatch，命中数由**内容**决定，
    # 与视口位置无关；M≥1 就证明这条指纹真的在快照里。
    #
    # 指纹**必须全是 ASCII**：真机验收里中文字符打不进去（见 TASK179 §7 —
    # conhost 的 VT 输入泵会重写合成键事件，'中' 到达应用侧时已变成别的字符，
    # 甚至变成 Ctrl+Q 把探针直接退出）。用中文当搜索词，断言会以"0 命中"的假象红。
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $fingerprints = @("def hello", "notes.txt", "round_gate")
    $rows = Get-ScreenRows
    $geo = Get-RowGeometry
    $missed = @()
    $badges = @()
    foreach ($fp in $fingerprints) {
        Invoke-Driver type "/$fp" | Out-Null
        $hit = $null
        for ($i = 0; $i -lt 10; $i++) {
            Start-Sleep -Milliseconds 400
            $r = Get-ScreenRows
            $m = [regex]::Match($r[$geo.Rows - 1], "(\d+)/(\d+)")
            if ($m.Success) { $hit = $m; break }
        }
        if ($hit) {
            $badges += "$fp=$($hit.Groups[1].Value)/$($hit.Groups[2].Value)"
            if ([int]$hit.Groups[2].Value -lt 1) { $missed += $fp }
        } else {
            $badges += "$fp=nobadge"
            $missed += $fp
        }
        Invoke-Driver key esc | Out-Null    # 清查询 + 回锚点，别把下一条拼上去
        Start-Sleep -Milliseconds 250
    }
    if ($missed.Count -eq 0) {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-CONTENT" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "search-hits" -Detail ("hits=" + ($badges -join ","))
    } else {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-CONTENT" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "search-hits" -Detail ("缺 " + ($missed -join "/") + " — " + ($badges -join ","))
        $failures++
    }

    # ── CASE 4：分区底色真的不同（像素为准，属性表 4bit 会量化成同值）─────
    # 取样范围是**整屏内容行**而不是前 10 行：分区着色要能在一屏里数出 ≥3 种底色
    # （正文无底色 / 用户灰 / 工具青绿 / 注入暖紫），否则"分区"名不副实。
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $geo = Get-RowGeometry
    Invoke-Driver place | Out-Null          # 采样前把窗口置前（被压住会采到别人的像素）
    $headerC = Get-RowColor -Geometry $geo -Row 0
    $userC = Get-RowColor -Geometry $geo -Row 1
    $contentColors = [ordered]@{}
    for ($r = 1; $r -lt ($geo.Rows - 2); $r++) {
        $c = Get-RowColor -Geometry $geo -Row $r
        if (-not $contentColors.Contains($c)) { $contentColors[$c] = 0 }
        $contentColors[$c] = $contentColors[$c] + 1
    }
    $blockC = $null
    foreach ($k in $contentColors.Keys) {
        if ($k -ne $headerC -and $k -ne $userC -and $contentColors[$k] -ge 3) { $blockC = $k; break }
    }
    $shot = Join-Path (New-CaseEvidenceDir -CaseId "TUI-TRANSCRIPT-COLORS" -Root $evidenceRoot) "transcript.png"
    Invoke-Driver shot $shot | Out-Null
    if ($userC -ne $headerC -and $blockC -and $blockC -ne $headerC -and $blockC -ne $userC) {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-COLORS" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "pixels" -Detail "header=$headerC user=$userC block=$blockC distinct=$($contentColors.Count) | $shot"
    } else {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-COLORS" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "pixels" -Detail "header=$headerC user=$userC block=$blockC distinct=$($contentColors.Count) 分区底色未能区分（或未渲染）"
        $failures++
    }

    # ── CASE 5：同屏至少三种分区同时可见（"分区"要能被数出来，不只是不同）──
    # 注意这里只要求"同一屏数得出 ≥3 种"：第四档（注入暖紫）在详情页里只有 1 行，
    # 视口滚到别处时它就在屏幕外 —— 若在这里硬要求 4 种，断言会随滚动位置随机红。
    # 「第四档确实存在且可区分」由下一条 CASE 用搜索定位单独验证，互不混淆。
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    if ($contentColors.Count -ge 3) {
        $palette = ($contentColors.Keys | ForEach-Object { "$_ x$($contentColors[$_])" }) -join " "
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-PARTITIONS" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "distinct=$($contentColors.Count)" -Detail $palette
    } else {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-PARTITIONS" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "distinct=$($contentColors.Count)" -Detail "整屏只有 $($contentColors.Count) 种底色 — 分区着色没落到实处"
        $failures++
    }

    # ── CASE 6：注入上下文那一档底色真的独立（TASK177 补位，TASK179 改定位法）──
    # 为什么不用"扫一屏"来验：注入行只有 1 行，扫屏能不能碰上它取决于滚动位置，
    # 于是上一版会出现"这轮 4 种、下轮 3 种"的随机结果。
    # 上一版用搜索定位（`/第 1 轮注入`）：真机上中文**打不进搜索栏**（TASK179 §7），
    # 查询变成垃圾串却恰好因为没有匹配停在原处，于是"能看到注入行"变成了靠运气。
    # 现在改成**逐页读屏**：读屏本身是可靠的（只有"写"进终端不可靠），
    # 从顶开始按空格翻页，用内容找到注入行再采样 —— 位置由内容和翻页次数决定。
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Invoke-Driver key g | Out-Null          # 滚到顶，翻页从确定位置开始
    Start-Sleep -Milliseconds 400
    $injectRow = -1
    for ($page = 0; $page -lt 12 -and $injectRow -lt 0; $page++) {
        $rows = Get-ScreenRows
        foreach ($k in ($rows.Keys | Sort-Object)) {
            if ([int]$k -ge 1 -and [int]$k -lt ($geo.Rows - 2) -and $rows[$k] -match "轮注入") { $injectRow = [int]$k; break }
        }
        if ($injectRow -ge 0) { break }
        Invoke-Driver key space | Out-Null
        Start-Sleep -Milliseconds 250
    }
    $injectC = $null
    if ($injectRow -ge 0) {
        Invoke-Driver place | Out-Null    # 采样前置前：翻页期间窗口可能被抢焦点/压住
        Start-Sleep -Milliseconds 200
        $injectC = Get-RowColor -Geometry $geo -Row $injectRow
    }
    if ($injectC -and $injectC -ne $headerC -and $injectC -ne $userC -and $injectC -ne $blockC) {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-INJECT-BG" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "inject=$injectC" -Detail "row=$injectRow 与 header=$headerC user=$userC block=$blockC 三档均不同"
    } else {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-INJECT-BG" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "inject=$injectC" -Detail "注入行未定位（row=$injectRow）或底色与其它档重合：header=$headerC user=$userC block=$blockC"
        $failures++
    }

    # ── CASE 7：搜索命中可见（footer 徽章 N/M，且命中数要跟内容量匹配）────
    # 旧断言只要求出现 `\d+/\d+`：快照空的时候 `1/1`（只命中用户消息里的 notes）也算 PASS。
    # 现在要求徽章总数 ≥2 —— notes.txt 至少出现在工具参数与工具结果两处。
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Invoke-Driver type "/notes" | Out-Null
    $footer = ""
    $badge = $null
    for ($i = 0; $i -lt 12; $i++) {
        Start-Sleep -Milliseconds 500
        $rows = Get-ScreenRows
        $footer = $rows[$geo.Rows - 1]
        $m = [regex]::Match($footer, "(\d+)/(\d+)")
        if ($m.Success) { $badge = $m; break }
    }
    if ($badge -and [int]$badge.Groups[2].Value -ge 2) {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-SEARCH" -Status PASS -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "badge=$($badge.Groups[1].Value)/$($badge.Groups[2].Value)" -Detail $footer
    } else {
        Write-CaseResult -CaseId "TUI-TRANSCRIPT-SEARCH" -Status FAIL -DurationMs $sw.ElapsedMilliseconds `
            -Evidence "footer" -Detail "徽章 $($badge.Groups[1].Value)/$($badge.Groups[2].Value) 不达标（要求 N/M 且 M≥2）：'$footer'"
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
