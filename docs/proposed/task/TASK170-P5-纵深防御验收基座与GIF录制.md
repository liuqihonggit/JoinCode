# TASK170 — P5 纵深防御验收基座与 GIF 录制
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 总纲：[TASK164](TASK164-零件化总纲-零件目录与YAML单一装配.md) · 验收方式总纲：[ADR 0185](../../implemented/adr/engineering_ci_test/0185-defense-in-depth-acceptance-method.md) · 上游：[ADR 0080](../../implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md)（真机验收）、[ADR 0077](../../implemented/adr/engineering_ci_test/0077-mockserver-jcc-joint-testing.md)（MockServer）
> **定位**：把「启动、超时、退出码、开关早退、生命周期、时间回拨、mock 异常流、故障注入、资源/UI 错误、埋点、GIF」做成可重复执行的脚本基座。其他工作流直接调用，不再各写一套。

## 1. 一页速览

| 项 | 内容 |
|---|---|
| 目标 | 一套脚本覆盖 TASK164 §5 的 A1–D4；任何工作流一条命令跑完本波适用项 |
| 非目标 | 不替代单元测试；不改业务实现（只加测试接缝）；不引入外部二进制依赖 |
| 独占文件 | `non_deliverables_tools/scripts/acceptance/**`；`modules/abstractions/abstractions_primitives_clock/src/TestTimeProvider.cs`（新增）；`modules/abstractions/abstractions_primitives_diagnostics/`（如 FaultInjection helper 需新增）；`test/mock/**` 下新增 harness |
| 需协调的接缝 | 时钟注入点、故障注入钩子：各一处，必须先在本文写清位置，经 P0 负责人确认后只加一段条件分支 |
| 验收 | `Run-Acceptance.ps1 -Profile Base` 全绿；故意破坏 1 项 → 对应脚本红；GIF 可播放且从启动第一帧开始 |

## 2. 脚本清单

```
non_deliverables_tools/scripts/acceptance/
  Invoke-ExeProbe.ps1        # 通用启动探针：超时/退出码/日志/进程树清理
  Test-SwitchEarlyExit.ps1   # 开关早退攻击（B1-B5）
  Test-Lifecycle.ps1         # 生命周期（A1-A5）
  Test-TimeRollback.ps1      # 时间回拨/前跳（C1-C3）
  Test-MockStreams.ps1       # MockServer 正常/异常流（D1-D2）
  Test-FaultInjection.ps1    # 零件级故障注入（D3）
  Test-ResourceErrors.ps1    # 资源错误（D4）
  Test-TuiBounds.ps1         # 非 tty/重定向/极小终端（A5）
  Record-RunGif.ps1          # 控制台窗口录制 GIF
  Run-Acceptance.ps1         # 总入口：-Profile base|ci|headless|sdk -Only <项>
```

统一约定：

- 所有脚本 PowerShell 7+，UTF-8，禁止 `2>nul`，禁止 `tail/more`。
- 静态检查类脚本硬上限 **30s**；exe 探针默认 **60s**（可 `-TimeoutSec` 覆盖，上限 180s）。
- 日志：`.xxx/logs/acceptance/<yyyyMMdd-HHmmss>/<case>.out|err.txt`；录制：`.xxx/records/<case>.gif`。
- 退出码：`0` 通过；`1` 断言失败；`2` 环境不满足（跳过，必须打印原因）；`124` 探针超时；`130` 被中断。
- 每个 case 输出一行机读结果：`CASE <id> PASS|FAIL|SKIP <耗时ms> <证据路径>`。

## 3. 核心实现

### 3.1 Invoke-ExeProbe.ps1

```powershell
param(
  [string]$Exe = "artifacts/bin/JoinCode/Debug/net10.0/jcc.exe",
  [string[]]$Arguments = @("-p", "hi"),
  [hashtable]$Environment = @{},
  [int]$TimeoutSec = 60,
  [string]$EvidenceDir,
  [int[]]$ExpectedExitCodes = @(0)
)
```

要求：

1. 用 `System.Diagnostics.Process` 启动，`RedirectStandardOutput/Error = true`，异步泵空（**禁止**让子进程继承父 stdout，否则管道场景永久等待）。
2. `WaitForExit(TimeoutSec * 1000)`；超时 → 杀**进程树**（`Stop-Process -Id -Force` + 子进程枚举），记录 `exit=124`。
3. 捕获退出码并断言 ∈ `ExpectedExitCodes`；不匹配 → FAIL，打印最后 50 行 stderr。
4. 记录启动耗时、退出耗时、峰值内存（可选）。
5. 返回对象：`{ ExitCode, TimedOut, DurationMs, StdOutPath, StdErrPath }`。

### 3.2 Test-SwitchEarlyExit.ps1（B1–B5）

准备临时外部 profile 目录（`.xxx/acceptance/profile-<case>/`，复制 base 分片后改一条），通过 `JCC_PROFILE_DIR` 注入：

| case | profile 改动 | 断言 |
|---|---|---|
| B1 关首节点 | `excludes: chat-pipeline/stream-crash-snapshot-mw` | 启动成功；日志 `[ORDER] middleware chat-pipeline:` 不含该节点；退出码 0 |
| B2 关末节点 | `excludes: chat-pipeline/save-context-mw` | 启动成功；该节点打点零命中；不报「成功假象」（对照落盘证据） |
| B3 能力关闭 | `excludes: capabilities/dream` | `[CAPS-PLUGIN] dream=skip`；相关工具/命令不出现 |
| B4 幽灵节点 | 注入 `ghost-node` | 启动失败（非 0）；stderr 含 `consumer` 与 `ghost-node` |
| B5 互斥冲突 | provider 同协议两条 | 启动失败；错误指出冲突键 |

「开关早退」的额外判据：B1 场景下 MockServer 请求计数必须为 **0**（证明在 LLM 之前就短路/结束），且进程 30s 内退出。

### 3.3 Test-Lifecycle.ps1（A1–A4）

| case | 操作 | 断言 |
|---|---|---|
| A1 | 正常 `-p hi` | 60s 内退出；退出码 0（或基线值） |
| A2 | 配置错误（`--settings` 指向缺失文件） | 退出码 2；stderr 含处置 |
| A3 | 连续 50 次启动/退出 | 每次退出码一致；`Get-Process jcc*` 无残留；工作目录无 `.lock` 残留 |
| A4 | 启动后 1s 发送 Ctrl+C / 关闭 stdin | 10s 内退出；退出码 130 或文档约定值；无未处理异常栈 |

### 3.4 Test-TimeRollback.ps1（C1–C3）

**测试接缝**（需 P0 确认后落地，只加一段条件分支）：

- 新增 `TestTimeProvider`（实现 `TimeProvider`），读取环境变量：
  - `JCC_TEST_CLOCK_OFFSET_MS`：墙钟偏移；
  - `JCC_TEST_CLOCK_ROLLBACK_MS`：在第 N 次 `GetUtcNow` 后回拨指定毫秒；
  - `JCC_TEST_CLOCK_JUMP_MS`：单调钟/墙钟前跳。
- 注入点：组合根创建 `TimeProvider` 的唯一位置（P5 与 P0 约定文件与行号，写入本文附录）；未设置环境变量时使用 `TimeProvider.System`，零行为影响。

断言：

| case | 操作 | 断言 |
|---|---|---|
| C1 | `ROLLBACK_MS=3600000` | `[CLOCK] wall-rollback` 打点 ≥1；活跃时长不倒退；无超时误判 |
| C2 | `JUMP_MS=10800000` | `Suspended` 增长；后台任务不被误杀（ADR 0177 行为） |
| C3 | 两者同时 | 无异常、无死循环（进程 60s 内退出） |

### 3.5 Test-MockStreams.ps1（D1–D2）

复用现有 MockServer（`test/mock/open_ai.mock_server` 或 `DeepSeek.MockServer`，见 ADR 0077）：

| case | 注入 | 断言 |
|---|---|---|
| D1 | 正常响应 | 端到端出话；请求计数 = 1 |
| D2a | HTTP 500 | 错误文案可读；退出码符合约定；进程退出 |
| D2b | 畸形 JSON | JSON 修复/报错路径命中，不崩溃 |
| D2c | 超时（hang 模式 + `JCC_STREAM_IDLE_TIMEOUT_MS=3000` / `JCC_NON_STREAMING_TIMEOUT_MS=3000`） | 客户端超时后被取消；进程退出，无孤儿连接；stderr 含 `Stream idle timeout`；<40s |
| D2d | 断连（服务端关闭） | 可重试或明确失败；退出码符合约定 |

要求：所有 case 结束后 `finally` 停止 MockServer 并断言端口释放。

### 3.6 Test-FaultInjection.ps1（D3）

**测试接缝**：新增 `FaultInjection` 静态助手（abstractions），并在节点解析/工厂唯一入口加一行：

```csharp
FaultInjection.ThrowIfTargeted(partId);   // JCC_FAULT_AT 未设置时零开销
```

| case | 操作 | 断言 |
|---|---|---|
| D3a | `JCC_FAULT_AT=part:query-pipeline:usd-budget-mw` | 请求在该节点抛出 `[FAULT]`；错误含 partId；不产生半装配 |
| D3b | 注入启动期零件（如 `service/IFileSystem`） | 启动 fail-closed，错误含 `[FAULT]` 与 partId |
| D3c | 注入不存在的零件 | 启动成功（不误伤），日志提示未命中 |

### 3.7 Test-ResourceErrors.ps1（D4）

| case | 构造 | 断言 |
|---|---|---|
| 只读 appdata | 目录 ACL 只读（或 `JCC_APP_DATA_FOLDER` 指向只读目录） | fail-closed 或明确降级；错误含路径 |
| 锁定 settings | 独占打开 `settings.json` | 错误可读，不崩溃 |
| 端口占用 | 先占 MockServer 端口 | 明确报错并退出 |
| profile 目录缺失 | `JCC_PROFILE_DIR` 指向不存在目录 | fail-closed（现有行为），错误含处置 |

### 3.8 Test-TuiBounds.ps1（A5）

| case | 构造 | 断言 |
|---|---|---|
| 非 tty | stdin 重定向 | 明确拒绝交互模式或自动降级，不崩溃 |
| 极小终端 | 设置 `COLUMNS=20 LINES=5`（若支持） | 不抛未处理异常；输出可读 |
| 关闭窗口 | 发送关闭信号 | 10s 内退出 |

### 3.9 Record-RunGif.ps1

本机没有 `asciinema/ffmpeg/terminalizer`（已实测），因此默认方案不依赖外部二进制：

1. 启动 exe 前先开始录制（满足「实际启动时候就要先录制」）。
2. 通过 Win32 `FindWindow`/`PrintWindow` 抓取控制台窗口帧，4–6 fps。
3. 用 `System.Drawing` 逐帧写入 GIF（`Image.SaveAdd` + `Encoder.SaveFlag=MultiFrame`），输出 `.xxx/records/<case>.gif`。
4. 窗口不可抓取（headless/非交互）时，降级为「时间戳日志帧」渲染：按行渲染等宽文本到帧位图，仍输出 GIF，并在文档标注「非窗口录制」。
5. 录制失败必须返回非 0 并打印原因，禁止静默产出空文件。

若用户允许安装工具，可增加 `-Backend asciinema`：`asciinema rec` + `agg` 转 GIF，作为等价款；安装需单独批准。

### 3.10 Run-Acceptance.ps1

```powershell
pwsh non_deliverables_tools/scripts/acceptance/Run-Acceptance.ps1 `
  -Profile base -Cases A1,A2,A3,B1,B4,D3a,E1 `
  -Exe artifacts/bin/JoinCode/Debug/net10.0/jcc.exe
```

- 按 case 顺序执行（串行；禁止并行起 jcc，争用 CPU/文件缓存会拖垮超时）。
- 输出汇总表 + 退出码：全 PASS=0，有 FAIL=1，有 SKIP 无 FAIL=0（打印 SKIP 原因）。
- 生成 `summary.json` 与 `summary.md`，供任务文档直接引用。

## 4. 与其他工作流的接口

| 工作流 | 需要 P5 提供 | 需要工作流保证 |
|---|---|---|
| P1 | 节点级故障注入；顺序 diff 工具 | factorySources 可 dump |
| P2 | 服务禁用的开关攻击模板 | `JCC_SERVICES_DIR` 生效 |
| P3 | 工具组关闭的可见性断言 | `tool-groups` 可裁剪 |
| P4 | 能力关闭/插件失败模板 | `[CAPS-PLUGIN]` 打点稳定 |
| P0 | 启动探针 + 分片错误断言 | `[PROFILE-FRAGMENT]` 错误信息稳定 |

## 5. 验收（元验收：验收基座自身）

| 项 | 操作 | 判据 |
|---|---|---|
| 探针超时 | 用一个故意 sleep 的假 exe（`pwsh -c 'Start-Sleep 120'`） | 60s 被杀，exit=124，进程树无残留 |
| 退出码 | 假 exe `exit 7` | FAIL 且打印期望/实际 |
| 日志 | 正常 exe | `.out/.err` 非空且时间戳完整 |
| 早退计数 | B1 + MockServer | 请求计数=0 |
| 时钟 | C1 | `[CLOCK]` 打点命中，活跃时长单调 |
| 故障注入 | D3a | `[FAULT]` 命中，错误含 partId |
| 资源 | 只读目录 | 非 0 退出且错误含路径 |
| GIF | 交互 exe 启动 5s | gif 可播放、帧数>10、首帧在启动前/启动瞬间 |
| 汇总 | 全部 case | `summary.json` 与逐行结果一致 |

负向实验：任选 3 个 case，故意破坏被测行为（如把 B1 的 excludes 改成不存在节点）→ 对应 case 必须 FAIL；恢复后 PASS。

## 6. 交付清单

- [x] 10 个脚本 + `Run-Acceptance.ps1` 总入口（另加 `Acceptance.Common.ps1` / `Invoke-MockEndpoint.ps1` 两个基座件）。
- [x] 测试接缝：`TestTimeProvider` + `ClockSeam`（B-1）与 `FaultInjection` 调用点（B-2）已落地，位置见附录 A；C1–C3 与 D3 已转 PASS（TASK171 §3）。
- [x] MockServer 启动/停止/注入封装（新增 `Invoke-MockEndpoint.ps1`，HttpListener 实现，不引外部二进制）。
- [x] GIF 录制（window 抓帧优先，text 日志帧降级），样例产物 `.xxx/records/20261203-212151-run.gif`（30 帧 / 613KB）。
- [x] 元验收（§5）已执行；3 条负向实验见 §7。
- [x] 回填 §7（TASK164 §9 台账按 §6 约定由总负责人统一维护，本流不直接改）。

## 7. 验收结果（施工后回填）

执行命令（2026-12-03，PowerShell 7.7，Debug exe）：

```powershell
pwsh non_deliverables_tools/scripts/acceptance/Run-Acceptance.ps1
# 汇总: PASS=19 FAIL=0 SKIP=11 → .xxx/logs/acceptance/20261203-212037/summary.md
```

| 项 | 命令 / case | 结果 |
|---|---|---|
| 探针超时/退出码 | A1 exit=10（无凭据）/ A2 exit=2（settings 缺失）/ A3 50×exit=0 / A4 杀树后 195ms 退出 | PASS |
| 开关早退（含请求计数） | B0 基线 + B1（首节点）/B2（末节点）/B3（能力）裁剪 + B1 真实启动 | PASS（请求计数项因供应商被固定为 hub 无法测，见下） |
| 生命周期 50 次 | A3：退出码集合 `[0]`，孤儿 0，`.lock` 0 | PASS |
| 时间回拨 C1–C3 | C0 `JCC_CLOCK_MODE=Fake` 启动 exit=0；C1 `ROLLBACK_MS=3600000`；C2 `JUMP_MS=10800000`；C3 两者同时 | **PASS**（B-1 接缝落地后复跑）：C1 `[CLOCK] wall-rollback count=1 activeMs=53`；C2 `[CLOCK] suspended totalMs=21600058`；C3 无倒退/无未处理异常，均 exit=0 |
| Mock 异常流 D1–D2 | D1/D2a/D2b/D2c/D2d | **PASS**（A-1 修复端点覆盖 + #840 补 D2c）：`requests=1/4/2/4`，D1 出话 `pong`、exit=0；D2a/D2d exit=10、D2b exit=1，均无未处理栈；D2c hang 模式 + `JCC_STREAM_IDLE_TIMEOUT_MS/JCC_NON_STREAMING_TIMEOUT_MS=3000`，`requests=1 exit=1 含 Stream idle timeout 两路均失败 耗时 9.4s<40s`。证据 `.xxx/logs/acceptance/20261204-012312-D2c-hang/stderr.txt` |
| 故障注入 D3 | D3a `part:query-pipeline:usd-budget-mw`；D3b `part:chatinit-pipeline:crash-snapshot-mw`；D3c `part:does-not-exist`；D3d 零开销对照；D3e 幽灵目标候选 | **PASS**（B-2/B-3）：D3a/D3b exit=1 且含 `[FAULT]` 与目标 ID；D3c exit=0 不误伤；D3d 中位数 296ms vs 299ms；D3e exit=10 且给出精确候选 `chat-pipeline:chat-timing-mw` |
| 资源/UI 错误 D4/A5 | D4-1 profile 目录缺失 / D4-2 appdata 指向文件 / D4-3 settings 独占锁 / D4-4 端口占用；A5-1 非 tty / A5-2 20×5 终端 | PASS |
| GIF | `Record-RunGif.ps1 -DurationSec 6`：backend=text，采集 30 帧，WPF 回读 30 帧，613KB | PASS |
| 元验收负向 | N1 探针超时 → exit=124/timedOut；N2 `Test-TuiBounds -Exe cmd.exe` → A5-1 FAIL 且脚本 exit=1；N3 `Test-SwitchEarlyExit -Exe cmd.exe` → B0 FAIL 快速止损 | PASS（红得准确） |
| 未覆盖路径 | ① D1/D2 需在供应商未被 hub 覆盖的干净环境重跑；② B2 的真实落盘缺失未验证（无 LLM）；③ C1 的「超时/计费不误判」需真实长任务 | 已登记 |

### 7.1 发现的缺陷 / 改进建议（非本流修复）

| # | 现象 | 证据 | 建议 | 状态 |
|---|---|---|---|---|
| 1 | 环境变量/`--settings` 无法把供应商指向本地端点，`-p` 始终走 hub `localhost:3457` | `.xxx/logs/acceptance/20261203-212037/Test-MockStreams.log` + `D1-ok.marker`（0 请求） | 查供应商解析优先级（`current.profile` 是否被 hub 强制）；修好后 D1/D2 可自动去 SKIP | **已修**（A-1，commit `b80236185`）：显式端点跳过 Hub；D1/D2a/D2b/D2d 转 PASS |
| 2 | 互斥重复 provider 的报错只给节点 id（`Key: anthropic`），不含消费点名 | `.xxx/logs/acceptance/20261203-212106-B5-verify/stderr.txt` | resolve 阶段 ToDictionary 前加显式校验，错误带 `consumer:node` | **已修**（B-3，commit `fbc4d3db2`）：`[COMPOSE] 消费点 'llm-providers' 内节点 'anthropic' 重复声明（llm-providers:anthropic）`；B5 PASS |
| 3 | MockServer 端口占用时以未处理异常栈退出（exit `-532462766`），虽有 `FATAL:` 文案 | `.xxx/logs/acceptance/20261203-212110-D4-4-port-busy/stderr.txt` | `Program.Main` 包 try/catch，改可读文案 + exit 1 | **已修**（A-2，commit `476c56e8f`）：exit=1 + `[FATAL]` 两行；D4-4 PASS |

## 附录 A：测试接缝位置（B-1 / B-2 已落地，2026-12-03 回填）

| 接缝 | 文件 | 位置 | 条件 |
|---|---|---|---|
| `TimeProvider` 唯一解析点 | `modules/abstractions/infrastructure/time/ClockSeam.cs` | `Current`（静态只读）+ `SelfCheckAsync()` | 由 `TestTimeProvider.FromEnvironment()` 读 `JCC_TEST_CLOCK_OFFSET_MS / ROLLBACK_MS / JUMP_MS / TRIGGER_AT`；未设置时回落 `TimeProvider.System`，`SelfCheckAsync` 首行判空直接返回 |
| 时钟接缝的行使点 | `ApplicationBuilder.cs` + `EngineSessionFactory.cs` + `EngineApplicationBuilder.cs` | 子命令：`RunSubCommandAsync` 首行 `await ClockSeam.SelfCheckAsync()`、`BuildBridgeGuardServices` 注册 `ClockSeam.Current`；会话主路径：`EngineSessionFactory.CreateSessionAsync` 首行同样自检、`EngineApplicationBuilder.BuildHost` 注册 `ClockSeam.Current` | 子命令与 `-p`/GUI/TUI 两条路径都会经过；C4 真机验证 `-p` 命中 `[CLOCK] wall-rollback` |
| `TestTimeProvider` | `modules/abstractions/infrastructure/time/TestTimeProvider.cs` | `GetUtcNow` / `GetTimestamp` | 第 `TRIGGER_AT` 次取时起同时作用于墙钟与单调钟；回拨只减墙钟，前跳两者都加 |
| 节点工厂统一入口 | `modules/composition/composition/node_registry/core/NodeServiceResolver.cs` | `TryResolve`（`FaultInjection.ThrowIfTargeted(key)`）；`Build` / `BuildWithFallback`（`ReportFaultTargetIfMissing`） | `JCC_FAULT_AT` 未设置时只做静态布尔判断；建表时校验目标是否在工厂表，不在则打候选（同目标只报一次） |
| 重复声明校验 | `modules/composition/composition/node_registry/profile/NodeProfileResolver.cs` | `IndexNodes` / `ValidateNoDuplicates` | 同一消费点内重复节点 ID → `[COMPOSE] 消费点 'X' 内节点 'Y' 重复声明（X:Y）` |
| MockServer 控制面 | `test/mock/mock_server.core`（已存在） | — | 本流不改 MockServer，仅新增 `Invoke-MockEndpoint.ps1` 作为无依赖注入器 |

> 归属：B 流（w2）落地上表前四行；A 流保留 `test/mock/**` 与 `Run-Acceptance.ps1`/`Verify-*.py`/`.github/**`。

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策: 验收脚本用 Start-Process + 文件重定向而非管道继承 stdout -->
<!-- 原因: 管道场景子进程继承父 stdout 会永久等待 EOF（AGENTS.md 已记录 16 分钟事故） -->
<!-- 替代方案: 异步 ReadToEnd 泵（易漏读、难保证无死锁） -->
<!-- 验证: A3 连续 50 次、D2 hang 场景均无挂起，Run-Acceptance 全量 90s 内完成 ✅ -->

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策: 外部 profile 用例用 --dump-profile/--dump-nodes --verify，而非启动完整 -p 会话 -->
<!-- 原因: B1-B5 的目标是组合解析与错误早暴露；-p 依赖可用 LLM，本机被 hub 固定，假启动会污染结论 -->
<!-- 替代方案: MockServer + JCC_ENDPOINT（实测端点覆盖失效，见缺陷1） -->
<!-- 验证: B0 基线 + B1/B2/B3 裁剪 + B4 幽灵节点 + B5 互斥重复全部按预期 PASS；负向实验 N3 可红 ✅ -->

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策: GIF 编码改用 WPF GifBitmapEncoder，GDI+ SaveAdd 仅作历史方案 -->
<!-- 原因: 本机 GDI+ 多帧 SaveAdd 产出文件回读仅 1 帧（System.Drawing），WPF 回读 30 帧且体积 613KB -->
<!-- 替代方案: 手写 GIF89a LZW 编码（成本高，收益仅延迟可控） -->
<!-- 验证: Record-RunGif.ps1 输出 30 帧 GIF 并回读校验，CASE GIF PASS ✅ -->

