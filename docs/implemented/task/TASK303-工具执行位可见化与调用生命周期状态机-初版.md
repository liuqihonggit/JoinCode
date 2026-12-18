# TASK303 — 工具执行位可见化与调用生命周期状态机（初版）

- 状态：implemented（2026-12-18 初版；全链补齐与验收口径修正见 [TASK302](TASK302-工具执行语义全链与生命周期收敛.md)）
- 上游：[ADR 0220](../adr/component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)、[ADR 0173](../adr/component_strategy/0173-tool-execution-semantics-registry.md)
- 背景：执行位注册表已落地，但只被 `QueryEngine` 消费；模型可见面零暴露，未登记工具隐式无预算前台等待，托管容器缺失静默退化。

> 修订：初版的 `BaseToolDefinition.Description` 只改了测试路径，真实 Provider 仍发裸 `Summary`；`ToolInfo.Execution` 当时也没有读方。TASK302 已补齐三个 Provider、动态 MCP、CLI `-h`、`/tools`、`McpToolSyncBridge`，并修复 backend 同步完成与开关缺失。以 TASK302 为准。

## 1. 范围与不做的事

| 做 | 不做 | 理由 |
|---|---|---|
| 执行位进基础工具描述 / 组目录 / `ToolInfo` | 重排 `tool_execution.yaml` 的 637 条标注 | 组默认是既有决策，本轮只补"可见"与"兜底" |
| `unregistered` 段（bounded 120s） | 给 MCP 工具逐个登记 | 动态集合无法穷举，只能给统一兜底 |
| `ToolCallLifecycle` 七相状态机 | 把 `ToolExecutionClass` 做成状态 | 配置是静态属性，状态是运行态 |
| `host is null` 告警 | 给 `ToolTaskHost` 加新取消语义 | 取消语义已由 0173 P5b 定案 |
| — | `Finalizing` 前把 Pending 句柄并入必达 | 0217 的后台感知源已按间隔提示，重复会造成收尾阻塞 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ToolExecutionClassText`（`ToolExecutionPolicy.cs`）：单一档位文本与预算渲染 | `BaseToolRegistry`、`ToolsSection`、`LocalToolRegistry` | ✅ | ✅ 单测 `ExecutionClassText_RendersBudgetAndHint` |
| `ToolExecutionPolicy.Unregistered*` + YAML `unregistered` 段 | `ResolveByToolId`（MCP / 插件工具） | ✅ | ✅ 门禁输出 `未登记工具(MCP/插件/外部): bounded 120s`；单测 `RealRegistry_DeclaresUnregisteredPolicy`、`Parse_RequiresBudgetForUnregisteredBounded` |
| `BaseToolRegistry.Describe` 追加执行位 | OpenAI / Anthropic / Responses 原生 `tools` 数组 | ✅（TASK302 补齐） | ✅ `Llm.Tests` 3 个 `BuildBaseTools_MixedTools...` 用例 |
| `ToolsSection` 组目录执行位分布 | 系统提示词 `tools` 段 | ✅ | ✅ 真机输出 `〔control 50 / bounded 2 / backend 2〕`（见 §4） |
| `ToolsSection` 基础工具逐条执行位 | 同上 | ✅ | ✅ 真机输出 `read（FileRead）…〔sync〕`（见 §4） |
| `tools.yml` 新增 `execution_legend` 文案块 | 同上 | ✅ | ✅ 真机输出首段图例（见 §4） |
| `ToolInfo.Execution` + `ExecutionLabel` | `/tools`、GUI、`McpToolSyncBridge` | ✅（TASK302 补齐） | ✅ `LocalToolRegistryTests`、`McpToolSyncBridgeTests` |
| `host is null` 进程级 WARN（仅一条） | `QueryEngine.ExecuteByExecutionClassAsync` | ✅ | ✅ 既有单测 `BackendTool_WithoutHost_FallsBackToForegroundWait` 保活退化行为；告警文本见 ADR 0220 §5 |
| `ToolCallLifecycle` 七相状态机 + 迁移表 | `QueryEngine`（前台）、`ToolTaskHost`（托管） | ✅ | ✅ 单测 13 条（合法/非法/终态唯一/并发取消/Pending 来源） |
| `ToolTaskStatus` 由 `ToolCallPhase` 投影 | GUI / `tool_task_list` / 状态词 | ✅ | ✅ `ToolTaskHostTests` 7 条全绿（未改断言） |
| 预算到期与完成竞态返回真实结果 | `QueryEngine` bounded 分支 | ✅ | ✅ 单测 `ExceedBudget_AfterComplete_KeepsResult`（状态机层）+ bounded 既有用例 |
| `[TOOL-STATE]` 诊断 | `Diag` | ✅ | ✅ 状态机迁移路径全部留痕（单测覆盖非法边） |

## 3. 改动文件

```
resources/tools/tool_execution.yaml                     # + unregistered 段
resources/prompts/sections/tools/tools.yml              # + execution_legend
modules/abstractions/abstractions_primitives_tools/
  src/cli_nodes/execution/ToolExecutionPolicy.cs        # + 文本渲染 / unregistered / 缓存入口
  src/cli_nodes/BaseToolRegistry.cs                     # 描述后缀
modules/abstractions/abstractions_models/models/models_tools/ToolInfo.cs   # + execution
modules/abstractions/hands/tools/interfaces/ToolCallLifecycle.cs           # 新增
modules/abstractions/hands/tools/interfaces/IToolTaskHost.cs               # StartOptions + Lifecycle
modules/cognition/prompts/sections/tools/ToolsSection.cs                   # 组目录/基础工具标注
modules/cognition/hands_core/tool_handlers/core/registry/LocalToolRegistry.cs   # ToolInfo.execution
modules/cognition/hands_core/tool_handlers/core/task_host/ToolTaskHost.cs       # 复用 lifecycle
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.ToolExecution.cs  # 接线
non_deliverables_tools/scripts/Verify-ToolExecutionPolicy.py               # unregistered 校验
```

## 4. 验收记录

**门禁** `python non_deliverables_tools/scripts/Verify-ToolExecutionPolicy.py`（exit=0）：

```
执行语义注册表: resources\tools\tool_execution.yaml
分组数: 13  工具总数: 637
未登记工具(MCP/插件/外部): bounded 120s

组           工具    覆盖    默认解析  control/sync/bounded/backend
agent       54     4      50  50/0/2/2
...
合计: control=228 sync=94 bounded=260 backend=55

[OK] node.yaml 与执行语义注册表一致
```

**全仓编译** `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`：

```
[build] 模式=Fast 项目=239 配置=Debug
[build] 通过：239 个项目，用时 01:57.71
```

**单测**（`--no-build`，各自全量）：

| 项目 | 结果 |
|---|---|
| `Abstractions.Primitives.Tools.Tests` | 通过 189 / 失败 0 |
| `Hands.ToolHandlers.Tests` | 通过 779 / 失败 0 |
| `Brain.Other.Tests` | 通过 705 / 失败 0 |
| `Brain.Prompts.Tests` | 通过 232 / 失败 0 |
| `Mcp.Tests` | 通过 445 / 失败 0 |
| `McpToolDispatch.Tests` | 通过 544 / 失败 0 |

**真机** `jcc.exe prompt --section tools`（节选，原样）：

```
 - 工具后面的〔…〕是执行位，直接决定这次调用会不会把回合卡住：〔control〕毫秒级控制面，可连续调用；〔sync〕前台等待，结果立即可用；〔bounded〕前台最多等预算秒数，超时转后台并返回 task_id；〔backend〕立即返回 task_id，结果稍后自动送回。收到 task_id 说明任务仍在跑 —— 不是失败，不要重发同一调用。
 - 本轮 tools 字段中始终注册的工具（共 10 个，无需再发现）：
   - read（FileRead）— 读取指定路径的文件内容，可按行偏移与行数限制截取〔sync〕
   - bash（Bash）— 在 shell 中执行命令，用于系统操作与探索 CLI 工具目录树〔bounded〕
   ...
   - agent（jcc-tool-agent，54 个）〔control 50 / bounded 2 / backend 2〕plan 模式与步骤编排、子代理控制、worktree 管理
   - github（jcc-tool-github，173 个）〔bounded 170 / backend 3〕PR、issue、review、workflow 等 GitHub 全量操作与 REST 直调
   - shell（jcc-tool-shell，27 个）〔control 13 / bounded 10 / backend 4〕bash、powershell、C# 代码沙箱、构建队列
```

**未验证路径**：真实 MCP 长任务的 120 秒转托管（需要可复现的外部 MCP 服务，本次未构造）；`host is null` 的 WARN 文本只在代码层确认，未在真机日志里制造无容器的宿主场景。