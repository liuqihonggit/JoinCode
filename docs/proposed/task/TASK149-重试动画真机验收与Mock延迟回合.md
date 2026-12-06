# TASK149 — 重试动画真机验收（429/超时重试路径）与 MockServer 延迟回合
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 目的：收口 TASK142 遗留项「429 走同一可重试路径、重试动画仍待长驻 mock 复核」。
> 结论：重试动画（`Retrying in Xs (N/M)`）真机取证通过；同时厘清三层重试的可见性边界。

## 一、验收结论

| 项 | 结论 | 证据 |
|----|------|------|
| 重试动画上屏 | ✅ | `retry_animation.txt`：spinner 行 `✢ Retrying in 1s (1/3) (2m 14s · thinking)` |
| 重试后恢复 | ✅ | `retry_recovered.txt`：`● 重试后成功连接 — TASK149 重试动画验收成功`，回合正常收尾 |
| 请求序列 | ✅ | `mock.log`：Request #0-#3 各 `Delay: 35000ms`（HTTP 层 4 次尝试逐个超时），Request #4 `Delay: 5000ms` 成功 |

## 二、三层重试的可见性边界（新增结论）

| 层 | 触发条件 | 是否上屏 | 说明 |
|----|----------|----------|------|
| `ResilientHttpExecutor`（HTTP 层） | 429/500/408/502/503/504/超时 | ❌ 静默（仅 logger） | 默认 MaxRetries=3、指数退避；429 在这里被静默消化，不产生 TUI 事件 |
| `StreamingFallbackDecorator`（看门狗） | 流空闲 90s（`JCC_STREAM_IDLE_TIMEOUT_MS`） | ❌ 吞成 fallback | 90s 先于 HTTP 重试耗尽（4×30s+退避 ≈ 134s），会拦截 TimeoutException 改为非流式重试 |
| `QueryEngine`（迭代重试） | `TimeoutException`（且未发出流式内容） | ✅ `OnRetry` → spinner `Retrying in Xs (N/M)` | 唯一能上屏的重试层；`JCC_DISABLE_RETRY=1` 关闭 |

真机验收要求：
- `JCC_DISABLE_STREAMING_FALLBACK=1` — 否则看门狗先手吞掉超时；
- `JCC_API_TIMEOUT_MS=600000` — 默认回合级 120s 先于重试耗尽触发；
- mock 前 4 回合 `delay_ms: 35000`（> OperationTimeout 30s）耗尽 HTTP 层重试，第 5 回合延迟 5s 成功（放大 spinner 可见窗口）。

> 429 本身走 HTTP 层静默重试、不会产生重试动画 —— 这是设计行为（重试非终态、不打扰用户）；
> 用户可见的「重试动画」只在 QueryEngine 层（超时路径）。此前遗留项把两者混为一谈，本任务纠正。

## 三、MockServer 新能力：回合级 `delay_ms`

- `ScriptedTurn.DelayMs`（`test/mock/mock_server.core/MockServerConfig.cs`）— JSON 键 `delay_ms`；
- `IResponseStrategy.GetResponseDelayMs` 默认 0；`ScriptedResponseStrategyBase` 按当前回合返回；
- `KestrelMockServer` 在 `OnRequestStarted` 之后、响应写出之前 `Task.Delay`（日志 `Delay: Nms before response`）。
- 红测试：`LoadFromFile_TurnWithDelayMs_LoadsDelay`（属性不存在 → CS1061 编译红）→ 绿。

## 四、四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `ScriptedTurn.DelayMs` + `GetResponseDelayMs` + Kestrel 延迟写出 | 验收 harness `.xxx/task149_retry_capture.py`（4×35s 超时 + 第 5 回合成功） | ✅ | ✅ 真机 ConPTY：`retry_animation.txt` / `retry_recovered.txt` / `mock.log` |
| QueryEngine `OnRetry`（既有，TASK070 E2/DSG046） | `SessionController` 绑定 → `IEventConsumer.OnRetry` → `ReplBridgeDriver` spinner 行 | ✅ | ✅ 真机同上 |

## 四之二、CJK 双击词粒度修复（TASK142 遗留项）

- **缺陷**：双击连续中文（如「中文代码」）只选 1 个汉字。根因：词扫描走文本投影，宽字符的
  SpacerTail 占位 cell 被投影成空格 → 每个汉字成为独立 run。
- **修复**：`SelectionScreen` 新增可选 `CellContinuationAt` 委托（宿主 `ReplShell.FrontCellContinuationAt`
  按 `CellWidth.SpacerTail` 判定）；`WordBoundsAt` 在 cell 投影可用时走 `CellWordBoundsAt` —
  延续 cell 继承左侧首个非延续 cell 的字符类，宽字符词内不断链；补充平面首 cell 按「其它」类
  （emoji 不并入相邻词）。无 cell 投影的旧文本路径保留。
- **红测试**：`DoubleClick_ContiguousCjk_SelectsWholeRun`（「中文代码 abc」双击 → cols 0..7、
  复制「中文代码」）、`DoubleClick_AsciiWordAfterCjk_StopsAtBlank`（词 run 停在空格）。
  修复前首个用例按旧分段失败（每字一个 run）。
- **绿验证**：`NativeTui.Tests` 3386/3386；真机 ConPTY SGR 双击取证（`.xxx/task149-cjk/`）：
  双击「中」→ 选中即复制 → 剪贴板读回 `中文代码与英文`（整段宽字符 run；旧行为只选 1 字）。
  SGR 列须按 cell 宽字符换算（pyte display 索引 ≠ cell 列 — harness 已修正）。

### 本轮补验（WT 真实鼠标 + 覆盖补齐，2026-11-30）

- **新增回归**：`SelectionStateTests` 补 3 例 — 双击 SpacerTail 回退 head、三击 CJK 整行无占位、
  双击后拖拽按 cell 词边界跨标点/下一段汉字；`MouseWiringTests` 补 2 例 — 真实 `ReplShell`
  前缓冲双击 CJK head / SpacerTail，断言 `Copies` 为 `默认回复`。
- **真机 WT**：`OpenAI.MockServer` 9912 + 干净 app data（`.xxx/tui-visual/mock_cjk.json` /
  `wt-run-cjk.ps1`），助手回复「默认回复。中文选区测试 / 中文代码 abc」。
  用 UIA `TextPattern.FindText` 取「默」包围盒后真实鼠标双击：
  head（443,394）与 SpacerTail（452,394）两次均选中反色 `默认回复`，
  Release 即时复制，`Get-Clipboard` 读回 `默认回复`（无占位空格）。
  取证：`.xxx/logs/tui-visual/cjk-double-real.png`、`cjk-double-tail.png`、`cjk-window2.png`。
- **回归**：`NativeTui.Tests` 3392/3392、`NativeTui.Host.Tests` 186/186、
  `jcc` Debug 构建 0 警告 0 错误（`build_cjk_selection.txt`）。

## 五、回归

| 套件 | 结果 |
|------|------|
| `MockServer.Core.Tests` | 91/91 通过（新增 `LoadFromFile_TurnWithDelayMs_LoadsDelay`） |
| `NativeTui.Tests` | 3392/3392 通过（含 CJK 词粒度及本轮 5 例补测） |
| `NativeTui.Host.Tests` | 186/186 通过 |
| `DeepSeek.MockServer` / `jcc` Debug 构建 | 0 警告 0 错误 |

<!-- 🤖 Auto Decision: 2026-11-29 -->
<!-- 决策: 延迟能力做在回合级 ScriptedTurn.DelayMs（mock 核心层），而非 harness 侧 sleep 或改引擎超时配置 -->
<!-- 原因: 延迟是「服务端慢响应」的确定性模拟，进 mock 配置可被所有协议复用；改引擎超时只会在验收里掩盖生产行为 -->
<!-- 替代方案: 用 ssh/tcp 层丢包模拟（不稳定、跨平台差）；调低 OperationTimeout 环境变量（生产不存在该开关） -->
<!-- 验证: MockServer.Core.Tests 91 绿 + ConPTY 真机重试动画与恢复取证 ✅ -->