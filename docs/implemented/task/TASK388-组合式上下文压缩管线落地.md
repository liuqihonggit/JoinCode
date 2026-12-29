# TASK388 — 组合式上下文压缩管线落地

> 根因：三种压缩策略互斥整包实现，请求级微压缩与持久化折叠无法组合、无法共用回退与保护机制。
> 触发条件：落地 DSG085 的组合式压缩零件、预设组装、分层防御与结构化 AI 提案时适用。
> 有效期：2027-12-30（到期复审；条件变化即重估）

<!-- TASK-STATUS
status: completed
evidence: P0–P3 实现并分段提交（dd79c532a / a5661382d / 4c4ecfb4e / e6eb18e8e）；Brain.Context.Tests 1104/1104（连续 3 次全绿）、Composition 压缩相关 32/32；增量 CLI 构建 0 警告 0 错误；rebase 后 11 臂探针全绿；静态门禁通过；文档迁 implemented 并避让重编号为 TASK388；提案指引接入 MapReduce/Handoff 提示词并消除 AppData 全局测试竞态
updated: 2026-12-30
-->

- 状态：已完成（P0–P5 全部验收）
- 关联：[DSG085](../design/DSG085-组合式上下文压缩管线与分层防御设计.md) · [DSG084](../../proposed/design/DSG084-AI主动斜杠命令与MapReduce上下文折叠设计.md) · [ADR 0053](../adr/context_prompt/0053-context-compaction-layered-mechanism.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md)

## 1. 范围与批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P0 零件化 | 公共模型、请求/持久化管线引擎、三个算子、计划目录、提案解析/策略；不动生产行为 | 零件单测 23/23；既有测试不回归 | 已完成（`dd79c532a`） |
| P1 组装接线 | 请求管线接入 `ChatContextManager`；规范历史入口；`ComposableCompactionService` 接入自动/手动压缩；`/compaction status` 展示链；`Verify-AiSlashMapWiring.py` 同步新接线 | 组合单测 + 既有 `/compaction` 测试 + `mode-claude`/`mode-map`/`mode-handoff` 探针通过；生产日志出现 `[COMPACT-PLAN]` | 已完成（`a5661382d`） |
| P2 纵深防御 | 保护钉恢复、请求不变量、持久化快照回滚、切窗凭据校验、`Changed` 以真实内容差异为准、Trace/失败原因 | 防御反事实单测全绿（零件 26/26） | 已完成（`4c4ecfb4e`） |
| P3 AI 提案 | `/compact` JSON 提案解析接入、`instructions` 信封兼容；策略建议不越权；诊断 `[COMPACT-PLAN]` | 提案单测与手动压缩集成测试通过（零件 27/27；组合压缩相关 32/32） | 已完成（`e6eb18e8e`） |
| P4 验收回填 | 定向构建/测试、静态门禁、11 臂探针、文档迁 implemented 与证据回填 | 所有验收命令通过并回填 §3 | 已完成（`2a33f3e67`） |
| P5 收尾与主干合流 | rebase `main` 后避让 `TASK387` 重编号为 `TASK388`；提案指引接入 MapReduce map/reduce 与 Handoff 提示词；`FileContextMapIndexStore` 支持显式 `baseDirectory` 消除全局 `AppDataConstants` 测试竞态 | 全量 `Brain.Context.Tests` 连续 3 次 1104/1104；定向构建 0 警告；rebase 后 11 臂探针全绿 | 已完成（本条提交） |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 公共描述 / 计划 / 提案零件（`CompactionModels.cs` / `CompactionProposal.cs`） | 管线、算子、`/compaction`、`/compact` | 是 | 是（`ComposableCompactionPipelineTests`：预设链、解析/裁剪/策略边界、自定义组合） |
| 请求级管线 + `MicrocompactStage` | `ChatContextManager.AssembleMessages` | 是 | 是（`CompactionModeTests` 三策略请求微压缩 + 规范历史保留原文；`mode-claude` 探针 6/6） |
| 持久化管线 + MapReduce/Handoff 算子 + `ComposableCompactionService` | `SessionController` 自动压缩、`CompactCommand` 手动压缩 | 是 | 是（`CompactCommandComposableTests` 5/5；`mode-map` 17/17、`mode-handoff` 11/11；`[COMPACT-PLAN]` 日志） |
| 规范历史入口 `GetCanonicalMessageListAsync` | 持久化压缩调用方 | 是 | 是（单元测试断言三种策略规范历史保留原始工具结果；探针 map 读回原始口令） |
| 结构不变量 / 保护钉 / 状态回滚 / 切窗凭据校验 | 两条管线 | 是 | 是（反事实单测：锚点恢复 vs 无锚点清理、异常整体回滚、切窗无凭据失败、自报 Applied 内容不变时 Changed=false） |
| 结构化提案解析与策略边界 | `CompactCommand` → `ComposableCompactionService` → MapReduce/Handoff 提示词 | 是 | 是（JSON 提案透传、策略冲突告警不改计划、非切窗回落摘要指令拼接、非法提案拒绝不执行；MapReduce chunk/reduce 与 Handoff 交接文档提示词均带提案指引） |
| `/compaction status` 管线展示 + `[COMPACT-PLAN]` 诊断 | 用户/运维可观测 | 是 | 是（`CompactionCommandTests` 14/14；探针运行日志含 `plan=map-reduce ... stages=chunk-map-reduce:Applied`、`plan=handoff ... stages=handoff:Applied`） |
| 接线门禁与服务装配 | `Verify-AiSlashMapWiring.py`、`resources/composition/services/context.yaml` | 是 | 是（门禁 `[OK]`；`Verify-PartCatalog.py` services=958；`Verify-ServiceClassification.py` 基线已抬到 1108） |

## 3. 验收证据

- 提交：P0 `dd79c532a`、P1 `a5661382d`、P2 `4c4ecfb4e`、P3 `e6eb18e8e`、P4 `2a33f3e67`，以及 rebase `main` 后的 `TASK388` 重编号与 P5 收尾提交。
- 单测：
  - `dotnet test modules\cognition\brain_context_tests\Brain.Context.Tests.csproj -c Debug --no-build`：1104/1104 通过（连续 3 次全绿；含组合压缩零件 28/28、`CompactionModeTests` 11/11、MapReduce/Handoff 提案指引测试）。
  - `dotnet test modules\composition\composition_tests\Composition.Tests.csproj -c Debug --filter "FullyQualifiedName~Compaction|FullyQualifiedName~CompactCommand"`：32/32 通过（含 `CompactCommandComposableTests` 5/5、`CompactionCommandTests` 14/14）。
- 构建：rebase `main` 后定向 `dotnet build modules\apps\cli\JoinCode.csproj -c Debug --no-restore` 0 警告 / 0 错误；此前 Fast 构建同样 0 警告 / 0 错误。
- 静态门禁：`Verify-PartCatalog.py`、`Verify-NodeConsistency.py`、`Verify-ServiceClassification.py`、`Verify-AiSlashMapWiring.py`、`Verify-SlashCommandPolicies.py`（98 命令/105 参数）、`Verify-FeatureFlagCatalog.py`（99 开关/1215 参数）、`Verify-JccaRegulation.py`、`Verify-LineEndings.py`、`Verify-NoLockPrimitives.py`、`Verify-NullForgivingBudget.py`、`Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Check-TaskDocStatus.py` 全部通过。
- 真机探针（同一 `jcc.exe`，默认 `--stage p3`）：rebase `main` 且重新构建后 11 臂全部 `pass=true` —— `legacy` 7、`ai-shadow` 7、`ai-on` 9、`map-off` 5、`map-shadow` 8、`map-on` 17、`map-ai` 17、`map-ablation` 15、`mode-claude` 6、`mode-map` 17、`mode-handoff` 11 项检查通过。证据位于 `.xxx/ai-ctx-map/<arm>/summary.json`（本地产物，不入库）。
- 生产接线实证：`.xxx/ai-ctx-map/mode-map/run.log` 含 `[COMPACT-PLAN] plan=map-reduce trigger=Manual switched=True ... stages=chunk-map-reduce:Applied`；`mode-handoff/run.log` 含 `[COMPACT-PLAN] plan=handoff trigger=Auto switched=True ... stages=handoff:Applied`。

## 4. 未验证路径及原因

- 真实大模型每臂 ≥30 长任务 AB 实验：本机模型凭据上游 401，未执行；本任务以组件/集成单测 + 本地 mock 真机探针验收，不产出采纳结论。
- 保护钉的持久化逐字强校验未实现：`Preserve` 字符串锚点在请求级微压缩机械恢复，并通过提案指引附加到 MapReduce map/reduce、Handoff 交接文档与 legacy 摘要提示词；MapReduce/Handoff 的原文保留依赖既有 map 节点/档案与指针，不在摘要文本上做逐字强校验（见 DSG085 §4）。
