# TASK157 — 切换供应商时端点按用户配置解析
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 由 [TASK151](TASK151-供应商切换运行期生效.md) §8.1 派生。TASK151 让协议/认证/定义在运行期跟随，
> 并把「实际生效端点」变成了可见的输出；但**端点值本身**仍然只认定义默认值，
> 用户在 `settings.json` 里配的自建网关端点在切换时会被清空。
>
> **状态：已实施（2026-11-30）**，实现 + 单测 + 探针判决性证据齐全，回填见 §6。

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

## 2. 为什么当时没做（而不是忘了）

端点来源不止一处，优先级也不是显然的：

| 来源 | 当时现状 | 切换时应该怎样 |
|------|----------|----------------|
| `JCC_ENDPOINT` 环境变量 | 已实现：钉住不覆盖 | 保持不变（企业网关/探针的显式覆盖） |
| `settings.json` 的 `vendor.<name>.endpoint` | **丢** | 跟随目标供应商的配置 |
| `definition.DefaultEndpoint` | 当时唯一来源（多数为 null） | 配置缺失时的兜底 |
| 协议内置默认地址 | 端点 null 时由 QueryService 决定 | 最终兜底 |

要做对，得让切换服务能问「目标供应商在配置里配的是哪个端点」。当时没有这个查询面：
`IProviderDefinitionRegistry` 只提供定义，不提供用户配置；`SettingsJson.Vendor` 只在加载期存在。

## 3. 方案（已落地）

1. 新增配置层窄契约 `IProviderEndpointSource`：
   ```csharp
   public interface IProviderEndpointSource {
       bool TryGetEndpoint(string vendor, out string endpoint);
   }
   ```
2. 装配层实现 `SettingsEndpointSource` 读配置 —— 走 `SettingsLoader.LoadAllSourcesAsync`，
   与 `ConfigLoader` 启动时喂给 `SettingsMapper` 的**同一条合并链**（User → Project → Local → Flag →
   Policy + `providers_llm/` 子文件），不是第二套 JSON 解析。懒加载：只有真的切换时才读一次盘。
3. `ProviderSwitchService.ApplyEndpoint` 改成四级优先：`JCC_ENDPOINT` > 配置端点 > 定义默认 > 协议内置；
   走配置分支时输出一条可归因的 note（`端点按 settings.json 的 vendor.<名称>.endpoint 设为 …`）。
4. ADR 0170 补决策 7：**端点属于「用户意图」，定义默认值只是兜底** —— 与 TASK151 把
   `Endpoint` 改成可原地写是同一件事的两半。

为什么不复用 `IProviderDefinitionRegistry` 的 `DefaultEndpoint`：那会把「用户配的」与「内置默认」
两个概念混成一个，而验收判据 2 恰恰要求「配置缺失时落到定义默认值」—— 必须可区分。

## 4. 验收方式

| # | 判据 | 方法 | 结果 |
|---|------|------|------|
| 1 | 配置端点跟随 | 两个 mock 服务端 + 隔离配置目录，两边各配一个端点；切换后请求打到新配置的端点 | ✅ 探针 `--scenario endpoint` |
| 2 | 配置缺失时用定义默认 | 目标供应商在配置里没有 endpoint → 落到 `definition.DefaultEndpoint` | ✅ 单测 |
| 3 | 环境变量仍然最高优先 | `JCC_ENDPOINT` 设置时切换不覆盖（回归 TASK151 的既有判据） | ✅ 单测 + `switch` 场景回归 |
| 4 | 端点为空时行为不变 | 两边都没有端点 → 仍为 null，走协议内置地址 | ✅ 单测 |

## 5. 与 TASK151 的关系

TASK151 §8.1 已经把「实际生效端点」放进 `/vendor` 的输出，并给出「被环境变量钉住」的说明。
那是最小诚实行为：用户至少知道请求会发去哪。本任务修的是**值本身**。

## 6. 实施证据（2026-11-30）

### 单测

- `ProviderSwitchServiceTests` 新增 5 条（合计 21 条全绿）：配置端点生效并写出处、
  配置缺失落定义默认、两边都缺留空、`JCC_ENDPOINT` 压过配置、无端点通道时行为不变。
- `SettingsEndpointSourceTests` 新增 7 条：抽取纯函数（含空白端点视为未配置）+ InMemoryFileSystem
  端到端读 `~/.jcc/settings.json`（大小写不敏感、供应商未配置、settings 缺失）。

### 进程级（探针 `task151_vendor_switch_probe.py --scenario endpoint`）

两个服务端各配一个端点（A=openai、B=anthropic），**故意不设 `JCC_ENDPOINT`**：

```
[probe] A(openai) 收到 1 个请求，B(anthropic) 收到 1 个请求
  #1 path=/chat/completions model=gpt-4o-mini
  #2 path=/v1/messages      model=claude-sonnet-probe x-api-key=True
PASS 切换前请求打到 openai 配置的端点（A） — A#1=/chat/completions
PASS 切换后请求打到 anthropic 配置的端点（B，判决性） — B#1=/v1/messages
PASS 原端点切换后没再收到请求 — A 请求数=1
PASS /vendor 输出里写了实际生效端点 — 输出含 127.0.0.1:59445=True
```

对照组（把配置端点分支临时摘掉、只留定义默认值，重编后同一场景）：

```
[probe] A(openai) 收到 1 个请求，B(anthropic) 收到 0 个请求
  #1 path=/chat/completions model=gpt-4o-mini
  [result] subtype=error_during_execution is_error=True      ← 第二轮打到协议内置官方地址
FAIL 切换后请求打到 anthropic 配置的端点（B，判决性） — B#1=None
FAIL /vendor 输出里写了实际生效端点 — 输出含 127.0.0.1:59202=False
```

这就是本任务的现象在进程里的样子：端点被清空 → 请求去了官方地址 → 用户只看到「已切换」。

### 探针前置条件的两个坑（记下来免得下次重踩）

1. **`JCC_ENDPOINT` 一设就永远赢**，所以本场景不能设它 —— 否则切换的端点分支根本不被走到。
2. **没有 `JCC_ENDPOINT` 时 jcc 会走 Hub**（探测 3457 `/health`，不通就自动拉起 `jcchub.exe`），
   Hub 模式下供应商注册表是空的，`/vendor anthropic` 直接回「未知供应商」。
   所以探针在 3457 上挂一个只回 404 的桩，把进程逼进「Hub 不可用 + `JCC_ALLOW_DIRECT_FALLBACK=1`」
   这条真实存在的部署形态（精简部署 / 没装 jcchub）。跑之前需要先结束 `jcchub.exe`。
