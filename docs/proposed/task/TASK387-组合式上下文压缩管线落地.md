# TASK387 — 组合式上下文压缩管线落地

> 根因：三种压缩策略互斥整包实现，请求级微压缩与持久化折叠无法组合、无法共用回退与保护机制。
> 触发条件：落地 DSG085 的组合式压缩零件、预设组装、分层防御与结构化 AI 提案时适用。
> 有效期：2027-12-30（到期复审；条件变化即重估）

<!-- TASK-STATUS
status: in_progress
evidence: 设计文档与分阶段验收已建立；待 P0–P4 实现与回填
updated: 2026-12-30
-->

- 状态：实施中（P0–P4 待执行，按阶段提交并回填证据）
- 关联：[DSG085](../design/DSG085-组合式上下文压缩管线与分层防御设计.md) · [DSG084](../design/DSG084-AI主动斜杠命令与MapReduce上下文折叠设计.md) · [ADR 0053](../../implemented/adr/context_prompt/0053-context-compaction-layered-mechanism.md) · [ADR 0243](../../implemented/adr/architecture/0243-governance-elasticity-and-binary-verification.md)

## 1. 范围与批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P0 零件化 | 公共模型、请求/持久化管线引擎、三个算子、计划目录、提案解析/策略；不动生产行为 | 零件单测全绿；既有测试不回归 | 待执行 |
| P1 组装接线 | 请求管线接入 `ChatContextManager`；规范历史入口；`ComposableCompactionService` 接入自动/手动压缩；`/compaction status` 展示链 | 组合单测 + 既有 `/compaction` 测试 + `mode-claude`/`mode-map`/`mode-handoff` 探针通过 | 待执行 |
| P2 纵深防御 | 保护钉恢复、请求不变量、持久化快照回滚、切窗凭据校验、Trace/失败原因 | 防御反事实单测全绿 | 待执行 |
| P3 AI 提案 | `/compact` JSON 提案解析接入；策略建议不越权；诊断 `[COMPACT-PLAN]` | 提案单测与手动压缩集成测试通过 | 待执行 |
| P4 验收回填 | 快速构建、静态门禁、探针、文档证据与提交号 | 所有验收命令通过并回填 §3 | 待执行 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 公共描述 / 计划 / 提案零件 | 管线、算子、`/compaction`、`/compact` | 否 | 否 |
| 请求级管线 + `MicrocompactStage` | `ChatContextManager.AssembleMessages` | 否 | 否 |
| 持久化管线 + MapReduce/Handoff 算子 + `ComposableCompactionService` | `SessionController` 自动压缩、`CompactCommand` 手动压缩 | 否 | 否 |
| 规范历史入口 `GetCanonicalMessageListAsync` | 持久化压缩调用方 | 否 | 否 |
| 结构不变量 / 保护钉 / 状态回滚 / 切窗凭据校验 | 两条管线 | 否 | 否 |
| 结构化提案解析与策略边界 | `CompactCommand` → `ComposableCompactionService` | 否 | 否 |
| `/compaction status` 管线展示 + `[COMPACT-PLAN]` 诊断 | 用户/运维可观测 | 否 | 否 |

## 3. 验收证据

- 待 P0–P4 执行后回填：提交号、单测命令与通过数、构建结果、门禁输出、探针各臂 `summary.json` 结果。

## 4. 未验证路径及原因

- 真实大模型每臂 ≥30 长任务 AB 实验：本机模型凭据上游 401，未执行；本任务以组件/集成单测 + 本地 mock 真机探针验收。
