# TASK377 — 上下文交接与渐进式压缩切换实验落地

<!-- TASK-STATUS
status: in_progress
evidence: P1：全仓构建 240 项目 0 错；ContextHandoffTests 11/11；真机 mock 服务端二值（关→开）[CTX-HANDOFF] 诊断与 C 臂台账/交接文档落盘；Verify-FeatureFlagCatalog 等 10 项门禁通过
updated: 2026-12-28
-->

- 状态：实施中（P1 已完成并提交，P2/P3 待继续）
- 关联：[DSG082](../../proposed/design/DSG082-上下文交接与渐进式压缩AB实验设计.md) · [ADR 0053](../adr/context_prompt/0053-context-compaction-layered-mechanism.md) · [ADR 0156](../adr/context_prompt/0156-context-window-proactive-prevention.md) · [ADR 0180](../adr/component_strategy/0180-service-manifest-yaml-single-truth.md) · [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0253](../adr/architecture/0253-all-foreground-execution-mode-switches.md)

## 1. 范围与批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 开关 + 影子 | 三开关、四参数、`JccContextHandoffMode`、`[CTX-HANDOFF]` 启动诊断、`ContextHandoffCheckpointWriter`（8 字段 + token 校验）、影子台账 JSONL 与 `handoff.md`、`ShouldAutoCompact` 阈值分叉、`SessionController` 影子接线 | 编译 0 警告；关→开各一次；关态无 handoff 台账、开态 C 臂 `shadow_recorded` 且继续 Legacy 压缩 | 已完成（2026-12-28） |
| P2 硬切 + 档案 | `ContextHandoffWindowSwitcher`、`ContextHandoffArchiveIndexer`、`recall_history` 工具、`ContextHandoffMiddleware` 与 `compact-pipeline` 节点 | B 臂出现 `WindowSwitched`；旧消息可从档案读回；tool-call 组不被拆 | 待实施 |
| P3 消融 + 放量 | D 臂、指标采集、30 任务配对实验 | 按 DSG082 §6.3 判据出结论 | 待实施 |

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

实现说明：DSG082 §2.1 假设自动压缩走 `AutoCompactService` 管道，实际活动链是 TASK070 C4 的 `SessionController.TryTriggerAutoCompact → RunAutoCompactAsync → ChatService.SendMessageAsync(compactPrompt) → CompactHistoryAsync`（`compact-pipeline` 当前无生产调用方）。本任务保持 Legacy 路径逐位不变，把 `IContextHandoffService` 作为活动链与后续管道节点共用的唯一交接入口；`ContextHandoffMiddleware` 与 `compact-pipeline` 插入在 P2 落地。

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

## 4. 未验证路径及原因

- 正式切窗（B 臂）与档案检索（`recall_history`）：P2 范围，P1 正式模式暂 fail-safe 回退 Legacy。
- 真实 LLM 交接文档质量与 30 任务 AB/AAB 实验：本机 `DEEPSEEK_API_KEY` 上游 401；需研究者用可用模型凭据按 DSG082 §6 执行。
- `-p` 单回合路径存在既有行为：回合返回即退出会掐断后台压缩任务；探针用 `--input-format stream-json` 保持进程存活覆盖该窗口，未改动该产品行为（不在 DSG082 范围）。
