# TASK378 — 上下文交接与渐进式压缩切换实验落地

<!-- TASK-STATUS
status: in_progress
evidence: P1+P2 完成并提交；构建 240 项目 0 错、ContextHandoff 16/16、RecallHistory 3/3；真机二值关→开（C 影子）、B 臂 window_switched + recall_history 读回、D 臂 ActiveNoArchive 且工具面少 recall_history；指标汇总脚本自测通过；P3 30 任务实验因本机 API 401 阻塞
updated: 2026-12-28
-->

- 状态：实施中（P1、P2 已完成并提交；P3 的 D 臂真机与指标采集脚本已完成，30 任务配对实验待可用模型凭据）
- 关联：[DSG082](../../proposed/design/DSG082-上下文交接与渐进式压缩AB实验设计.md) · [ADR 0053](../adr/context_prompt/0053-context-compaction-layered-mechanism.md) · [ADR 0156](../adr/context_prompt/0156-context-window-proactive-prevention.md) · [ADR 0180](../adr/component_strategy/0180-service-manifest-yaml-single-truth.md) · [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0253](../adr/architecture/0253-all-foreground-execution-mode-switches.md)

## 1. 范围与批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 开关 + 影子 | 三开关、四参数、`JccContextHandoffMode`、`[CTX-HANDOFF]` 启动诊断、`ContextHandoffCheckpointWriter`（8 字段 + token 校验）、影子台账 JSONL 与 `handoff.md`、`ShouldAutoCompact` 阈值分叉、`SessionController` 影子接线 | 编译 0 警告；关→开各一次；关态无 handoff 台账、开态 C 臂 `shadow_recorded` 且继续 Legacy 压缩 | 已完成（2026-12-28） |
| P2 硬切 + 档案 | `ContextHandoffWindowSwitcher`、`ContextHandoffArchiveIndexer`、`recall_history` 工具、`ContextHandoffMiddleware` 与 `compact-pipeline` 节点 | B 臂出现 `WindowSwitched`；旧消息可从档案读回；tool-call 组不被拆 | 已完成（2026-12-28） |
| P3 消融 + 放量 | D 臂、指标采集、30 任务配对实验 | 按 DSG082 §6.3 判据出结论 | 部分完成（D 臂真机、`Summarize-ContextHandoffExperiment.py` 已交付；30 任务实验因 `DEEPSEEK_API_KEY` 401 阻塞） |

## 2. P1 实现落点

| 编号 | 改动 | 落点 | 已实现 | 已验收 |
|---|---|---|---|---|
| F01 | 三级开关登记（`ContextHandoff` / `ContextHandoffShadow` / `ContextHandoffHistorySearch`，parent 分级） | `JccFeatureFlag.cs` / `JccFeatureFlags.cs` / `flags.yaml` | 是 | 是（`Verify-FeatureFlagCatalog.py`：71 开关 / 多级 49；真机诊断关→开） |
| F02 | 四个数值参数登记 | `params-cognition.yaml`（`ContextHandoff.TriggerPercent/RecentMessagesToKeep/CheckpointMaxTokens/WriteTimeoutMs`） | 是 | 是（`Verify-FeatureFlagCatalog.py` 1204 参数；构造期参数快照消费） |
| F03 | 唯一判定入口 `JccContextHandoffMode` + 模式枚举 | `modules/abstractions/abstractions_primitives_shared/shared/JccContextHandoffMode.cs` | 是 | 是（模式矩阵 4 例） |
| F04 | `AutoCompactService.ShouldAutoCompact` 阈值分叉（非 Legacy 用 TriggerPercent） | `AutoCompactService.cs` | 是 | 是（单测：160000 触发 / 159999 不触发；Legacy 167000 才触发） |
| F05 | 交接文档写入器（8 字段模板 + 非空校验 + token 上限 + 超时） | `ContextHandoffCheckpointWriter.cs` / `ContextHandoffFields.cs` / `context_handoff.yml` / `ContextHandoffPromptTemplate.cs` | 是 | 是（单测：合法 8/8、缺字段失败、超限失败；真机 8/8 tokens=98） |
| F06 | 影子台账 JSONL + 交接文档落盘 + 状态机 | `ContextHandoffService.cs` / `ContextHandoffLedger.cs` / `ContextHandoffStateMachine.cs`（登记 `state_machines.yaml`） | 是 | 是（真机 C 臂 `ledger.jsonl` + `handoff-*.md`） |
| F07 | 启动诊断 `[CTX-HANDOFF]` | `QueryEngine.cs` | 是 | 是（真机二值原样输出） |
| F08 | 活动压缩链接线（影子：只写文档与台账，行为不变继续 Legacy） | `SessionController.Processing.cs`（`RunAutoCompactAsync`） | 是 | 是（真机 C 臂 handoff 1 次 + compact 1 次；A 臂 handoff 0 次 + compact 1 次） |

实现说明：DSG082 §2.1 假设自动压缩走 `AutoCompactService` 管道，实际活动链是 TASK070 C4 的 `SessionController.TryTriggerAutoCompact → RunAutoCompactAsync → ChatService.SendMessageAsync(compactPrompt) → CompactHistoryAsync`（`compact-pipeline` 当前无生产调用方）。本任务保持 Legacy 路径逐位不变，把 `IContextHandoffService` 作为活动链与管道节点共用的唯一交接入口；`ContextHandoffMiddleware` 已插入 `compact-pipeline`（`microcompact-mw` 之后 `session-memory-compact-mw` 之前，profile 优先级 450），并复用同一服务。

### 2.1 P2 实现落点

| 编号 | 改动 | 落点 | 已实现 | 已验收 |
|---|---|---|---|---|
| F09 | 交接窗口切换器（交接文档 + 最近 N 条完整消息；tool-call 组按 Assistant+后续 Tool 成组不拆） | `ContextHandoffWindowSwitcher.cs` | 是 | 是（单测 1 例：N=2 时结尾保留 4 条完整组消息、移出 3 条；真机 B 臂 `removed=1 preserved=1`） |
| F10 | 档案索引器（切换前 `SaveFoldArchiveAsync` 到 default 桶；失败返回 null 不切窗） | `ContextHandoffArchiveIndexer.cs` | 是 | 是（单测存档失败回退 Legacy；真机档案 JSON 含旧消息且 `archiveId` 非空） |
| F11 | 正式切窗编排（写文档 → 校验 → 规划 → 存档 → 安装替换历史 → 状态机 `WindowSwitched → ActiveWithArchive/ActiveNoArchive`；任一失败回退 Legacy） | `ContextHandoffService.cs` | 是 | 是（单测 B/D 臂与存档失败回退；真机 B 臂 `window_switched state=ActiveWithArchive`） |
| F12 | 替换历史安装操作（`HandoffHistory` 管理操作 + 处理器）：清空窗口 → 静态前缀 → 交接文档 user 消息 → 保留消息（含 tool-call 元数据）→ 文件/TODO 恢复 | `IChatService.SwitchHandoffWindowAsync` / `ChatService.cs` / `HandoffHistoryHandler.cs` | 是 | 是（真机第二回合请求含 `[上下文交接文档]` 与保留消息，不再含被移出的第一轮用户消息） |
| F13 | `ContextHandoffMiddleware` + `compact-pipeline` 节点与 profile 接线 | `ContextHandoffMiddleware.cs` / `chat.yaml` / `profiles/base/chat.yaml` | 是 | 是（单测产生 `CompactLevel.ContextHandoff` + metadata `handoffId/archiveId/checkpointTokens`；`Verify-NodeConsistency.py` 280 节点通过） |
| F14 | `recall_history` 只读工具（query/fold_id/limit，来源 archive id，token 上限受 `ContextHandoff.RecallMaxTokens` 约束并截断记日志） | `RecallHistoryToolHandlers.cs` / `SystemToolName.cs` / 工具表面五表 | 是 | 是（单测 3/3；真机 B 臂 init 工具清单含 `recall_history`，实际调用返回 `[fold-…] User: 第一轮口令…`） |
| F15 | 工具暴露门禁：仅 `ContextHandoffMode.Handoff` 注册 `recall_history`（A/C/D 臂无此工具） | `McpParts.cs` | 是 | 是（真机 B 臂 422 工具含 `recall_history`；影子/关闭/消融模式过滤代码路径 + 单测拒绝） |

## 3. P1 验收命令与真实输出

**全仓构建**：

```
[build] 通过：240 个项目，用时 00:23.14
```

**关键点单测**：

```
dotnet test modules/cognition/brain_context_tests/Brain.Context.Tests.csproj -c Debug --no-build --filter "FullyQualifiedName~ContextHandoffTests"
已通过! - 失败: 0，通过: 11，已跳过: 0，总计: 11
```

**门禁**：

```
[OK] 开关目录通过：71 开关（多级 49 / 单级存量基线 22）/ 6 阈值 / 1204 参数 / 99 TUI 参数（分域 16 文件）
[OK] 数值常量分类台账通过：384 项在册
JCC-A 条文登记 11 章 / 43 条；层模型 173 个项目；洋葱依赖 0 项新增；生产零锁；状态机登记 20 个
[OK] 环境变量词典通过：178 项
[OK] 零件目录一致: nodes=279 services=947
[PROMPT-GATE] OK 105 个 yml 全部通过
```

**真机二值（关 → 开，同一输入；mock OpenAI 兼容服务端，隔离 appdata 与工作目录；证据 `.xxx/ctx-handoff-p1/final2/`）**：

`off`（`JCC_CONTEXT_HANDOFF=0`）诊断与模型请求计数：

```
[CTX-HANDOFF] enabled=False shadow=False history=False triggerPercent=80
请求计数: turn=4（含后台辅助）, compact=1, handoff=0
台账: 空（无任何 handoff 记录）  交接文档: 无
```

`on`（`JCC_CONTEXT_HANDOFF=1`，影子默认开）诊断、台账与请求计数：

```
[CTX-HANDOFF] enabled=True shadow=True history=True triggerPercent=80
[CTX-HANDOFF] shadow=recorded handoffId=deb15bd466e6 fields=8/8 tokens=98 reason=-
请求计数: turn=5（含后台辅助）, handoff=1, compact=1（影子记录后继续 Legacy 压缩）
```

台账原样（`.xxx/ctx-handoff-p1/final2/on/ledger.jsonl`）：

```
{"runId":"20261227210622-62124","arm":"C","sessionId":"20261227-2106-work-on-w3-parent-2","mode":"shadow","triggerTokens":340000,"checkpointTokens":98,"checkpointFieldsComplete":8,"archiveId":"","switchResult":"shadow_recorded","fallbackReason":"","elapsedMs":8290,"timestamp":"2026-12-27T21:06:30.9278190+00:00"}
```

交接文档：`.xxx/ctx-handoff-p1/final2/on/handoff-20261227-2106-work-on-w3-parent-2.md`（8 字段齐全，98 token ≤ 2000）。

## 3.1 P2 验收命令与真实输出

**全仓构建（P2 重跑）**：

```
[build] 通过：240 个项目，用时 00:17.76
```

**关键点单测**：

```
ContextHandoff（含 Window 测试）: 通过 16 / 总计 16
RecallHistoryToolHandlersTests : 通过 3 / 总计 3
```

**门禁（P2 相关）**：

```
[OK] 开关目录通过：71 开关（多级 49）/ 6 阈值 / 1205 参数 / 99 TUI 参数
[OK] 节点一致性通过: 280 节点 / 124 消费点（新增 compact-pipeline:context-handoff-mw）
[OK] 零件目录一致: nodes=280 services=953
[OK] typed=1103 serviceIds=659 baseline=1103 hostOnly=88
[OK] node.yaml 与执行语义注册表一致
[OK] 工具与命令表面四表一致
[OK] 斜杠命令对账通过: 97 个命令 / 101 个参数
[OK] 参考页与源码一致（Gen-UserReferenceDocs --check / Sync-OrgReferenceDocs --check）
[OK] JCC-A 条例门禁通过（状态机 20 个）；数值常量分类台账 384 项；环境变量词典 178 项
```

**真机 B 臂（`JCC_CONTEXT_HANDOFF=1`、`SHADOW=0`、`HISTORY_SEARCH=1`；mock 服务端 + 隔离 appdata/工作目录；证据 `.xxx/ctx-handoff-p1/final-p2c/`、`.xxx/ctx-handoff-p1/final-p2b/`）**：

```
[CTX-HANDOFF] enabled=True shadow=False history=True triggerPercent=80
[CTX-HANDOFF] window_switched handoffId=2f0777d0aaca archiveId=fold-20261227212707-f7fa6f6f removed=1 preserved=1 postTokens=90 state=ActiveWithArchive
request_counts: turn2_toolcall=1, tool_pending_followup=1, handoff=1, turn=3（含后台辅助）
init tools: 422 个，含 recall_history
```

台账原样（`.xxx/ctx-handoff-p1/final-p2c/B/ledger.jsonl`）：

```
{"runId":"20261227212706-9916","arm":"B","sessionId":"20261227-2127-ctx-handoff-p2-1798406821-no-branch-parent-2","mode":"handoff","triggerTokens":340000,"checkpointTokens":88,"checkpointFieldsComplete":8,"archiveId":"fold-20261227212707-f7fa6f6f","switchResult":"window_switched","fallbackReason":"","elapsedMs":250,"timestamp":"2026-12-27T21:27:07.2600807+00:00"}
```

档案读回（`appdata/notebook/default/fold-20261227212707-f7fa6f6f.json`）：`messageCount=1`，`summary` 为 8 字段交接文档，`messages[0].content` 含第一轮用户口令（被移出当前窗口）；第二回合请求包含 `[上下文交接文档]` 与保留消息、不再包含第一轮用户消息；`recall_history` 真机调用回灌结果原样（`.xxx/ctx-handoff-p1/final-p2b/B/run.log`）：

```
[fold-20261227212707-f7fa6f6f] User: 第一轮口令… 请回复 ok
```

## 3.2 P3 已交付部分（D 臂与指标采集）

**D 臂真机探针**（`JCC_CONTEXT_HANDOFF=1`、`SHADOW=0`、`HISTORY_SEARCH=0`；证据 `.xxx/ctx-handoff-p1/final-p3-d/`）：

```
[CTX-HANDOFF] enabled=True shadow=False history=False triggerPercent=80
[CTX-HANDOFF] window_switched handoffId=1e476849e551 archiveId=fold-20261227213127-e0797aa3 removed=1 preserved=1 postTokens=90 state=ActiveNoArchive
init tools: 421 个，不含 recall_history（B 臂为 422 个，差 1 个只读工具）
```

台账原样（`.xxx/ctx-handoff-p1/final-p3-d/D/ledger.jsonl`）：

```
{"runId":"20261227213127-61676","arm":"D","sessionId":"20261227-2131-ctx-handoff-p2-1798407081-no-branch-parent-2","mode":"handoff_no_archive","triggerTokens":340000,"checkpointTokens":88,"checkpointFieldsComplete":8,"archiveId":"fold-20261227213127-e0797aa3","switchResult":"window_switched","fallbackReason":"","elapsedMs":252,"timestamp":"2026-12-27T21:31:27.9506226+00:00"}
```

D 臂探针检查全过：`window_switched_diag / d_ledger / recall_tool_absent / turn2_has_handoff_doc / turn2_no_alpha / no_compact_request` 均为 `true`；第二回合含交接文档、不含被移出的第一轮口令，未出现 Legacy compact 请求。

**指标采集脚本**：`non_deliverables_tools/scripts/Summarize-ContextHandoffExperiment.py` 读取台账 JSONL 与任务记录 JSONL（每任务每臂一行，含 `arm/taskId/passed/repeatedToolCalls/totalTokens/wallClockSec/recallCalls/recallHits/checkpointFieldsComplete`），输出 §6.2 指标汇总并按 §6.3 判据给结论；样本不足、C 臂完整率 < 90%、B 臂回退率 > 5% 或缺台账时明确输出「数据不足/暂缓/保留双轨」，不伪造采纳结论。已用 B/D 真机台账与 4×30 合成任务数据自测：

```
| B | 30 | 83.3% | 2.0 | 105000 | 320.0 | 60/30 |
结论：采纳 Handoff（满足 §6.3 判据，仍需人工复核实验暴露记录）
```

（上述合成行仅用于验证判据计算逻辑，不是实验结果；真实 30 任务实验未执行。）

## 4. 未验证路径及原因

- P3 消融臂与指标采集：D 臂工具面过滤已在 `McpParts.cs` 落地并由单测覆盖；30 任务配对 A/B/C/D 实验尚未执行。
- 真实 LLM 交接文档质量与 30 任务 AB/AAB 实验：本机 `DEEPSEEK_API_KEY` 上游 401；需研究者用可用模型凭据按 DSG082 §6 执行。
- `-p` 单回合路径存在既有行为：回合返回即退出会掐断后台压缩任务；探针用 `--input-format stream-json` 保持进程存活覆盖该窗口，未改动该产品行为（不在 DSG082 范围）。
- `recall_history` 默认按 `AllBackground` 语义先返回 task_id（既有执行位策略），后台完成后由完成回灌送回结果；探针已验证真实调用与结果回灌，未改变该全局策略。
