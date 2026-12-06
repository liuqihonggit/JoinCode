# TASK176 — 详情页分区着色、搜索高亮与真机验收补位
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 承接：[TASK175](TASK175-TUI验收脚本留存与展开块可辨识度.md)（消息流内展开块底色 + 脚本留存）
> 目的：① 把"分不清"修到**全屏转录页（ctrl+o）**——上一轮只做了消息流内原地展开；
> ② 补齐三处真机才暴露的缺陷；③ 把详情页版式固化成可重跑的真机验收。

## 1. 为什么还需要这一轮

TASK175 明确写了「全屏转录视图里所有内容都是展开态，不存在混淆」，所以只在消息流内加了底色。
真机打开详情页后这个判断被推翻：**详情页是整屏同色的纯文本**，工具输出、CoT、错误块、补丁、正文
全靠肉眼找 `⎿` / `∴` / `●` 前缀，一屏几十行里根本切不开段落——"分不清"在详情页更严重。

根因在数据结构：`TranscriptScreenData.Lines` 是 `IReadOnlyList<string>`，来源信息在投影时就丢了，
渲染层没有任何依据可以分区。所以这一轮先补数据模型，再谈颜色。

## 2. 产品代码改动

| 文件 | 改动 |
|---|---|
| `transcript/TranscriptLine.cs`（新增） | `TranscriptLineKind` 枚举（Plain/User/Assistant/Thinking/ToolCall/ToolResult/ToolError/DiffAdded/DiffRemoved/DiffContext/Prompt/Meta）+ `TranscriptLine(Text, Kind)` |
| `transcript/TranscriptLines.cs` | 新增 `ProjectLines` 按来源挂种类；`Project`（纯文本）保留为兼容壳，内部复用同一实现——**不产生第二套投影** |
| `transcript/TranscriptSnapshot.cs` | 增加并行 `Kinds`（可选参数，旧构造点全部兼容）+ `FromLines` 工厂（保证等长不变量）+ `KindAt`（越界降级 Plain，渲染不抛） |
| `transcript/TranscriptScreenData.cs` | 增加 `Kinds` 与 `Matches`（搜索命中） |
| `transcript/TranscriptRenderer.cs` | 按种类满行铺底 + 文本样式叠同底色；搜索命中反色加粗；表头右侧补 dim 浏览提示 |
| `transcript/TranscriptController.cs` | 进入时拷贝种类；`Rewrap` 折出的子行继承母行种类，并重扫搜索命中（行号已重排） |
| `transcript/TranscriptSearchState.cs` | 新增 `RefreshMatches`（重折后按新行重算） |
| `Theme.cs` | 新增 `PromptContextBackground`（Dark `rgb(52,58,78)` / Light `rgb(232,234,246)`） |
| `ReplShell.Interactions.cs` / `ReplShell.Render.cs` | 快照拍摄带种类；详情页帧高修正（见 §3.1） |

### 2.1 分区着色对照

> **已被 [TASK177](TASK177-分区底色可辨识度与正文顺序缺陷.md) 修订**：下表是当时的取值，真机复核后
> 判定「工具结果 198° / 注入上下文 225° 只差 27° 色相」不可辨，已改为青绿 170° / 暖紫 286°。
> 保留原表作为历史记录，当前值以 TASK177 §2.1 为准。

| 内容 | 底色（Dark） | 说明 |
|---|---|---|
| 用户消息 | `rgb(55,55,55)` | 与主屏 `RenderUser` 同一灰底，进去一眼认得出"这是我说的" |
| 工具结果 | `rgb(48,72,82)` 青灰 | 与消息流内展开块同色——同一语义在两处用同一张"卡片" |
| 每轮注入提示词 | `rgb(52,58,78)` 靛灰 | **单独一档**：两万字提示词若与工具结果同色，会把整屏染成一片，反而失去区分意义 |
| 工具错误 | 青灰 + `Error` 前景 | 底色仍是"卡片"，红字表明失败 |
| 补丁增/删 | `DiffAdded` / `DiffRemoved` | 复用主屏红绿条 |
| CoT / 元信息 / 补丁上下文 | 无底 + dim | 弱化，不与正文抢注意力 |
| 搜索命中 | 反色 + 粗体 | 不依赖主题色，深浅色终端都可读 |

### 2.2 为什么没加分隔线

最初在每组消息之间插了 dim 横线。两个既有测试当场拦下：一个断言快照不含空行（"没有后台桶时不追加任何分隔/空行"），
另一个的滚动断言因行号翻倍而失效。复核后确认是设计问题而非测试过时：

- 消息本身已带 `❯` / `●` / `⎿` 前缀，边界本来就标出来了；
- 逐消息横线让行数近乎翻倍，一屏能看的消息减少一半，视觉噪音大于收益。

所以改为**只用底色/前景分区**，不插入任何额外行。快照行数恒等于内容行数这条不变量得以保留
（搜索命中行号也因此稳定）。

## 3. 三处真机缺陷（单测覆盖不到）

### 3.1 详情页首行被永久顶出视口

真机现象：`ctrl+o` 进去后永远看不到首行「按 ESC 退出」，顶部直接从正文开始。

根因在 `ReplShell.EnsureScreens`：inline 模式下每行收尾的 CRLF 还占一行物理行，
屏高必须取 `rows - 1` 才能正好填满视口。浏览态分支早已这么做（注释写明"否则每次浏览输出都会把首行顶进 scrollback"），
**转录分支取的是 `rows`**，每帧整帧上滚一格，首行进 scrollback（备用屏无 scrollback，顶掉即丢）。

修复：转录分支同样取 `Math.Max(8, rows - 1)`。修复后 `attr 0` 读到 `按 ESC 退出 … · 全文转录 · / 搜索`。

### 3.2 Mock 夹具路径写死，坏了却表现为"产品报错"

脚本从 `.xxx/tools/` 提升到 `non_deliverables_tools/scripts/tui_acceptance/` 后，
`_repo = parents[2]` 指到了 `non_deliverables_tools/`，日志目录不存在 → 每个请求抛 `FileNotFoundError` →
被 `handle_error` 完全静默吞掉 → 客户端只看到 `Empty reply from server`，TUI 显示「查询执行失败」。

三处一起修：
1. 工程根改为向上找 `.git`（与 `tui_driver.py` 同一实现，不再写死层级）；
2. 启动即 `mkdir` 产物目录，缺目录不再拖到请求期才炸；
3. `handle_error` 不再静默：异常写 `<work>/mock-errors.log` + stderr——**夹具故障必须和产品故障可区分**。

### 3.3 驱动器投不了 Ctrl 组合键、退格直接崩

- `key backspace` 传了空字符给 `KEY_EVENT_RECORD.uChar` → `TypeError`（驱动侧崩，看起来像"产品不吃退格"）；
- `key ctrl+o` 发「字母 `o` + LEFT_CTRL」，conhost 的 VT 输入泵**不会**把合成 Ctrl 键事件翻译成控制字符，
  应用侧什么都没收到 → `ctrl+o` 永远进不了详情页（此前只能靠点击曲线验证）。

修复：Ctrl 组合键改发**控制字符记录**（`uChar = code & 0x1F`）；VK 表配齐字符码；`launch` 改用
`parse_known_args`（jcc 自身开关如 `--trust` 不再被驱动器当成非法参数，PowerShell 吞掉 `--` 也不影响）。

## 4. 新增验收能力

### 4.1 驱动器

| 命令 | 用途 |
|---|---|
| `attr ROW [WIDTH] --raw` | 输出 `row=N<TAB>文本`（无 repr 引号，供脚本断言）；宽字符尾格已跳过，中文不再出现"按按" |
| `px X Y` | 采样屏幕像素 → `r,g,b`。**唯一可靠的底色验证手段**：conhost 属性表只有 4bit，`55,55,55` / `48,72,82` / `52,58,78` 会被量化成同一个索引 |
| `place` | 置前窗口（`SetForegroundWindow` + `BringWindowToTop`）并打印 `title`；否则 gdigrab 抓到的是压在上面的浏览器 |

### 4.2 真机套件 `Test-TuiTranscriptPage.ps1`

起 mock → 起真实 jcc → 发一条触发工具往返的消息 → `ctrl+o` → 读屏幕 + 采样像素 → 校验。
输出四个 CASE，进 `Run-Acceptance -WithTui` 汇总：

| CASE | 断言 | 防的是什么 |
|---|---|---|
| `TUI-MOCK-CLEAN` | `mock-errors.log` 为空 | 夹具静默损坏（§3.2） |
| `TUI-TRANSCRIPT-HEADER` | 首行含「按 ESC 退出」 | 帧高 off-by-one 把首行顶掉（§3.1） |
| `TUI-TRANSCRIPT-COLORS` | 表头/用户行/卡片行三色互不相同 | 分区着色没渲染或被覆写 |
| `TUI-TRANSCRIPT-SEARCH` | footer 含 `N/M` 徽章 | 搜索链路断了 |

默认不跑：要开窗口、抢前台、采屏，无人值守环境会被别的前台窗口干扰。改渲染/键鼠路径时加 `-WithTui`。

## 5. 验收结果

| 项 | 结果 | 证据 |
|---|---|---|
| `NativeTui.Tests` | **3418/3418**（新增 10 条：种类投影 3、底色 4、搜索高亮 2、重折保种类 1） | `dotnet test native_tui/tests/NativeTui.Tests/NativeTui.Tests.csproj` |
| 真机套件 | 4/4 PASS | `.xxx/logs/acceptance/20261205-205557/` |
| 像素证据 | 表头 `12,12,12` / 用户行 `55,55,55` / 注入提示词 `52,58,78` / 工具结果 `48,72,82` | `px` 采样 + `tr-11-top.png` |
| 搜索 | footer `/notes` + 徽章 `1/7`，命中处反色块 | `tr-16-search.png` |
| 构建 | `build/build.ps1 -Fast` 0 警告 0 错误 | — |

新增单测 `TranscriptStylingTests`，其中两条断言专门锁视觉语义而非实现细节：
`PromptContextBackground` 必须同时不同于 `ExpandedBlockBackground` 和 `UserMessageBackground`；
CJK 前缀下高亮列不错位。

## 6. 踩坑记录（给下一次的提醒）

- **重建前必须先关 TUI**：`jcc.exe` 被占用时 `build.ps1` 报 `MSB4181 ... 未记录错误`，看起来像编译错误、实际是文件锁。
- **单项目 `dotnet build modules/apps/cli/JoinCode.csproj` 不可用于真机**：嵌入资源（base.yaml 等）没生成，
  TUI 会卡在「引擎启动中…」并显示 `v0.0.0`。必须走 `build/build.ps1 -Fast`。
- **不要用控制台属性表判底色**：4bit 量化会把三种深色压成同一个索引，读出来像"没生效"。

## 7. 未决

- Diff 红绿在详情页只有单测覆盖，未做真机取证（mock 场景不含补丁）；需要时可让 mock 返回带 patch 的工具结果补一轮。
- D1/D2a 两个 SKIP 仍是无凭据环境所致（详见 TASK170）。
- 工作区改动**未提交、未 push**。
