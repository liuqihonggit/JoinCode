# 0215 — 状态机必须声明回退、取消与恢复（禁止单向死链）

- 状态：proposed（DeletionJob 已落地 Backtrack/Cancel/Expired；Resume 持久化未实现）
- 日期：2026-12-16
- 决策者：用户（2026-12-16：「任何状态机都要有回退和退出策略，避免控制 AI 的行为死板，尤其是 ToT 也有相关设计，宁可回头和中断继续，也不要错误扩大造成污染」）+ AI
- 关联：[ADR 0214](../security_concurrency/0214-deletion-supervisor-ai-review.md)（删除主管）、TASK257（删除作业状态机）

## 1. 规矩

任何会驱动 AI 行为的状态机，必须显式声明三类边，并在测试中覆盖：

| 边 | 语义 | 要求 |
|----|------|------|
| **Backtrack（回退）** | 从中间态退回观察态（如 Preview），保留已获得的事实 | 至少一条；回退不得产生副作用 |
| **Cancel（退出）** | 任何非终态都能被中断，中断后不得扩大副作用 | 必须有；取消原因写入审计 |
| **Resume（恢复）** | 中断/回退后可从中断点继续，而不是从头重来导致重复执行 | 关键长流程必须有 |

禁止：

- 只有单向链（A→B→C→终态）且中间态无法退回。
- 把"拒绝"当作唯一出口；拒绝必须是可修正的（改参数/重看事实后重试）。
- 取消时仍在后台推进已排队的副作用。

## 2. 为什么

- AI 的执行路径不是线性的：ToT/自我修正要求"回头看一眼再继续"。
- 单向链会把 AI 钉死在一条路上：一旦参数被截断或事实变化，只能失败重来，容易用更激进的参数重试，扩大污染。
- 中断必须可恢复，否则长任务的成本被重复支付。

## 3. `DeletionJob` 落地

```
Draft → Evaluated → Preview
                  → AwaitingApproval ─┐
                  → AwaitingSelfConfirm ─┴→ Approved → Executing → Verified/Partial/Failed
                  → Rejected
执行前非终态 → Cancelled；AwaitingApproval → Expired（授权超时）
AwaitingApproval / AwaitingSelfConfirm / Rejected → Preview（Backtrack）
```

- `MarkBackToPreview(reason)`：回到只读观察态，允许重新看事实后重试；已用于指纹不一致与主管 `needPreview`。
- `MarkCancelled(reason)`：执行前非终态可取消；取消后不得再进入 Executing。`Executing` 不可取消，只能走 `Partial/Failed` 并报告残留（原子删除无法安全中断）。
- `MarkExpired(reason)`：授权 ticket 超时终态；`Expired` 与 `Cancelled/Verified/Partial/Failed` 一样禁止再次取消。
- 已执行（Executing）后不提供回退到 Preview：副作用已发生，只能走 Partial/Failed 并报告残留。
- `Resume`：当前未做持久化作业，下一次工具调用会新建 `DeletionJob`；长任务恢复仍待 TASK257 阶段三。

## 4. 验收

- 单测覆盖：Backtrack 后能重新批准并执行；Cancel 后不能再执行；Expired 不能再取消；非法回退（Executing→Preview）抛错。
- 文档：新状态机设计必须附本节的三类边表格，缺失不通过评审。