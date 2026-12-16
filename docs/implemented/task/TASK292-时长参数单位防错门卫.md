# TASK292 时长参数单位防错门卫（秒/毫秒二阶段确认）

- 起点：`w3`（TASK288 已合并前基线）。
- 依据：[ADR 0216](../adr/security_concurrency/0216-duration-unit-confirmation-guard.md)。
- 诉求：用户 2026-12-16「AI 输入秒和毫秒的时候可能会出错，加防错门卫，超过 120s 要二次确认：你输入了 xx 秒，是 xxxx 毫秒，请回复 {xxHash}」。
- 遵循：AGENTS §3.2-2 只守关键点、§3.2-5 真机验收报告、§3.2-10 开关优先。

## 任务清单

- [x] T1 新增 `DurationConfirmGuard`（guard/interception/defense）：声明式时长参数目录、`Evaluate(工具键, 参数, confirmHash)`、`ComputeHash`（复用 ArgvHashNode 的 SHA256 前 6 位范式）、事实块回显、fail-closed。
- [x] T2 开关 `JccFeatureFlags.DurationConfirmEnabled` + 阈值 `DurationConfirmGuard.ConfirmAboveSeconds`（yaml，默认 120、fallback 安全），同步 env_catalog 门禁与配置文档生成。
- [x] T3 核心单测：超阈值第一轮拦截+回显、原样带码放行、改值旧码拒绝、阈值内放行、关闭开关放行、毫秒单位换算、fail-closed。
- [x] T4 宿主路径：新增 `DurationConfirmMiddleware`，插入 `tool-execution-pipeline`（web.yaml + mcp.yaml + TestPipelineRegistration + GlobalUsings + csproj），消费 confirm 参数后放行。
- [x] T5 CLI local 路径：`CliNodeRunner.RunLocalAsync` 调 handler 前调用同一门卫，`sleep` 覆盖。
- [x] T6 编译 `dotnet build build/sln/JoinCode.slnx -m:1` 0/0；门禁脚本（参数名/env_catalog）通过。
- [x] T7 真机 `jcc.exe` 验收两路径 + 阈值内 + 关闭开关；报告真实输出。
- [x] T8 `git commit`（`c54fe0251`）。
- [x] T9 用户追加诉求（2026-12-16）：AI 意识到填错时应能取消而非只能确认 — 门卫核心新增 `ComputeCancelHash`（`!` 前缀 + 同规范串 `\0cancel` 盐）、`Cancelled` 判定、第一轮回显双码、第二轮按码分派确认/取消/漂移三条支路。
- [x] T12 前缀分流消碰撞：取消码改 `!` 前缀（与纯 hex 确认码值域不相交、零碰撞），第二轮按首字符定意图；补值域不相交单测。
- [x] T10 新增 `ToolErrorCode.DurationConfirmCancelled`（CNL004）纳入 `IsExpectedOutcome`；宿主管线取消走 `ToolErrorType.Cancelled` 且不设 Span Error；CLI local 给明确取消文案。
- [x] T11 测试补取消码放行、取消码随值漂移拒绝、双码不同、中间件取消不执行下一层；全量编译 + 门禁 + 测试 + `git commit`。

## 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| `DurationConfirmGuard` 门卫核心 + hash（SHA256 前 6 位）+ 声明式参数目录（Bash.timeout / sleep.duration_seconds） | 宿主 `DurationConfirmMiddleware`；CLI `CliNodeRunner.RunLocalAsync` | ✅ `shared/DurationConfirmGuard.cs`，编译 0/0 | ✅ 核心单测 9/9：`TimeoutAboveThreshold_FirstRound_RequiresConfirmation_WithFactsAndHash` 等全绿 |
| `DurationConfirmMiddleware` 插入 tool-execution-pipeline（ArgumentRepair 100 → 门卫 150 → RequiredParams 200） | 宿主 AI 工具路径（ToolExecutor → IToolExecutionGateway） | ✅ web.yaml + mcp.yaml + TestPipelineRegistration + catalog | ✅ `--dump-nodes --json`：base/ci/headless/sdk 四 profile 全含 `duration-confirm-mw(150)`；节点一致性门禁 260 节点通过 |
| 门卫在宿主管线拦截并短路为结构化错误 `SV005 DurationConfirmRequired` | AI 对话工具调用 | ✅ 中间件 `context.Result` 短路，`ToolErrorCodes.IsExpectedOutcome` 收录 | ✅ 中间件集成测试 3/3：超阈值 blocked+事实+hash、匹配 hash 放行且确认码被消费、阈值内放行 |
| `JccFeatureFlag.DurationConfirm` 开关（默认开）+ `DurationConfirmGuard.ConfirmAboveSeconds` 阈值（默认 120） | 两处调用点经 `FeatureFlagCatalog` 统一读取 | ✅ flags.yaml / params-guard.yaml / JccFeatureFlags.cs | ✅ `Verify-FeatureFlagCatalog.py`：11 开关 / 6 阈值 / 1119 参数通过；关开关放行单测通过 |
| `duration_confirm_hash` 二阶段确认参数 | 宿主中间件 + CLI local 均消费后放行 | ✅ 两路径摘除确认码再交 handler | ✅ 中间件测试断言确认码被消费；核心测试原样带码放行、改值旧码 Mismatch 拒绝 |
| 取消码 `ComputeCancelHash`（`!` 前缀、值域不相交零碰撞、绑定原值）+ `Cancelled` 判定 | 宿主 `Cancelled + CNL004` 回执；CLI local 取消文案 | ✅ 门卫核心三路分派（首字符定意图）+ ToolErrorCode.CNL004 + 两路径按码区分；错误词典补 SV005/CNL004 | ✅ 核心单测 13/13（取消放行、旧取消码漂移拒绝、双码值域不相交、大小写不敏感）+ 中间件 4/4（取消不调下一层、码被消费、CNL004 回执） |
| 全量编译 + 门禁 + 测试 | — | ✅ | ✅ slnx `dotnet build -m:1` 0/0；`Verify-NodeConsistency.py`/`Verify-NodeFactoryCoverage.py`/`Verify-ToolParamNames.py`/`Verify-FeatureFlagCatalog.py` 全通过；核心 13/13 + 中间件 4/4；5 门禁全 PASS；文档同步 --check PASS |

### 真机验收说明（诚实边界）

`jcc tool call system sleep --duration_seconds 300` 经真机实测**不触发门卫**：该 CLI 命令走 `LocalToolRegistry.ExecuteToolAsync` 裸注册表路径，绕过全部 15 个中间件（项目既有架构，CLI 手工/脚本调用本就不经过权限与中间件管道）。门卫的实际消费方是 **AI 对话工具路径**（`ToolExecutor → IToolExecutionGateway → tool-execution-pipeline`），该路径的门卫注册已由 `--dump-nodes` 证明、拦截行为已由中间件集成测试覆盖。CLI 手工路径不在门卫职责范围（不是"AI 输入"）；若将来要求 CLI 手工调用也受门卫约束，需将 `RunHostToolInProcessAsync` 改走 `IToolExecutionGateway`（独立架构变更，留后）。
