# TASK154 — 切换供应商时端点按用户配置解析（任务单，未实施）

> 由 [TASK151](TASK151-供应商切换运行期生效.md) §8.1 派生。TASK151 让协议/认证/定义在运行期跟随，
> 并把「实际生效端点」变成了可见的输出；但**端点值本身**仍然只认定义默认值，
> 用户在 `settings.json` 里配的自建网关端点在切换时会被清空。

## 1. 现象

用户在 `~/.jcc/settings.json` 里给供应商配了非官方端点（企业网关、区域代理、本地 mock）：

```json
{
  "vendor": {
    "anthropic": { "protocol": "anthropic", "endpoint": "https://llm-gw.corp/anthropic", ... }
  }
}
```

启动后用这个端点发请求，一切正常。执行 `/vendor anthropic` 之后：

- `ProviderSwitchService.ApplyEndpoint` 用的是 `definition.DefaultEndpoint`；
- 而 `AnthropicCompatibleProviderDefinition.DefaultEndpoint`（以及 OpenAI 的）都是 `null`；
- 于是 `config.Provider.Endpoint = null` → 请求退回协议内置的官方地址。

用户看到的现象是「切换后连不上了 / 走了外网」，而 `/vendor` 明明回了「已切换」。

## 2. 为什么现在不做（而不是忘了）

端点来源不止一处，优先级也不是显然的：

| 来源 | 现状 | 切换时应该怎样 |
|------|------|----------------|
| `JCC_ENDPOINT` 环境变量 | 已实现：钉住不覆盖 | 保持不变（企业网关/探针的显式覆盖） |
| `settings.json` 的 `vendor.<name>.endpoint` | **丢** | 跟随目标供应商的配置 |
| `definition.DefaultEndpoint` | 当前唯一来源（多数为 null） | 配置缺失时的兜底 |
| 协议内置默认地址 | 端点 null 时由 QueryService 决定 | 最终兜底 |

要做对，得让切换服务能问「目标供应商在配置里配的是哪个端点」。目前没有这个查询面：
`IProviderDefinitionRegistry` 只提供定义，不提供用户配置；`SettingsJson.Vendor` 只在加载期存在。

## 3. 方案

1. 新增配置层窄契约 `IProviderEndpointSource`：
   ```csharp
   public interface IProviderEndpointSource {
       bool TryGetEndpoint(string vendor, out string endpoint);
   }
   ```
2. 装配层实现读 `SettingsJson.Vendor`（与 `ProviderDefinitionRegistry` 同一份数据源，避免两套解析）；
3. `ProviderSwitchService.ApplyEndpoint` 改成四级优先：`JCC_ENDPOINT` > 配置端点 > 定义默认 > 协议内置；
4. 需要一次 ADR 补充说明：**端点属于「用户意图」，定义默认值只是兜底** —— 与 TASK151 把
   `Endpoint` 改成可原地写是同一件事的两半。

## 4. 验收方式

| # | 判据 | 方法 |
|---|------|------|
| 1 | 配置端点跟随 | 两个 mock 服务端 + 隔离配置目录，两边各配一个端点；切换后请求打到新配置的端点 |
| 2 | 配置缺失时用定义默认 | 目标供应商在配置里没有 endpoint → 落到 `definition.DefaultEndpoint` |
| 3 | 环境变量仍然最高优先 | `JCC_ENDPOINT` 设置时切换不覆盖（回归 TASK151 的既有判据） |
| 4 | 端点为空时行为不变 | 两边都没有端点 → 仍为 null，走协议内置地址 |

## 5. 与 TASK151 的关系

TASK151 §8.1 已经把「实际生效端点」放进 `/vendor` 的输出，并给出「被环境变量钉住」的说明。
那是最小诚实行为：用户至少知道请求会发去哪。本任务单修的是**值本身**。
