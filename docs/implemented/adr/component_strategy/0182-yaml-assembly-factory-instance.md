# ADR 0182 — YAML 声明组装：扩展 `factory:` / `instance:`，C# 只保留零件

> 根因：ADR 0180 把「实现类型 → 服务类型 + 生命周期 + 场景」收进 resources/composition/services/*.yaml，但只剩「纯类型装配」可声明。ADR 0181 D1 因此否决了扩展 factory: / instance:，把 109 处命令式注册保留在 C# 里。
> 触发条件：涉及「YAML 声明组装：扩展 factory: / instance:，C# 只保留零件」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-04 落地：机制 + 五批迁移，台账 142 → 103，验收见 §8）
- 日期：2026-12-04
- 关联：[0180](0180-service-manifest-yaml-single-truth.md)（服务装配 YAML 唯一真相）· [0181](0181-handwritten-di-boundary.md)（本文取代其 D1）· [0179](0179-service-partid-single-source.md)（partId 规则）
- 前置：`docs/proposed/task/交接-服务装配迁移剩余任务.md` 第六节（144 处工厂注册）

## 1. 背景与目标

ADR 0180 把「实现类型 → 服务类型 + 生命周期 + 场景」收进 `resources/composition/services/*.yaml`，
但只剩「纯类型装配」可声明。ADR 0181 D1 因此否决了扩展 `factory:` / `instance:`，把 109 处命令式注册
保留在 C# 里。

用户目标（2026-12-04）明确改变：**YAML 是组装，C# 代码是零件**，看 YAML 就能一眼看出服务怎么装起来。
一条 `services.AddSingleton<IFoo>(sp => new Foo(...))` 把「装什么」和「怎么造」混在装配入口里，
读装配入口看不到全貌。因此需要把「怎么造」降级为可复用的静态工厂零件，
由 YAML 以名字引用。

## 2. 决策

**D1：清单新增两个互斥字段，表达式本身仍是 C# 零件。**

```yaml
# 工厂零件：静态方法，签名 (IServiceProvider) -> 服务类型，或 () -> 服务类型
- id: service/IQueryService
  factory: JoinCode.Llm.DependencyInjection.LlmParts.CreateRoutedQueryService
  lifetime: singleton

# 实例零件：静态字段/属性
- id: service/IClockSeam
  instance: Core.DependencyInjection.ClockSeam.Current
```

- `factory` / `instance` 与 `type` 三者互斥（同一 `- id:` 条目只写一个）。
- `lifetime` 语义与 `type:` 条目一致（缺省 singleton）；`instance:` 忽略 `lifetime`（天然单例）。
- 服务类型推导：优先 `service:` 显式全名；否则取工厂返回类型 / 实例成员类型，
  且其短名必须等于 `id` 去掉 `service/` 前缀后的短名（不符合报 `JCC4035`）。
- `scenarios:` 语义不变：豁免宿主程序集过滤、只进场景入口。

**D2：工厂方法必须是静态、无副作用装配可读。**

生成器只接受两种签名：`static T M()` 与 `static T M(IServiceProvider sp)`。
拒绝捕获宿主参数的闭包（那些参数要么改成服务，要么本来就该是服务）；
拒绝构造带副作用的工厂（如构造后 `Start()`），这类保留手写并在台账登记。

> 后续：签名白名单已由 [ADR 0183](0183-factory-method-parameters-from-di.md) 放宽为「参数可由 DI 解析」，
> 「拒绝捕获宿主参数 / 拒绝带副作用工厂」两条继续有效。

**D3：生成器在编译期解析符号，运行期零反射。**

`ServiceRegistrationGenerator` 用 `Compilation.GetTypeByMetadataName` 解析声明类型与方法/成员，
直接输出 `ServiceDescriptor.Singleton<T>(sp => Type.M(sp))` 或 `ServiceDescriptor.Singleton<T>(Type.Member)`。
NativeAOT 无反射；方法名拼错在编译期报错，不在运行期静默缺服务。

**D4：运行期白名单同步承认字段，但不解释字段。**

`ServicePartsLoader` 只把 `factory` / `instance` 纳入「未知字段 fail-closed」白名单；
它们对运行期无意义（注册已由生成器展开），与 `type` / `service` 的处理方式一致。

**D5：零件目录把表达式条目登记为「服务类型」零件。**

`PartCatalogGenerator` 对 `factory:` / `instance:` 条目用服务类型作为目录里的类型，
保证 `service/*` ID 全部可枚举、可门禁比对；`typeof` 取服务类型而不是声明类型。

**D6：迁移分批，每批走完整闭环。**

编译 → 真机 `jcc -p hi`（exit=10）→ `--dump-nodes` / 三个门禁 → 台账只减不增 → 本地 commit（不 push）。

**D7：构造泛型的服务类型用「元数据名 + 类型实参」写 id。**

管道这类服务的服务类型是构造泛型（`MiddlewarePipeline<ChatInitContext>`），短名无法稳定表达，
因此约定 `id` 写成 `service/MiddlewarePipeline<ChatInitContext>`；生成器（`JCC4035`）只比对 `<` 之前的
元数据名，类型实参部分不参与校验。同一泛型的不同构造是不同零件 ID，开关与生命周期覆盖互不影响。

非泛型条目仍严格比对完整短名，避免出现「随便加个尖括号就通过」的松弛。
这类条目所在程序集（Pipelines）反向依赖 Composition，不在目录闭包里：运行期 `ServicePartsLoader`
与 `Verify-PartCatalog.py` 因此把 `factory:` / `instance:` 与 `type:` 同等对待 —— 都由编译期生成器校验，
不再跑目录 ID 复查。

## 3. 对 ADR 0181 的影响

- 0181 **D1**（不扩展 `factory:` / `instance:`）被本文取代，0181 状态标注 `superseded by 0182 (D1)`。
- 0181 **D2–D5** 继续有效：可迁入清单的三条件仍是判定基准，只是「工厂委托」这一类多了一条出口
  ——把 lambda 主体抽成静态工厂零件。

## 4. 与 0181 §4 备选方案 B 的差异

0181 B 否决的是「lambda 抽成静态方法、仍由 C# 装配代码引用」——那只是换书写位置。
本文的做法是**由 YAML 引用工厂名字**，装配入口不再需要那行 `services.Add*`，
因此解决了「看装配入口看不到全貌」的问题。0181 B 的否决理由（捕获宿主参数）依然成立，
所以 D2 明确拒绝捕获参数的方法；捕获型注册继续手写。

## 5. 诊断编号

| 编号 | 场景 | 级别 |
|---|---|---|
| `JCC4033` | `factory:` / `instance:` 的成员在声明类型上找不到 | Error |
| `JCC4034` | 工厂方法非静态、返回 void、或参数不是 `()`/`(IServiceProvider)`（签名白名单已由 [ADR 0183](0183-factory-method-parameters-from-di.md) 放宽） | Error |
| `JCC4035` | 未写 `service:` 且 `id` 短名与服务类型短名不一致 | Error |

## 6. 迁移批次

| 批次 | 内容 | 方式 |
|---|---|---|
| ① | 纯类型注册漏网：`DataDrivenPipelineComposition` 5 个聊天中间件、`AgentWaker` 三身份 | `type:` + 场景/清单 |
| ② | `modules/llm/core/dependency_injection/ServiceRegistration.cs` 11 处 | 静态工厂零件 + `factory:` |
| ③ | `composition` 派生配置 / 管道组装 / 别名装饰器 / 实例注册 | 逐类抽静态工厂零件 + `factory:` / `instance:` |
| ④ | `DataDrivenPipelineComposition.AddDataDrivenPipelines` 的 17 条管道组装（1 条 Stream + 16 条 Task） | 工厂零件 `PipelineParts` + `pipelines-flows.yaml`（场景 `pipelines-flows`，D7 的构造泛型 id） |
| ⑤ | `ServiceRegistration.Bridge.AddBridgeServices` 的 5 条管道（V1/V2 初始化、HandleWork、Shutdown、Run） | 工厂零件 `BridgePipelineParts` + `bridge.yaml`（场景 `bridge-pipelines`） |
| ⑥ | 别名 / 泛型别名 5 处：`IAgentRunner`→`IGoalEngine`、`Lazy<IWorktreePipelineOperations>`、MCP 工具注册委托 `Func<...>`、两个宿主的 `ISlashCommandRegistry`→`ChatCommandRegistry` | 工厂零件 `ClockParts` / `AgentParts` / `McpParts` / `SlashCommandParts` + 对应 yaml（前两者分别用 `goal` 场景与 Composition 全量入口，后者合并为 `di.yaml` 的 `slash-commands` 场景） |
| ⑦ | MCP 评分派生配置 4 处（评分 / 黑名单 / 罚分 / 自定义超边）+ CoreServices 配置派生 2 处（`FileOperationConfig` / `ShellExecutionConfig`） | 工厂参数由 DI 解析（ADR 0183）：`McpParts` 取 `WorkflowConfig`，`CoreParts` 取 `IOptions<T>`，登记于 `mcp.yaml` / `di.yaml` |

每批完成后下调 `resources/composition/manual-services.yaml` 的 `total`，并保留仍不可声明的条目及理由。

## 7. 验收判据

- 清单解析、生成器、运行期白名单、零件目录四处同步支持 `factory:` / `instance:`；
- 新增诊断在写错时编译失败（真机验证一次拼错方法名）；
- `jcc -p hi` exit=10，`--dump-nodes` serviceCount 与迁移后清单一致；
- `Verify-PartCatalog` / `Verify-ServiceClassification` / `Scan-ManualServiceRegistrations` 全绿；
- `Run-Acceptance.ps1 -NoGif` PASS 数不回退。

## 8. 落地记录（2026-12-04）

| 批次 | 实际迁入 | 台账 |
|---|---|---|
| 机制 | `ServiceManifestYaml` 新增 `factory` / `instance`；生成器新增 `JCC4033–4035` 与表达式发码；`ServicePartsLoader` 白名单；`PartCatalogGenerator` 登记服务类型；`Verify-ServiceClassification.py` 把两者视为有效注册声明 | — |
| ① | `pipelines.yaml` 5 个聊天中间件（场景 `pipelines`）+ `di.yaml` 的 AgentWaker 三身份 | 142 → 134 |
| ② | `llm.yaml` 的 `SubAgentLivenessScanner` / `SubAgentActivator` / `ProgressiveCompactor`（工厂零件 `SubAgentStallDefenseParts`） | 134 → 131 |
| ③ | `di.yaml` 的 `BridgeConfig` / `SubAgentConcurrencyOptions` / `SubAgentLivenessOptions` / `TransportConfiguration` / `IToolLifecycleKiller`；`bridge.yaml` 的 `BridgeApiClient`（工厂零件 `BridgeParts`） | 131 → 125 |
| ④ | `pipelines-flows.yaml` 的 17 条管道组装（工厂零件 `PipelineParts`，D7 构造泛型 id）；机制同步补 D7：生成器泛型 id 匹配、`ServicePartEntry.HasExpression`、运行期与 `Verify-PartCatalog` 承认 `factory:`/`instance:` 为编译期已校验 | 125 → 108 |
| ⑤ | `bridge.yaml` 的 5 条 Bridge 管道（工厂零件 `BridgePipelineParts`，场景 `bridge-pipelines`）；`AddBridgeServices` 只取场景子集，5 个 per-pipeline 测试合并为编排测试 | 108 → 103 |
| ⑥ | 5 处别名：`engine.yaml` 的 `IAgentRunner`（`ClockParts`，工厂方法在 Clock）、`agents.yaml` 的 `Lazy<IWorktreePipelineOperations>`（`AgentParts`）、`mcp.yaml` 的 MCP 注册委托 `Func<...>`（`McpParts`）、`di.yaml` 的 `ISlashCommandRegistry`（`SlashCommandParts`，场景 `slash-commands`，CLI 与 GUI/TUI 两个宿主共用）。删除 `AddClockServices` / `AddGoalServices` / `AddAgentServices` 三个空壳入口；机制修正：带 `scenarios:` 的表达式条目此前仍会进完整宿主装配（Engine 的 CoreModule + ClockModule 会重复注册），现与类型条目同口径「只进场景入口」 | 103 → 98 |
| ⑦ | `mcp.yaml` 的 `ToolScoreConfig` / `HashSet<string>` / `Dictionary<string, int>` / `List<HyperedgeSettings>`（工厂零件 `McpParts`，参数 `WorkflowConfig`）；`di.yaml` 的 `FileOperationConfig` / `ShellExecutionConfig`（`CoreParts`，参数 `IOptions<T>`）。生成器签名放宽为「参数可由 DI 解析」（ADR 0183） | 98 → 92 |

验收证据（批次⑥复跑，2026-12-04）：

| 判据 | 实测 |
|---|---|
| 全仓编译 | `Build-AllDomains.ps1`：generators / solution / native_tui / native_gui 全部 `True`，末行「全部通过」 |
| CLI / Engine 编译 | `JoinCode.csproj`、`JoinCode.Engine.csproj` 均 `0 个警告 0 个错误` |
| 真机 `jcc -p hi` | `exit=10`（dummy key，401 属预期），无 `No service for type`、无 `ActorAskDeadlockException` |
| 真机 `jcc bridge_serve` | 输出 `session_info` 握手，`exit=0` |
| 打点 | `JCC_DEBUGLOG=1` 下 `[STEP] SubAgentStallDefenseCoordinator 激活成功`（证明 3 个工厂零件被真实解析） |
| `--dump-nodes --json` | `services=875`（批次⑥新增 Lazy / Func / ISlashCommandRegistry 三个零件；Pipelines 的 17 条按 D7 不进目录闭包） |
| `Verify-PartCatalog.py` | `[OK] nodes=258 services=875 consumers=120` |
| `Verify-ServiceClassification.py` | `[OK] typed=1002 serviceIds=612 baseline=1002 hostOnly=73`（基线已抬到 1002） |
| `Scan-ManualServiceRegistrations.py` | `合计: 98 处 / 台账登记 98 处` |
| `Run-Acceptance.ps1 -NoGif` | `PASS=42 FAIL=0 SKIP=0` |
| 单测 | `Composition.Tests` 1206 通过；`Pipelines.Tests` 84 通过；`Host.Tests` 的 `SlashCommandModuleTests` 2 通过 |

批次⑥曾暴露一个真实缺陷并已修复：`AgentParts` 最初沿用「值重载」`new Lazy<T>(GetRequiredService<T>())`，
解析 Lazy 时立刻构造 `AgentWorktreeService`，而它的 `IEnumerable<IWorktreeCreateMiddleware>` 里
`WorktreeConfigMiddleware` 等又依赖同一个 Lazy → 栈展开为无限递归，插件 Actor 消费线程被卡住、
`Loaddream` / `Loadcode-index` 报 `ActorAskDeadlockException(10000ms)`，`jcc -p hi` 不再退出。
改用委托重载 `new Lazy<T>(() => GetRequiredService<T>())` 后恢复，真机 `exit=10`。

未验证路径：Bridge 配置链只在 `bridge_serve` 握手阶段被构造，未触发实际传输（需要 bridge 对端）；
其注册表达式由生成器编译期展开并随 `Composition.Tests` 全量通过，但「解析后行为」留待 bridge 场景验收。
