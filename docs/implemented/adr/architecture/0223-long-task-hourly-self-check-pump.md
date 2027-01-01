# 0223. 长任务每小时目标复核与停手闸泵送

> 根因：入口：一次查询会话开始。出口：每小时最多一条目标复核提示；压缩上下文仍保留标记则静默；标记被压缩掉则下一小时重新泵入。
> 触发条件：涉及「长任务每小时目标复核/停手闸泵送」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-18 实现，TASK307；2026-12-31 修订，TASK400）
- 日期：2026-12-18
- 上游：[ADR 0217](0217-react-loop-perception-state.md)（感知间隔泵送）、[ADR 0221](0221-all-background-admission-and-bounded-wait-hook.md)、[ADR 0222](0222-compression-alarm-marker-and-pump.md)
- 影响面：`PerceptionSession`、`LongTaskPumpSource`、`PerceptionRuntimeFactory.LongTaskPumpProvider`、`QueryEngine.CreatePerceptionSession`、槽位 `long_task_pump` 的片段（`resources/prompts/fragments/`，[ADR 0270](../context_prompt/0270-prompt-slot-fragment-assembly.md)）、`goal_driven.yml`、`proactive.yml`、功能开关与参数目录

## 1. 行为流程图

```mermaid
flowchart TD
    A["查询会话开始"] --> B{"主代理作用域？"}
    B -->|"否（子代理）"| X["不创建 LongTaskPumpSource"]
    B -->|"是（默认）"| C["LongTaskPumpSource 记录起点"]
    C --> D{"活跃时长 >= 1 小时 ?"}
    D -->|否| E["本轮零注入"]
    D -->|是| F["产生 MustNotify 事件，带 jcc-alarm:long-task-pump"]
    F --> G{"压缩上下文保留标记 ?"}
    G -->|是| H["不再重复泵送"]
    G -->|否| I["注入 long_task_pump 目标复核提示"]
    I --> J{"偏航 / 无进展 / 未授权高风险操作？"}
    J -->|是| K["立即停手：停止工具调用，如实汇报并等待用户指示"]
    J -->|否| L["简述进度与下一步，继续"]
    K --> C
    L --> C
```

**入口**：一次查询会话开始（仅主代理）。
**出口**：每小时最多一条目标复核提示；压缩上下文仍保留标记则静默；标记被压缩掉则下一小时重新泵入。

## 2. 决策

1. 复用 `PerceptionSession`，不新增独立定时器。
2. 长任务泵仅主代理接收；子代理由父代理任务约束，默认不创建 `LongTaskPumpSource`（`JCC_LONG_TASK_PUMP_MAIN_ONLY=true`）；关闭该子开关恢复子代理也接收（消融/回退）。
3. 由 `LongTaskPumpSource` 维护下一次泵送时间；跨过多个小时也只发一条当前状态提醒。
4. 事件带稳定标记 `jcc-alarm:long-task-pump`，复用 ADR 0222 的压缩标记探针。
5. 提示词正文唯一来源为槽位 `long_task_pump` 自动装配的片段（`RenderSlot`，参数 `elapsed`；[ADR 0270](../context_prompt/0270-prompt-slot-fragment-assembly.md)）：要求先对照最初目标与可验证进展；发现偏航、连续多轮无实质进展或正被引向未授权/攻击性/破坏性/高风险操作时立即停手汇报，仍在正轨则简述进度继续；无进展时先按共享片段 `problem_bisection` 做难题拆解再决定停手或继续。
6. 常驻兜底：`goal_driven.yml` 与 `proactive.yml` 写明「偏离已确认目标 / 连续无实质进展 / 未授权高风险操作 → 立即停手汇报」，不依赖小时泵才触发。
7. 间隔可配置，默认 1 小时；关闭 `JCC_LONG_TASK_PUMP` 即回退到无目标复核泵送。

## 3. 开关与配置

| 开关 / 配置 | 默认 | 作用 |
|---|---|---|
| `JCC_LONG_TASK_PUMP`（`JccFeatureFlag.LongTaskPump`） | `true` | 长任务目标复核与停手闸泵送总开关 |
| `JCC_LONG_TASK_PUMP_MAIN_ONLY`（`JccFeatureFlag.LongTaskPumpMainOnly`，父级 `LongTaskPump`） | `true` | 仅主代理接收；关闭时子代理也接收 |
| `PerceptionSession.LongTaskPumpIntervalMs` | `3600000` | 泵送间隔（毫秒） |
| `JCC_PERCEPTION` | `true` | 感知会话总开关；关闭后所有感知泵送停止 |
| `PerceptionSession.ReNotifyActiveMs` | `120000` | 其他 MustNotify 事件的重复提示间隔 |

## 4. 评审

| 项 | 答案 |
|---|---|
| 起点 | 主代理查询会话创建 `PerceptionSession` 时加入 `LongTaskPumpSource` |
| 终点 | 会话结束；或开关关闭 |
| 回退 | `JCC_LONG_TASK_PUMP=false`；仅回退主代理收窄用 `JCC_LONG_TASK_PUMP_MAIN_ONLY=false` |
| 中断 | 查询取消时感知收集取消，不写历史 |
| 恢复 | 压缩摘要保留 `jcc-alarm:long-task-pump` 时静默；丢失后下一小时重新泵入 |
| 触发入口 | 唯一：`LongTaskPumpSource.CollectAsync`；创建入口唯一：`LongTaskPumpProvider.CreateAsync` |

## 5. 验收

- `LongTaskPumpSourceTests`：未到 1 小时不产生事件；跨过 1 小时产生目标复核停手提示；跨多个小时只产生一条当前提醒。
- `LongTaskPumpProviderTests`：子代理默认不创建源；主代理创建；子开关关闭时子代理恢复创建。
- `PerceptionSessionTests`：标记存在时抑制重复泵送；标记缺失时带标记渲染。
- `GoalDrivenSectionTests`、`KeywordSectionMapperTests`、`UserPromptKeywordAnalyzerTests`、`SystemPromptSectionSnapshotTests`：常驻停手条款、获取循环与性能证据提示词契约。
- `Verify-FeatureFlagCatalog` / `Verify-PromptYamlConsistency` / `Verify-DocMetadata` / `Sync-CatalogDocs --check` 通过。
- 真实 LLM 多轮：本轮无有效供应商凭据，仅做模拟/单测与启动诊断二值核对；有凭据时再验收真实长任务 1 小时泵送。
