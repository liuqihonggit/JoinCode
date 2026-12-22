# 0223. 长任务每小时自检泵送

> 根因：入口：一次查询会话开始。出口：每小时最多一条自检提示；压缩上下文仍保留标记则静默；标记被压缩掉则下一小时重新泵入。
> 触发条件：涉及「长任务每小时自检泵送」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-18 实现，TASK307）
- 日期：2026-12-18
- 上游：[ADR 0217](0217-react-loop-perception-state.md)（感知间隔泵送）、[ADR 0221](0221-all-background-admission-and-bounded-wait-hook.md)、[ADR 0222](0222-compression-alarm-marker-and-pump.md)
- 影响面：`PerceptionSession`、`LongTaskPumpSource`、`QueryEngine.CreatePerceptionSession`、功能开关与参数目录

## 1. 行为流程图

```mermaid
flowchart TD
    A["查询会话开始"] --> B["LongTaskPumpSource 记录起点"]
    B --> C["PerceptionSession 每轮收集"]
    C --> D{"活跃时长 >= 1 小时 ?"}
    D -->|否| E["本轮零注入"]
    D -->|是| F["产生 MustNotify 事件，带 jcc-alarm:long-task-pump"]
    F --> G{"压缩上下文保留标记 ?"}
    G -->|是| H["不再重复泵送"]
    G -->|否| I["注入长任务自检提示"]
    I --> J["AI 诚实汇报进度、检查偏差、写记忆、回溯历史"]
    J --> C
```

**入口**：一次查询会话开始。
**出口**：每小时最多一条自检提示；压缩上下文仍保留标记则静默；标记被压缩掉则下一小时重新泵入。

## 2. 决策

1. 复用 `PerceptionSession`，不新增独立定时器。
2. 由 `LongTaskPumpSource` 维护下一次泵送时间；跨过多个小时也只发一条当前状态提醒。
3. 事件带稳定标记 `jcc-alarm:long-task-pump`，复用 ADR 0222 的压缩标记探针。
4. 提示内容固定要求：诚实汇报进度/偏差、细节写入记忆、必要时回溯一次历史。
5. 间隔可配置，默认 1 小时；关闭 `JCC_LONG_TASK_PUMP` 即回退到无自检泵送。

## 3. 开关与配置

| 开关 / 配置 | 默认 | 作用 |
|---|---|---|
| `JCC_LONG_TASK_PUMP`（`JccFeatureFlag.LongTaskPump`） | `true` | 长任务每小时自检泵送总开关 |
| `PerceptionSession.LongTaskPumpIntervalMs` | `3600000` | 自检泵送间隔（毫秒） |
| `JCC_PERCEPTION` | `true` | 感知会话总开关；关闭后所有感知泵送停止 |
| `PerceptionSession.ReNotifyActiveMs` | `120000` | 其他 MustNotify 事件的重复提示间隔 |

## 4. 评审

| 项 | 答案 |
|---|---|
| 起点 | 查询会话创建 `PerceptionSession` 时加入 `LongTaskPumpSource` |
| 终点 | 会话结束；或开关关闭 |
| 回退 | `JCC_LONG_TASK_PUMP=false` |
| 中断 | 查询取消时感知收集取消，不写历史 |
| 恢复 | 压缩摘要保留 `jcc-alarm:long-task-pump` 时静默；丢失后下一小时重新泵入 |
| 触发入口 | 唯一：`LongTaskPumpSource.CollectAsync` |

## 5. 验收

- `LongTaskPumpSourceTests`：未到 1 小时不产生事件；跨过 1 小时产生自检；跨多个小时只产生一条当前提醒。
- `PerceptionSessionTests`：标记存在时抑制重复泵送；标记缺失时带标记渲染。
- `Verify-FeatureFlagCatalog` / `Verify-EnvCatalog` / `Verify-PromptYamlConsistency` 通过。
- 真实 LLM 多轮：本轮无有效供应商凭据，仅做模拟/单测；有凭据时再验收真实长任务 1 小时泵送。
