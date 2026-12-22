# 0222. 压缩标记与间隔泵送闹钟

> 根因：入口：感知事件进入 PerceptionSession.Consume。出口：标记仍在 → 静默；标记被遗忘 → 间隔重复泵入。提醒文本本身可以被压缩遗忘，标记就是“条件还在”的凭据。
> 触发条件：涉及「压缩标记与间隔泵送闹钟」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-18 实现，TASK305）
- 日期：2026-12-18
- 上游：[ADR 0217](0217-react-loop-perception-state.md)（感知间隔泵送）、[ADR 0220](../../component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)、[ADR 0221](0221-all-background-admission-and-bounded-wait-hook.md)
- 影响面：`PerceptionEvent`、`PerceptionSession`、`QueryEngine.CreatePerceptionSession`、`resources/prompts/templates/memory/compact.yml`

## 1. 行为流程图

```mermaid
flowchart TD
    A["感知事件：需要后续提醒的条件"] --> B["渲染事件，附稳定标记 <!-- jcc-alarm:id -->"]
    B --> C["AI 看到事件，可在压缩摘要第 13 项保留标记"]
    C --> D["压缩后 ChatHistory 是否仍有 jcc-alarm:id ?"]
    D -->|有| E["markerPresent=true：不再泵送，省 token"]
    D -->|无| F["按 ReNotifyActiveMs 间隔重新泵出"]
    E --> G["条件仍在上下文中"]
    F --> B
```

**入口**：感知事件进入 `PerceptionSession.Consume`。
**出口**：标记仍在 → 静默；标记被遗忘 → 间隔重复泵入。提醒文本本身可以被压缩遗忘，标记就是“条件还在”的凭据。

## 2. 决策

1. **标记是稳定 ID，不是完整提醒文本**
   - `PerceptionEvent.Marker` 可选；未提供时使用稳定 `EventId`。
   - 渲染格式为 `<!-- jcc-alarm:<id> -->`，放在事件行尾。
2. **探针只读上下文，不另建定时器**
   - `PerceptionSession` 接收 `Func<string,bool> markerPresent`；
   - `QueryEngine` 用当前 `ChatHistory` 扫描 `jcc-alarm:<id>`；
   - 仍在 → `ShouldRenderEvent` 返回 false；被压缩掉 → 按既有 `PerceptionSession.ReNotifyActiveMs` 重新提示。
3. **压缩摘要增加第 13 项“其他”**
   - 记录未决条件、细节、需要跨压缩保留的 `jcc-alarm:<id>`；
   - 明确“提醒文本可遗忘，标记与条件必须保留”。
4. **不新增第二个泵送循环**
   - 复用 `PerceptionSession` 的 `_eventRenderedAt` / `ReNotifyInterval` / 有界收集；
   - 不引入独立后台定时器（避免重复泵送与生命周期竞态）。

## 3. 开关与配置

| 配置 | 默认 | 作用 |
|---|---|---|
| `JCC_PERCEPTION` | `true` | 感知会话总开关；关闭后不注入任何泵送 |
| `PerceptionSession.ReNotifyActiveMs` | 既有默认 | 标记缺失后的重新泵送间隔 |
| `PerceptionSession.SourceTimeoutMs` / `TotalBudgetMs` | 既有默认 | 泵送源有界收集预算 |
| `compact` 第 13 项 | 提示词固定 | 要求压缩保留 `Other` 条件与 `jcc-alarm` 标记 |

## 4. 评审

| 项 | 答案 |
|---|---|
| 起点 | 感知事件首次渲染 |
| 终点 | 标记存在 → 静默；标记消失 → 间隔重泵；条件完成 → 事件源不再产生 |
| 回退 | 关闭 `JCC_PERCEPTION` 即回退旧版无标记感知 |
| 中断 | 查询取消时感知收集取消，不写入历史 |
| 恢复 | 标记在压缩摘要第 13 项中恢复，下一轮探针命中 |
| 触发入口 | 唯一：`PerceptionSession.Consume` 的 `ShouldRenderEvent` |

## 5. 验收

- `PerceptionSessionTests`：标记存在时不渲染；标记缺失时渲染并带 `jcc-alarm:`。
- `Verify-PromptYamlConsistency.py`：压缩模板第 13 项与 `jcc-alarm` 文本通过。
- 真实 LLM 压缩行为：本轮无真实凭据，仅做模拟/单测；真实多轮压缩验收留待有凭据时。
