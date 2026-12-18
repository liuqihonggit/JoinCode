# TASK307 — 长任务每小时自检泵送

- 状态：implemented（2026-12-18）
- 上游：[ADR 0223](../adr/architecture/0223-long-task-hourly-self-check-pump.md)、[ADR 0222](../adr/architecture/0222-compression-alarm-marker-and-pump.md)

## 1. 范围

| 做 | 不做 | 理由 |
|---|---|---|
| 每小时长任务自检泵送 | 高频提醒 | 避免 token 噪声 |
| 稳定 `jcc-alarm:long-task-pump` 标记 | 独立定时器 | 复用 PerceptionSession |
| 跨多小时只发一条当前提醒 | 为每个小时补发历史提醒 | 只给当前状态，减少重复 |
| 提示诚实汇报/写记忆/回溯历史 | 自动修改任务目标 | 提醒不等于替 AI 决策 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `LongTaskPumpSource` | `QueryEngine.CreatePerceptionSession` | ✅ | ✅ 长任务自检 3 条用例 |
| 每小时间隔参数 | `PerceptionSession.LongTaskPumpIntervalMs` | ✅ | ✅ 参数目录门禁 |
| `JCC_LONG_TASK_PUMP` 开关 | 功能开关目录 | ✅ | ✅ 15 开关门禁 |
| 稳定标记与压缩探针 | `PerceptionSession.MarkerPresent` | ✅ | ✅ 标记存在/缺失用例 |

## 3. 改动文件

```
modules/cognition/brain_query/query2/token_budget/perception/sources/LongTaskPumpSource.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs
modules/cognition/brain_other_tests/query/perception/LongTaskPumpSourceTests.cs
modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs
resources/config/feature_flags/flags.yaml
resources/config/feature_flags/params-cognition.yaml
test/unit/abs.core.tests/feature_flags/FeatureFlagCatalogParametersTests.cs
```

## 4. 验收记录

- `Build-AllDomains.ps1 -Changed`：239 个项目通过，用时 02:07.89。
- `LongTaskPumpSourceTests`：3 通过。
- `Brain.Other.Tests`：715 通过（含 LongTaskPump / PerceptionSession）。
- `PerceptionSessionTests`：标记泵送相关用例通过。
- `FeatureFlagCatalogParametersTests`：15 开关通过。
- 真实 LLM 1 小时长任务：当前无有效供应商凭据，未验证；不拿单测冒充真实长期运行。