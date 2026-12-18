# TASK305 — 压缩标记与闹钟泵送

- 状态：implemented（2026-12-18）
- 上游：[ADR 0222](../adr/architecture/0222-compression-alarm-marker-and-pump.md)、[ADR 0217](../adr/architecture/0217-react-loop-perception-state.md)

## 1. 范围

| 做 | 不做 | 理由 |
|---|---|---|
| `PerceptionEvent.Marker` 与稳定 `jcc-alarm:` 标记 | 新建独立闹钟定时器 | 复用 `PerceptionSession` 间隔泵送 |
| 上下文标记探针抑制重复泵送 | 解析完整压缩摘要结构化字段 | 标记字符串足够，避免协议扩张 |
| 压缩模板第 13 项“其他” | 改压缩算法 | 提示词记录条件/细节即可 |
| 标记缺失后按既有间隔重泵 | 高频轮询 | 用 `ReNotifyActiveMs` |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `PerceptionEvent.Marker` + `MarkerToken` | `PerceptionSession.Consume` | ✅ | ✅ `PerceptionSessionTests` 7 通过 |
| 压缩摘要标记探针 | `QueryEngine.CreatePerceptionSession` | ✅ | ✅ 编译 + 标记单测 |
| 标记存在跳过重复渲染 | `ShouldRenderEvent` | ✅ | ✅ `Consume_EventMarkerPreserved...` |
| 压缩模板第 13 项“其他”与 `jcc-alarm` | `compact.yml` | ✅ | ✅ `Verify-PromptYamlConsistency.py` |
| 标记缺失按间隔重泵 | `ReNotifyActiveMs` | ✅ | ✅ 既有感知间隔测试 + 单测 |

## 3. 改动文件

```
modules/abstractions/abstractions_primitives_interfaces/src/perception/PerceptionModels.cs
modules/cognition/brain_query/query2/token_budget/perception/core/PerceptionSession.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs
modules/cognition/brain_other_tests/query/perception/PerceptionSessionTests.cs
resources/prompts/templates/memory/compact.yml
```

## 4. 验收记录

- `Build-AllDomains.ps1 -Changed -LastCommit`：239 个项目通过，用时 02:02.91。
- `PerceptionSessionTests`：7 通过；新增“标记存在不泵送”“标记缺失带标记渲染”两条。
- `Verify-PromptYamlConsistency.py`：88 个 yml 通过。
- 真实 LLM 多轮压缩：本轮无有效供应商凭据，仅模拟/单测；不拿模拟冒充真实压缩验收。