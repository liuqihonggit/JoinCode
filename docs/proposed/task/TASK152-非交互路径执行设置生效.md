# TASK152 — 非交互路径的执行设置：`/fast` 与 effort 真正到达请求
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 由 [TASK150](TASK150-运行时换模型与set_model接入.md) §6.2 / §6.3 派生。
> 状态：已实施（2026-11-28），真机 4/4 PASS。

## 1. 现象

`-p --input-format stream-json`（SDK / 非交互）路径下执行 `/fast on`：

- 命令回「快速模式: 已启用」；
- `WorkflowConfig.FastMode` 也确实写了（TASK150 修好了「只改拷贝」）；
- 但下一轮请求体里的 `model` **没变** —— 开关到不了请求。

TASK150 当时只做到「记录为独立缺口」：临时打点显示 `ChatOptionsFactory.Create` 与
`ExecutionSettingsProvider.FastMode` 在这条路径上一次都没触发。

## 2. 根因（这次定位到了）

| 事实 | 位置 | 含义 |
|------|------|------|
| 聊天路径的执行设置由 `ChatOptionsFactory` 产出，经 `QueryLoopMiddleware` 写进 `QueryOptions.ExecutionOverrides` | `QueryLoopMiddleware.cs:173` | 交互路径（TUI/REPL 经 `ChatService`）靠这条链 |
| `QueryEngine` 只认 `context.Options?.ExecutionOverrides` | `QueryEngine.cs` `ExecuteIterationInternalAsync` | 没有别人塞，它就只用 `QueryConfig` 的默认值 |
| `PreChatMiddleware`（`ChatOptionsFactory` 的唯一调用方）在**生产装配里查不到注册**，只有测试里被 mock 过 | `grep PreChatMiddleware modules/` | 非交互路径连这条链都没走 |
| 请求侧最后一步 `settings.FastMode && FastModelId` → 换模型名 | `OpenAIQueryService.cs:275` / `AnthropicQueryService.cs:71` / `ResponsesQueryService.cs:293` | 执行设置是唯一入口，没它就没有快速模式 |

结论：不是 fast mode 的实现坏了，而是**非交互路径从没有人把执行设置递给查询引擎**。

## 3. 修法

`QueryEngine` 在合并聊天侧覆盖之后、应用每轮显式覆盖之前，补一道
`MergeProviderExecutionSettings`：

1. 从 `_serviceProvider` 懒解析 `IExecutionSettingsProvider`（独立宿主解析不到时原样返回，行为不变）；
2. `FastMode && FastModelId` 非空 → 用 `CloneExecutionSettings(modelId:)` 写进 `ExtensionData["model"]`
   并置 `FastMode`；只有开关没有模型时不动（换不出模型名就别假装开了）；
3. `effort` 仅在当前仍为 null 且提供者不是 `Auto` 时补位 —— 每轮显式指定的 effort 优先级更高。

`IExecutionSettingsProvider.FastMode` 读的是 `WorkflowConfig.FastMode`，`FastModelId` 按
**当前** `Provider.Vendor` 从注册表解析，所以它自动跟随 TASK150 的原地写回与 TASK151 的供应商切换。

## 4. 验收

```bash
python non_deliverables_tools/scripts/task150_set_model_probe.py --scenario fast
```

判据：主模型与快速模型不同的前提下（`--model gpt-4o`，快速模型 `gpt-4o-mini`），
`/fast on` 之后那一轮请求必须变成快速模型，`/fast off` 之后回到主模型。

实测：

```
[probe] 服务端观测到的请求模型序列：['gpt-4o', 'gpt-4o-mini', 'gpt-4o']
  PASS  第一轮用启动模型  (models[0]=gpt-4o)
  PASS  /fast on 之后请求模型换成快速模型（判决性：开关到得了请求）
  PASS  /fast off 之后回到主模型
  PASS  进程正常退出
```

（第一次跑判据是 FAIL：当时主模型与快速模型都是 `gpt-4o-mini`，序列
`['gpt-4o-mini','gpt-4o-mini','gpt-4o-mini']` —— 不是代码没修，是判据不可观测。
把主模型换成 `gpt-4o` 后才有区分度。）

单测：`QueryEngineExecutionSettingsTests` 7 条（开关+模型才生效 / 只有开关不动 / 显式 effort 优先 /
Auto 不注入 / 无提供者原样返回）。

## 5. 仍未闭合

- ~~effort 只有单测证据~~ → **2026-11-30 已取得进程级证据**。
  观测口径是 Anthropic 请求体的 `thinking.budget_tokens`：max = 64000、high = 32000
  （`ChatOptions.EffortToBudgetTokens`）。探针 `task151_vendor_switch_probe.py --scenario effort`
  的序列是 64000 → 32000，见 [TASK151](TASK151-供应商切换运行期生效.md) §7。
  <br>为什么不用 OpenAI 侧：`EffortToReasoningEffort(Max)` 本身映射成 `"high"`，
  max 与 high 在请求体上**不可区分**，所以 effort 降级的判据只能落在 Anthropic 的预算字段上。
- **`IExecutionSettingsProvider` 走服务定位（`_serviceProvider.GetService`）**：`QueryEngine`
  构造期注入会与 `ExecutionSettingsProvider → WorkflowConfig` 形成装配顺序约束；这里沿用该类
  已有的「管道延迟解析」先例。若要改成构造注入，需要先确认 DI 图里没有环。
