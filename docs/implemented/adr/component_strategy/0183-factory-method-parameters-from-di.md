# ADR 0183 — 工厂零件放宽为「参数由 DI 解析」

> 根因：ADR 0182 把「怎么造」降级为静态工厂零件，但 D2 只允许两种签名：static T M() 与static T M(IServiceProvider sp)。这条约束挡住了派生配置这类最常见的装配。
> 触发条件：涉及「工厂零件放宽为「参数由 DI 解析」」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-05 落地：机制 + 批次⑦/⑧ 共 15 处迁移，台账 98 → 84，验收见 §6）
- 日期：2026-12-05
- 关联：[0182](0182-yaml-assembly-factory-instance.md)（本文放宽其 D2 的签名约束）· [0180](0180-service-manifest-yaml-single-truth.md)（服务装配 YAML 唯一真相）
- 前置：`resources/composition/manual-services.yaml`（台账 98 处）

## 1. 背景

ADR 0182 把「怎么造」降级为静态工厂零件，但 D2 只允许两种签名：`static T M()` 与
`static T M(IServiceProvider sp)`。这条约束挡住了**派生配置**这类最常见的装配：

```csharp
// 现写法：lambda 自己从容器取依赖，装配入口看不到它依赖什么
services.AddSingleton(sp => {
    var config = sp.GetRequiredService<WorkflowConfig>();
    return config.ToolExecution.ToolScore.ToToolScoreConfig();
});
```

主体完全可复用、无宿主捕获、无副作用，只因为「参数是 `WorkflowConfig` 而不是 `IServiceProvider`」
就无法写进 YAML。于是台账 98 处里有一批本该可声明的条目被长期卡住。

`(IServiceProvider sp)` 这种写法还有一个更实际的问题：生成代码只能把容器整个递进去，
**读 YAML 的人看不出这个工厂到底依赖谁**，与「YAML 是组装，C# 是零件」的目标相反。

## 2. 决策

**D1：工厂参数放宽为「全部可由 DI 解析」。**

```yaml
# 工厂零件：静态方法，参数逐个从容器解析
- id: service/ToolScoreConfig
  factory: Core.DependencyInjection.McpParts.CreateToolScoreConfig
  lifetime: singleton
```

对应 C# 零件：

```csharp
public static ToolScoreConfig CreateToolScoreConfig(WorkflowConfig config)
    => config.ToolExecution.ToolScore.ToToolScoreConfig();
```

生成器展开为：

```csharp
ServiceDescriptor.Singleton<ToolScoreConfig>(
    static sp => McpParts.CreateToolScoreConfig(sp.GetRequiredService<WorkflowConfig>()))
```

**D2：参数解析规则。**

- `IServiceProvider` 参数直接传 `sp`（保持 ADR 0182 的原语义，不绕一次容器查找）。
- 其余参数一律 `sp.GetRequiredService<T>()`，`T` 用全限定名写出，生成代码零反射。
- 拒绝的签名：非静态、返回 `void`、`ref` / `out` / `in`、指针、`ref struct`（`Span<T>` 等）——
  这些要么无法由容器提供，要么无法作为泛型实参。
- 可选参数（有默认值）**按必填处理**：参数类型必须已注册，否则解析时抛
  `InvalidOperationException`。装配期不做「取不到就用默认值」的降级 —— 那会让 YAML 声明与真实装配静默分叉。
- 同名重载若同时存在多个合法候选（既不是无参、也不是单个 `IServiceProvider`），报 `JCC4034`，
  不猜测。无参与单 `IServiceProvider` 仍优先，兼容既有条目。

**D3：诊断文案同步，编号不变。**

`JCC4034` 的语义从「参数为 `()` 或 `(IServiceProvider)`」改为
「参数可由 DI 解析（禁止 `ref`/`out`/`in`/指针/`ref struct`），或为 `(IServiceProvider)`」。
编号不变，避免调用方与文档大面积改索引。

**D4：迁移分批，先派生配置，后其余。**

本批（⑦）只迁「纯派生配置」6 处，风险最低、行为逐字节等价：

| 位置 | 服务类型 | 工厂依赖 |
|---|---|---|
| `ServiceRegistration.Mcp.cs` | `ToolScoreConfig` | `WorkflowConfig` |
| `ServiceRegistration.Mcp.cs` | `HashSet<string>`（黑名单） | `WorkflowConfig` |
| `ServiceRegistration.Mcp.cs` | `Dictionary<string, int>`（罚分） | `WorkflowConfig` |
| `ServiceRegistration.Mcp.cs` | `List<HyperedgeSettings>`（自定义超边） | `WorkflowConfig` |
| `ServiceRegistration.CoreServices.cs` | `FileOperationConfig` | `IOptions<FileOperationConfig>` |
| `ServiceRegistration.CoreServices.cs` | `ShellExecutionConfig` | `IOptions<ShellExecutionConfig>` |

**不迁边界**（继续手写并留在台账）：

- `AddEnvSwitch<T>` —— 运行期按环境变量选实现，注册内容随进程环境变化，不是静态装配。
- 捕获宿主参数（命令行选项、已构建的 provider、lambda 闭包变量）的注册。
- 构造后还需 `Start()` / 事件订阅等副作用的工厂。
- 服务类型是开放泛型或需要运行期拼接的注册。

## 3. 与 ADR 0182 的关系

- 0182 的机制（`factory:` / `instance:`、服务类型推导、`JCC4033–4035`、D7 泛型 id）全部保留。
- **仅 D2 的签名白名单被本文放宽**；0182 其余决策继续有效。
- 0182 D2 中「拒绝捕获宿主参数的闭包」的理由依然成立，本文的参数字面量正是
  「依赖显式声明、由容器提供」，与捕获闭包相反。

## 4. 影响与风险

- 生成代码里出现 `sp.GetRequiredService<T>()`：要求调用点有
  `using Microsoft.Extensions.DependencyInjection;`（生成文件已固定包含）。
- 参数类型未注册的失败从「工厂内部 `GetRequiredService`」提前到「同一处」，错误信息更直接。
- 工厂依赖变成 YAML 可读的事实，零件目录与台账只增不减地收敛。

## 5. 验收判据

- 生成器对 `()` / `(IServiceProvider)` 保持原输出；对 N 参工厂生成逐个 `GetRequiredService`。
- 写错参数类型（`ref` / 指针）编译报 `JCC4034`；服务类型不匹配仍报 `JCC4035`。
- `jcc -p hi` exit=10，无 `No service for type`、无 `ActorAskDeadlockException`。
- `Verify-PartCatalog` / `Verify-ServiceClassification` / `Scan-ManualServiceRegistrations` 全绿，
  台账 `total` 98 → 92。
- `Run-Acceptance.ps1 -NoGif` PASS 数不回退。

## 6. 落地记录（2026-12-05）

| 项 | 内容 |
|---|---|
| 生成器 | `ServiceRegistrationGenerator.BuildFactoryExpression`：无参/单 `IServiceProvider` 保持原输出，其余参数逐个 `sp.GetRequiredService<T>()`；新增 `IsDiResolvableFactorySignature`；`JCC4034` 文案同步 |
| 清单解析注释 | `ServiceManifestYaml.Part.Factory` 的 XML 注释改为「参数可由 DI 解析」 |
| 迁移 | `mcp.yaml` 4 条（`McpParts` 取 `WorkflowConfig`）、`di.yaml` 2 条（`CoreParts` 取 `IOptions<T>`）；删除 `ServiceRegistration.Mcp.cs` 4 处、`ServiceRegistration.CoreServices.cs` 2 处 lambda |
| 台账 | `resources/composition/manual-services.yaml` total 98 → 92，composition DI 桶 21 → 15 |
| 回归测试 | `Composition.Tests` 新增 `FactoryParts_ResolveDerivedConfigFromDi`：真实容器解析 6 个服务，覆盖工厂表达式本身 |

批次⑧（同日，把「只依赖容器的装配 lambda」也收进清单）：

| 项 | 内容 |
|---|---|
| 迁移 | `di.yaml` 8 条：`IOptions<QueryEngineConfig>`、`ReadOnlyCommandProbe`、`NodeProfileResolver`、`INodeRegistry`、`LlmProviderDeclaration`、`AgentRoleDeclaration`（`CoreParts`），`ChatContextOptions`、`IChatPreprocessor`（`BrainParts`）；`dream.yaml` 1 条：`AutoDreamConfig`（`DreamParts`，`dream-core` 场景） |
| 代码搬移 | `ServiceRegistration.Brain.cs` 的 `ChatContextOptions` / `DeferredChatPreprocessor` 两条 lambda 及 `ResolveChatPreprocessorAsync` / `ResolvePreprocessChainAsync` 一并移入 `BrainParts`，入口只留注释 |
| 手工保留（原因） | 捕获宿主参数（`config` / `Options.Create(config)` / `config.Provider` / llm core 5 处）、生成器产出类型（`SafeToolNames` 跨生成器不可解析）、`AddEnvSwitch` 运行期分支、Dream 的 `IFileSystem`（与 `misc_io.yaml` 同 id，不重复声明） |
| 台账 | total 92 → 84，composition DI 桶 15 → 8，dream 桶 11 → 10 |
| 回归测试 | `FactoryParts_ResolveAssemblyLevelServices`：真实容器解析 5 个轻量服务（异步释放），其余 3 个断言描述符 |

验收证据（批次⑧复跑，2026-12-05）：

| 判据 | 实测 |
|---|---|
| 全仓编译 | `Build-AllDomains.ps1` 全部 `True`，末行「全部通过」 |
| CLI / Engine / Dream 编译 | 均 `0 个警告 0 个错误` |
| 真机 `jcc -p hi` | `exit=10`（dummy key 401 预期），无 `No service for type`、无 `ActorAskDeadlockException` |
| `--dump-nodes --json` | `services=889`（批次⑧新增 8 个零件；Dream 条目不进 Composition 目录闭包） |
| `Verify-PartCatalog.py` | `[OK] nodes=258 services=889 consumers=120` |
| `Verify-ServiceClassification.py` | `[OK] typed=1017 entries=1017 serviceCount=889 baseline=1017` |
| `Scan-ManualServiceRegistrations.py` | `合计: 84 处 / 台账登记 84 处` |
| 单测 | `Composition.Tests` 1208 通过；`Pipelines.Tests` 84 通过 |
| `Run-Acceptance.ps1 -NoGif` | `PASS=42 FAIL=0 SKIP=0`（`-TimeoutSec 120`；默认 60s 首轮出现 3 例启动超时，A/B 验证批次⑦基线同样存在 30s drain 抖动，非本次回归） |

批次⑦验收证据（保留）：

| 判据 | 实测 |
|---|---|
| 全仓编译 | `Build-AllDomains.ps1`：generators / solution / native_tui / native_gui 全部 `True`，末行「全部通过」 |
| CLI / Engine 编译 | `JoinCode.csproj`、`JoinCode.Engine.csproj` 均 `0 个警告 0 个错误` |
| 真机 `jcc -p hi` | `exit=10`（dummy key 401 预期），无 `No service for type`、无 `ActorAskDeadlockException` |
| `--dump-nodes --json` | `services=881`（批次⑦新增 6 个零件） |
| `Verify-PartCatalog.py` | `[OK] nodes=258 services=881 consumers=120` |
| `Verify-ServiceClassification.py` | `[OK] typed=1008 serviceIds=618 baseline=1008 hostOnly=73` |
| `Scan-ManualServiceRegistrations.py` | `合计: 92 处 / 台账登记 92 处` |
| 单测 | `Composition.Tests` 1207 通过；`Pipelines.Tests` 84 通过 |
| `Run-Acceptance.ps1 -NoGif` | `PASS=42 FAIL=0 SKIP=0` |

未验证路径：`ShellExecutionConfig` 的环境变量覆盖只在启动期被 `SystemActuator` 读取，验收未单独设置
`JCC_ABSOLUTE_TIMEOUT_SECONDS`；工厂调用的就是原有纯函数 `ApplyEnvOverrides`，行为等价已在
`ServiceRegistrationConfigTests` 确定性覆盖。

<!-- 🤖 Auto Decision: 2026-12-05 -->
<!-- 决策: 工厂参数统一用 `sp.GetRequiredService<T>()`，而不是生成 `ActivatorUtilities.CreateInstance` 或反射 -->
<!-- 原因: NativeAOT 无反射，且显式 GetRequiredService 让「依赖未注册」在解析期立刻报错，错误点与 YAML 条目对应 -->
<!-- 替代方案: 允许工厂自带默认值并在容器取不到时回落（会导致声明与真实装配静默分叉，放弃） -->
<!-- 验证: CLI/Engine 0 警告 0 错误；jcc -p hi exit=10；Composition.Tests 1207 通过（含真实容器解析 6 个新零件）✅ -->

