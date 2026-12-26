# TASK371 — 全前台执行方案三级开关与 AB 实验落地

<!-- TASK-STATUS
status: completed
evidence: .xxx/foreground-ab/（图例关→开、TOOL-STATE 关→开）；全仓构建 240 项目通过；4 个关键点测试组通过；7 项门禁通过
updated: 2026-12-26
-->

- 状态：已完成（2026-12-26）
- 关联：[ADR 0253](../adr/architecture/0253-all-foreground-execution-mode-switches.md) · [DSG081](../design/DSG081-全前台与全后台AB实验设计.md) · [ADR 0221](../adr/architecture/0221-all-background-admission-and-bounded-wait-hook.md) · [ADR 0172](../adr/architecture/0172-execution-ownership-background.md)

## 1. 范围

交付「全前台 vs 全后台」AB 实验所需的三级开关与全部接线：工具域（QueryEngine 分流、提示词同源、Shell 三个后台化泄漏点）与子代理域（`agent` 的 `subagent_type` / fork / teammate 路径），并保留全后台现状零变化。

不改面：`AllBackground` 与四档执行位登记表（`tool_execution.yaml`）不改；工具注册表与权限体系不改；蜂群蜜蜂、记忆抽取/提示回调、`subagent_control` 恢复、感知守护进程等系统内部后台动作保持后台。

## 2. 批次与退出判据

| 批 | 内容 | 退出判据 | 结果 |
|---|---|---|---|
| B0 开关与判定 | `AllForeground` / `AllForegroundTools` / `AllForegroundSubagents` 登记（枚举 + YAML + 门面），`JccExecutionMode` 唯一判定与启动诊断 | `Verify-FeatureFlagCatalog.py` 通过；三开关分级合法 | 通过（67 开关，多级 45 / 单级存量 22） |
| B1 工具域 | QueryEngine 全前台分流与跳过预检；`ToolsSection` 三态图例 + `tools.yml` 新图例；`ToolExecutionClassText` 全前台提示；Shell 三个泄漏点压过 | 单测关键点通过；`jcc prompt --section tools` 关→开图例与 `[TOOL-STATE]` 行有差异 | 通过 |
| B2 子代理域 | `AgentBackgroundSpawnMiddleware` 强制前台；`AgentForkMiddleware` fork 路径跟随开关并返回终稿；teammate 路径全前台改走 fork | 单测关键点通过；构建 0 警告 | 通过 |
| B3 验收 | 全仓编译（跨域契约变更）；关键点单测；真机二值证据落盘；文档门禁与索引 | 全仓构建 0 警告；单测全绿；文档门禁通过 | 通过 |

## 3. 开关

| key | env | 默认 | fail_safe | parent |
|---|---|---|---|---|
| `AllForeground` | `JCC_ALL_FOREGROUND` | false | false | —（总开关） |
| `AllForegroundTools` | `JCC_ALL_FOREGROUND_TOOLS` | true | true | `AllForeground` |
| `AllForegroundSubagents` | `JCC_ALL_FOREGROUND_SUBAGENTS` | true | true | `AllForeground` |

优先级：`AllForeground` 系列 > `AllBackground` > 四档分流。一臂一进程；`QueryEngine` 构造期快照。

## 4. 四列验收表

| 编号 | 批 | 调整功能（基建实现） | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|---|
| F01 | B0 | 三开关登记：`JccFeatureFlag` 枚举 + `flags.yaml`（parent 分级）+ `JccFeatureFlags.*Enabled` | `JccFeatureFlag.cs` / `flags.yaml` / `JccFeatureFlags.cs` | 是 | 是（`Verify-FeatureFlagCatalog.py` 通过：67 开关 / 多级 45） |
| F02 | B0 | `JccExecutionMode` 唯一判定（总开关 ∩ 子开关）+ QueryEngine 构造期快照与 `[TOOL-STATE]` 启动诊断（含双开 WARN） | `JccExecutionMode.cs` / `QueryEngine.cs` | 是 | 是（真机 `JCC_DEBUGLOG=1` 关→开：`allForeground=False…` → `allForeground=True…` + WARN 行） |
| F03 | B1 | QueryEngine 全前台分流：`_allForegroundTools` 顶级条件走 `InvokeForegroundAsync`（仅 Control 保留预算）；全前台跳过 `PrecheckPermissionAsync` | `QueryEngine.ToolExecution.cs` | 是 | 是（`QueryEngineExecutionClassTests` 24 通过：backend 工具全前台 Completed 且 host StartCount=0；子开关关回退 Pending） |
| F04 | B1 | 提示词三态图例：全前台 → `execution_legend_all_foreground`；`tools.yml` 新增全前台图例 | `ToolsSection.cs` / `tools.yml` | 是 | 是（`ToolsSectionTests` 11 通过；真机 `jcc prompt --section tools` 关→开图例切换） |
| F05 | B1 | 工具描述提示：全前台时 `ExecutionModeHint` 提示前台启动方式，执行位短句改「本轮全前台」不再声称后台 | `ToolExecutionClassText.cs` | 是 | 是（全仓构建通过；`Verify-PromptYamlConsistency.py` 103 个 yml 通过） |
| F06 | B1 | Shell `run_in_background` / `auto_background` 全前台忽略 | `ShellBackgroundMiddleware` / `ShellExecutionMiddleware` | 是 | 是（`ShellBackgroundMiddlewareTests` 3 通过：全前台不注册后台、直接走后续链） |
| F07 | B1 | `AbsoluteTimeoutMiddleware` 全前台不 `TryDetach`，回退 `forceCts.Cancel()` + 超时错误 | `AbsoluteTimeoutMiddleware.cs` | 是 | 部分（全仓构建通过；无针对 Detach 替身的单测） |
| F08 | B1 | `SystemActuatorCommandContext.HandleTimeout` 全前台不 `Detach()`，改 `Kill()` | `SystemActuatorCommandContext.cs` | 是 | 部分（全仓构建通过；无超时定时器直测） |
| F09 | B2 | `AgentBackgroundSpawnMiddleware` 全前台强制 `runInBackground=false`（覆盖显式 `run_in_background=true`） | `AgentBackgroundSpawnMiddleware.cs` | 是 | 是（`AgentBackgroundSpawnMiddlewareTests` 8 通过：显式后台被压成前台，Spawns 空、SpawnOptions.RunInBackground=false） |
| F10 | B2 | `AgentForkMiddleware` fork 路径跟随开关并全前台返回终稿（含失败态错误结果） | `AgentForkMiddleware.cs` | 是 | 部分（全仓构建通过；依赖 LLM 回合的 fork 终稿链路未真机） |
| F11 | B2 | `AgentForkMiddleware` teammate 路径全前台改走 fork 同步（无 `IForkSubAgentManager` 时保留 teammate 并诊断） | `AgentForkMiddleware.cs` | 是 | 部分（全仓构建通过；依赖运行期 teammate/fork 组件） |
| F12 | B3 | 关键点单测 4 组：QueryEngine 全前台 2 例、子代理强制前台 1 例、图例切换 1 例、Shell 后台忽略 1 例 | `brain_other_tests` / `hands_tool_handlers_tests` / `brain_prompts_tests` / `hands_shell_tests` | 是 | 是（24 + 8 + 11 + 3 全部通过） |
| F13 | B3 | 真机二值证据：`jcc prompt --section tools` 图例关→开 + `[TOOL-STATE]` 诊断行关→开 | `.xxx/foreground-ab/` | 是 | 是（原样输出见 §5） |

## 5. 验收命令与真实输出

**全仓构建**（跨域契约变更，`flags.yaml` 等资源生成输入触发自动升级全仓）：

```
[全仓] 改动命中契约面/资源生成输入 3 个文件 — 自动升级全仓编译。
[build] 模式=Fast 项目=240 配置=Debug
[build] 通过：240 个项目，用时 02:18.22
```

**门禁**：

```
[OK] 开关目录通过：67 开关（多级 45 / 单级存量基线 22）/ 6 阈值 / 1200 参数 / 97 TUI 参数（分域 16 文件）
[OK] 索引计数: docs/README.md 四状态计数与 ADR 目录地图（227 个 ADR）全部对账通过
文书三要素门禁通过
[OK] 新文书登记覆盖: scope 内 232 份文书：登记 232，存量基线 0/0，无新增漏登
[OK] ADR 编号门禁通过：248 个 ADR，历史重号 12 组（冻结基线 12 组）
[OK] 任务编号门禁通过：364 份任务文档，TASK152+ 编号唯一且标题一致
[PROMPT-GATE] OK 103 个 yml 全部通过（yml 为唯一来源）
JCC-A 条例门禁通过
[OK] 环境变量词典通过：177 项（用户 133 / 诊断 21 / 内部 17 / 测试 6）
[OK] node.yaml 与执行语义注册表一致
[OK] 工具与命令表面四表一致
[OK] 索引中的文本文件全部为 LF
```

**关键点单测**：

```
QueryEngineExecutionClassTests   : 通过 24 / 总计 24
AgentBackgroundSpawnMiddlewareTests: 通过 8 / 总计 8
ToolsSectionTests                : 通过 11 / 总计 11
ShellBackgroundMiddlewareTests   : 通过 3 / 总计 3
```

**真机二值（关 → 开，同输入）**：

`jcc prompt --section tools`（原始文件 `.xxx/foreground-ab/tools-off.txt` / `tools-on.txt`）：

```
[关] - 本次运行采用“万物皆后台”：所有业务工具都会先启动后台；若在短窗口内完成则直接返回结果，否则返回 task_id。〔control〕是控制面例外（tool_task_* 等）
[开] - 本次运行采用“全前台”：所有工具调用都会同步等待并直接返回真实结果，不会返回 task_id，也不存在需要等待或取消的后台任务（无需调用 tool_task_*）。
```
（输出大小 7178 → 6774 字节；`Compare-Object` 4 条差异全部落在图例段：3 行「万物皆后台」替换为 1 行「全前台」）

`JCC_DEBUGLOG=1 jcc -p "回复 1"` 诊断行（原始文件 `.xxx/foreground-ab/run-off.err` / `run-on.err`）：

```
[关] [TOOL-STATE] allBackground=True allForeground=False allForegroundTools=False allForegroundSubagents=False eagerWaitMs=50 controlBudgetMs=2000
[开] [TOOL-STATE] allBackground=True allForeground=True allForegroundTools=True allForegroundSubagents=True eagerWaitMs=50 controlBudgetMs=2000
[开] [TOOL-STATE] WARN 全前台与全后台开关同时开启：按 ADR 0253 全前台优先
```

## 6. 未验证路径及原因

- 真实 LLM 端到端多轮（工具返回内联、子代理终稿）：本机 `DEEPSEEK_API_KEY` 被上游 401 拒绝，`jcc -p` 无法完成模型调用；执行分支由 F03/F09 单测覆盖，图例与诊断由 F13 真机二值覆盖。
- F07 / F08 的 Shell 到期交权禁用分支：`TryDetach` 依赖真实 `SystemActuatorCommandContext` 运行态与活动时长时钟，未构造替身直测；由全仓构建 + 代码分支覆盖，列入后续回归关注。
- F10 / F11 的 fork 同步终稿与 teammate 改走 fork：依赖运行期 `IForkSubAgentManager` / `IInProcessTeammateTaskExecutor` 与完整 LLM 回合，未做真机。
- 真实 LLM 实验本身（DSG081 的 30 任务 × 4 臂）：属研究者执行环节，不在本次代码交付范围。