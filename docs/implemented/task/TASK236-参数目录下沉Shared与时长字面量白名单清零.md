# TASK236 — 参数目录下沉 Shared + 消灭时长字面量白名单

- 状态：已完成（2026-12-15）
- 关联：[ADR 0213 §10](../adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK235](TASK235-全量时长与剩余可调常量YAML化.md)
- 起点：main `f165b2ab1`（PR #1035 合并后）

## 1. 背景（TASK235 遗留的最后 27 行白名单）

TASK235 把可达工程的生产时长字面量全量迁进 YAML 后，`Verify-FeatureFlagCatalog.py` 仍留 15 个文件白名单、27 行裸写时长：

- 10 个独立 CLI 工具节点（`cli_nodes/groups/*`）：依赖墙只允许引用 `Abstractions.Primitives.Tools`，拿不到参数目录；
- 4 个上游原语程序集（`primitives_tools` / `primitives_http` / `primitives_clock`）：`FeatureFlagCatalog` 在 `Abstractions.Primitives.Configuration` 里，它们引用会形成分层倒挂；
- 1 处 `PluginErrors.cs` 错误提示文案里的 `TimeSpan.FromSeconds(5)` 示例字符串（误报）。

用户要求「reset main 后继续彻底迁移」。本轮目标：**清空白名单，门禁 0 例外**。

## 2. 实施

1. **参数目录下沉到 `Abstractions.Primitives.Shared`**（零项目依赖的共享叶子，本就被所有原语引用）
   - `FeatureFlagCatalog.cs` 从 `abstractions_primitives_configuration/src/feature_flags/` 移到 `abstractions_primitives_shared/shared/`；命名空间不变（`JoinCode.Abstractions.Configuration.FeatureFlags`），消费方源码零改动。
   - Shared csproj 增加 `YamlDotNet` 与 `EmbeddedResource resources/config/feature_flags.yaml`（逻辑资源名保持 `JoinCode.Configuration.feature_flags.yaml`）；GlobalUsings 补 Frozen/Globalization/YamlDotNet；`JccFeatureFlag` 枚举仍留 Configuration（`FeatureFlagCatalog` 的 XML cref 改为 `<c>` 避免跨程序集解析错误）。
   - Configuration csproj 移除 `YamlDotNet` 包与内嵌资源，GlobalUsings 移除 Yaml using；仍引用 Shared，类型通过传递引用可见。
   - `Abstractions.Primitives.Tools` / `Http` / `Clock` 增加 Shared 的「源码 / 打包组件」条件引用对（ADR 0187）；CLI 工具节点通过 Tools → Shared 传递获得目录，未破坏「不引 Infrastructure/引擎/DI」依赖墙。
   - `cli_node.props` 注释同步说明 Shared 传递依赖。
2. **清空白名单（26 处真实字面量 + 12 项内联默认值/边界 → 36 个参数）**
   - CLI 工具节点：`WebCommands`（连接/池生命周期/总超时 3）、`WebLlm`/`MediaLlm`/`CodeLlm`/`MediaStateCommands` 的 LLM/HTTP 超时 4、`ToolSkillCommands` 与 `SystemConfigCommands` 子进程超时、`SystemCommands.MaxSleepMs`（24h 上限）、`MediaCommands` 交互延迟 5 项、`MediaStateCommands.ClickDelayMs`、`LspConnection` shutdown 超时与启动兜底。
   - 上游原语：`CliAuthorizationBroker.GrantLifetimeMs`、`CliToolAuthorizationClient.ConnectTimeoutMs`、`SocketsHttpHandlerFactory`（池生命周期/连接超时）、`ActiveRuntimeClock.SuspendThresholdMs`。
   - 表达式内联兜底/边界一并参数化：gh 三类等待工具的默认超时/轮询间隔/上下界（7 项）、`EnvironmentToolHandlers.MaxWaitForIdleSeconds`、`GitHubCommandRunner.DefaultStreamingTimeoutMs`、`OpenAIQueryService`/`HubQueryService`/`PipeQueryService` 的流式空闲超时下限（3 项）。
   - 5 个 CLI 分组补 `global using JoinCode.Abstractions.Configuration.FeatureFlags;`。
3. **门禁修正与收紧**
   - `verify_time_literals()` 扫描前先剥离注释与字符串/字符字面量（含 `$`/`@` 前缀、逐字与 `"""` 原始字符串），`PluginErrors.cs` 文案示例不再误报，白名单常量整体删除（0 例外）。
   - 修复自测中发现的原始字符串状态机边界（`$"""` 前缀长度把首引号算进前缀导致其后整文件被吞），修正后对原白名单文件注入 `TimeSpan.FromSeconds(3)` 确认判红。
4. **数字**：`feature_flags.yaml` 参数 822 → **858**；TUI 参数 76 不变；常量台账 481 项不变（本轮未动 `const` 数值）。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 白名单清零 | Shared 下沉目录 + 36 参数 | 26 处字面量 + 12 项内联兜底/边界 | ✅ | ✅ 门禁 `858 参数`，无白名单 |
| 原语/工具节点可读目录 | Tools/Http/Clock 引 Shared 条件对；Tools→Shared 传递 | CLI 工具节点 + 3 原语程序集 | ✅ | ✅ 5 个 CLI 节点与 3 原语工程单独编译 0/0；工具节点产物 6 DLL（+Shared） |
| 门禁 0 例外且不误报 | 剥离注释/字符串后再匹配字面量 | `Verify-FeatureFlagCatalog.py` | ✅ | ✅ 正向 OK；向 `WebCommands.cs` 注入 `TimeSpan.FromSeconds(3)` 判红 1 处，恢复后 OK |
| 组件引用合规 | Shared 条件引用对 | `Verify-ComponentReferences.py` | ✅ | ✅ 通过（123 个组件包清单一致） |
| 全量编译 | slnx | — | ✅ | ✅ `JoinCode.slnx` 0 警告 0 错误（2m47s） |
| 行为回归 | 相关测试工程 | — | ✅ | ✅ Abs.Core FeatureFlags 26、CliNodes.Tests 172、Gh.Tests 42、Infra.IO 26、Composition Doctor 10 全绿 |

## 4. 测试与未验证路径

- 未验证路径：
  - 其余 13 行非字面量 `TimeSpan.From*(...)` 表达式均不含裸写时长构造，属算法系数或已读配置（`Math.Pow(2, retry)` 指数退避、`ErrorRetryMaxDelayMs * 2`、`ReconnectBackoffBaseMs * 30`、`Math.Max(...,1_000)` 等）；本轮把明确属策略的兜底/边界/系数 12 项已参数化，纯数学公式保留。
  - `PluginErrors.cs` 文案示例字符串保留（门禁已按字符串剥离，不属代码路径）。
  - 非时长的内联数值字面量（重试循环次数、默认分页、协议码等）仍按 ADR 0023 边界不迁。
  - 未逐项做新 36 项参数的行为回归（依赖编译期类型检查与上述定向测试）。
  - GUI 宿主 `/doctor` 仍沿用前序未实测边界；主目录加载已由 `Abs.Core.Tests` 的 FeatureFlags 测试实读内嵌资源验证。

## 5. 决策记录

见 ADR 0213 §10 的 Auto Decision。
