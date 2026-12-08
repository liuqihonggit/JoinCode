# 交接：服务装配 YAML 化（批次⑧完成后的状态与后续）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


- 日期：2026-12-05
- 分支：`w1`（已同步到 `main` 顶部 `bc6344f3d`，PR #863 已 squash 合并）
- 关联 ADR：[0182](../../implemented/adr/component_strategy/0182-yaml-assembly-factory-instance.md)（YAML 声明组装，accepted）、
  [0183](../../implemented/adr/component_strategy/0183-factory-method-parameters-from-di.md)（工厂参数由 DI 解析）
- 历史交接：[交接-服务装配迁移剩余任务.md](交接-服务装配迁移剩余任务.md)（批次①–⑤ 细节）
- 本文档未提交，仅作本轮交接；要入库需单独 review 后提交。

## 一、当前一句话状态

「YAML 是组装，C# 是零件」已推进到批次⑧：`factory:` 签名放宽为「参数可由 DI 解析」，
派生配置与只依赖容器的装配 lambda 都进了清单，手写注册台账 **98 → 84**；
`jcc -p hi` exit=10、全仓编译通过、验收 `PASS=42`。

## 二、本轮（批次⑦ + ⑧）迁入了什么

| 服务 | 清单落点 | 工厂零件 | 备注 |
|---|---|---|---|
| `ToolScoreConfig` | `resources/composition/services/mcp.yaml` | `Core.DependencyInjection.McpParts.CreateToolScoreConfig(WorkflowConfig)` | 从 `WorkflowConfig.ToolExecution.ToolScore` 派生 |
| `HashSet<string>`（工具黑名单） | `mcp.yaml` | `McpParts.CreateBlacklistedTools(WorkflowConfig)` | 忽略大小写 |
| `Dictionary<string, int>`（罚分表） | `mcp.yaml` | `McpParts.CreateToolPenalties(WorkflowConfig)` | 忽略大小写 |
| `List<HyperedgeSettings>`（自定义超边） | `mcp.yaml` | `McpParts.CreateCustomHyperedges(WorkflowConfig)` | 启动时从配置加载 |
| `FileOperationConfig` | `resources/composition/services/di.yaml` | `Core.DependencyInjection.CoreParts.CreateFileOperationConfig(IOptions<FileOperationConfig>)` | 摊平 IOptions |
| `ShellExecutionConfig` | `di.yaml` | `CoreParts.CreateShellExecutionConfig(IOptions<ShellExecutionConfig>)` | 应用 `JCC_ABSOLUTE_TIMEOUT_SECONDS` / `JCC_RESUME_TIMEOUT_SECONDS` 覆盖 |
| `IOptions<QueryEngineConfig>` | `di.yaml` | `CoreParts.CreateQueryEngineOptions()` | 原 `Options.Create(new QueryEngineConfig())` |
| `ReadOnlyCommandProbe` | `di.yaml` | `CoreParts.CreateReadOnlyCommandProbe(IServiceProvider)` | 探测器缺失时恒 false |
| `NodeProfileResolver` / `INodeRegistry` | `di.yaml` | `CoreParts.CreateNodeProfileResolver/CreateNodeRegistry(IServiceProvider)` | DSG048 节点插件 |
| `LlmProviderDeclaration` / `AgentRoleDeclaration` | `di.yaml` | `CoreParts.CreateLlmProviderDeclaration/CreateAgentRoleDeclaration(IServiceProvider)` | 无 profile 时全开 |
| `ChatContextOptions` / `IChatPreprocessor` | `di.yaml` | `BrainParts.CreateChatContextOptions/CreateDeferredChatPreprocessor(IServiceProvider)` | 原 `ServiceRegistration.Brain.cs` 的两条 lambda 整体搬到 `BrainParts` |
| `AutoDreamConfig` | `dream.yaml`（`dream-core` 场景） | `JoinCode.Dream.DependencyInjection.DreamParts.CreateAutoDreamConfig(IServiceProvider)` | 插件容器独立 ServiceProvider，由 Dream 编译单元生成 |

机制变更（[ADR 0183](../../implemented/adr/component_strategy/0183-factory-method-parameters-from-di.md)）：生成器不再只接受
`()` / `(IServiceProvider)`，而是「参数全部可由 DI 解析」时逐个生成 `sp.GetRequiredService<T>()`；
`ref`/`out`/`in`、指针、`ref struct` 仍报 `JCC4034`，同名重载无法唯一判定也报 `JCC4034`。

## 三、机制现状（改代码前必读）

清单解析与生成链路：

| 环节 | 文件 | 关键约束 |
|---|---|---|
| 清单解析（两个生成器共用） | `modules/generators/shared/ServiceManifestYaml.cs` | 只认 `parts:` 顶格 + `- id:` 缩进字段；`factory` / `instance` / `type` 三选一；`scenarios: [a, b]` |
| 注册代码生成 | `modules/generators/mcp_tool_dispatch_generator/ServiceRegistrationGenerator.cs` | `factory` 必须是 `static T M(...)`，参数可为 `IServiceProvider` 或任意可由 DI 解析的类型（ADR 0183）；诊断 `JCC4033–4035` |
| 零件目录生成 | `modules/generators/part_catalog_generator/PartCatalogGenerator.cs` | 表达式条目用「服务类型」登记，保证 `service/*` 可枚举 |
| 运行期白名单 | `modules/composition/composition/dependency_injection/core/ServicePartsLoader.cs` | 承认 `factory` / `instance` 字段，但不解释（注册已由生成器展开） |

三条容易踩的语义：

1. **场景条目只进场景入口**（本次修正）。类型条目一直如此；表达式条目此前仍会写进完整宿主装配，
   导致 Engine 的 `CoreModule` 与 `ClockModule` 重复注册。现在 `factories.Where(f => f.Scenarios.Count == 0)`
   才进完整列表，与类型条目同口径。
2. **构造泛型 id 只比对 `<` 之前的元数据名**（ADR 0182 D7）。
   例：`service/MiddlewarePipeline<ChatInitContext>`、`service/Lazy<IWorktreePipelineOperations>`、
   `service/Func<IMcpToolRegistry, IServiceProvider, CancellationToken, Task<IMcpToolRegistry>>`。
   非泛型仍严格比对完整短名。
3. **程序集过滤**：无场景的条目只由「声明类型所在程序集」的编译单元生成；场景条目豁免过滤。
   所以 Clock 的工厂零件只能靠 `engine.yaml` + `goal` 场景，不能写进 `di.yaml`。

## 四、验收基线（下次改动对照这组数字）

| 判据 | 基线值 |
|---|---|
| `jcc -p hi` | `exit=10`（dummy key 401 预期），无 `No service for type`、无 `ActorAskDeadlockException` |
| `--dump-nodes --json` | `parts.services.Count = 900` |
| `Verify-PartCatalog.py` | `nodes=258 services=900 consumers=120` |
| `Verify-ServiceClassification.py` | `typed=1036 entries=1036 serviceCount=900 baseline=1036` |
| `Scan-ManualServiceRegistrations.py` | `合计: 67 处 / 台账登记 67 处` |
| `Run-Acceptance.ps1 -NoGif` | `PASS=42 FAIL=0 SKIP=0`（`-TimeoutSec 120`，见 §七 第 8 条） |
| 单测 | `Composition.Tests` 1205、`Pipelines.Tests` 84、`Dream.Tests` 220、`Host.Tests` 的 `SlashCommandModuleTests` 3 |

命令（PowerShell，`jcc` 不在 PATH 时用完整路径；注意 `Verify-*.py` 要 `--dump <json>` 而不是直接传 json 路径）：

```powershell
# 编译
dotnet build modules/apps/cli/JoinCode.csproj -c Debug --nologo -v q
dotnet build modules/apps/engine/JoinCode.Engine.csproj -c Debug --nologo -v q
pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1   # 改生成器后必跑

# 真机
$env:SENSENOVA_API_KEY='dummy-not-a-real-key'
.\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe -p hi                       # 期望 exit=10
.\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe --dump-nodes --json > .\.xxx\dump-nodes.json

# 门禁
python -u non_deliverables_tools/scripts/Verify-PartCatalog.py --dump .\.xxx\dump-nodes.json
python -u non_deliverables_tools/scripts/Verify-ServiceClassification.py --dump .\.xxx\dump-nodes.json   # 高于基线时加 --write
python -u non_deliverables_tools/scripts/Scan-ManualServiceRegistrations.py

# 验收
pwsh -NoProfile -File non_deliverables_tools/scripts/acceptance/Run-Acceptance.ps1 -NoGif
```

## 五、剩余 84 处（`Scan-ManualServiceRegistrations.py --json` 的精确明细）

| 文件 | 条数 | 性质 |
|---|---:|---|
| `modules/composition/pipelines/registration/TestPipelineRegistration.cs` | 24 | 测试宿主自建容器，不迁 |
| `modules/composition/pipelines/registration/DataDrivenPipelineComposition.Registration.cs` | 8 | profile 管理与中间件 hooks，随 profile 动态变化 |
| `modules/services/dream/core/pipeline/app/Program.cs` | 7 | 独立进程自建容器，不迁 |
| `modules/composition/composition/dependency_injection/core/ServiceRegistration.cs` | 4 | `config` / `Options.Create(config)` / `config.Provider` / 生成器产出的 `SafeToolNames`（跨生成器不可解析，保留） |
| `modules/composition/composition/dependency_injection/core/ServiceRegistration.CoreServices.cs` | 3 | `AddEnvSwitch` + 韧性层分支（派生 `FileOperationConfig` / `ShellExecutionConfig` 已迁出） |
| `modules/apps/cli/app/builder/ApplicationBuilder.cs` | 5 | Bridge Guard 最小容器（自建容器） |
| `modules/apps/engine/app/builder/EngineApplicationBuilder.cs` | 5 | `config` / `options` / `ClockSeam` / 两个 `Func<string,bool>`（捕获 CLI 参数） |
| `modules/llm/core/dependency_injection/ServiceRegistration.cs` | 5 | 子系统自有 DI 入口，捕获运行期参数 |
| `modules/services/dream/dependency_injection/ServiceRegistration.cs` | 3 | Dream 插件容器；`AutoDreamConfig` 已迁入 dream.yaml 的 dream-core 场景 |
| `modules/abstractions/infrastructure_configuration/EnvSwitchRegistrar.cs` | 3 | 环境切换实现体 |
| `modules/apps/cli/app/modules/CliModule.cs` | 3 | `ChatCommandRegistry`（构造内注册命令）、`ICmdMap`、`CommandServices` 聚合 |
| `modules/apps/engine/app/modules/HousekeepingModule.cs` | 2 | `AddHostedService` 工厂 |
| `modules/apps/native_tui_host/TuiInteractionModule.cs` | 2 | TUI 宿主模块 |
| `modules/async_primitives/transport_impl/dependency_injection/ServiceRegistration.cs` | 2 | 按 `TransportMode` 运行期选实现 |
| ~~`modules/composition/composition/dependency_injection/infrastructure/ServiceRegistration.Brain.cs`~~ | 0 | 批次⑧已迁入 di.yaml（`BrainParts`） |
| `modules/apps/cli/pipe/routing/ServiceRegistration.Pipe.cs` | 1 | CLI 管道宿主 |
| `modules/apps/engine/app/modules/SlashCommandModule.cs` | 1 | `ChatCommandRegistry` 构造内注册命令 |
| `modules/apps/sdk/BoxCodeServiceCollectionExtensions.cs` | 1 | SDK 入口（调用方传 options） |
| `modules/composition/composition/dependency_injection/infrastructure/ServiceRegistration.Bridge.cs` | 1 | `ActiveRuntimeClock`（必须显式系统时钟，不能吃测试接缝） |
| `modules/llm/agents_coordinator_core/SubAgentStallDefenseExtensions.cs` | 1 | 构造后 `Start()` 的协调器（ADR 0182 D2 拒绝） |
| `modules/llm/reasoning/dependency_injection/ReasoningServiceExtensions.cs` | 1 | 捕获 `opts` 参数 |
| `modules/plugins/plugins_infrastructure/services/PluginServiceRegistration.cs` | 1 | 插件容器自有入口 |
| `modules/storage/vault/dependency_injection/ServiceRegistration.cs` | 1 | Vault 子系统入口 |

分类口径（与台账 `buckets` 一致）：测试自建容器 24、独立 app 7、运行期条件分支 2、
`AddEnvSwitch`/实例注册约 20（派生 Options 6 处、装配层工厂 9 处已在批次⑦/⑧迁出）、
带构造副作用 1、profile 管理 8、其余为子系统自有入口与捕获宿主参数。

## 六、下一步建议（批次⑨已按路线 1 落地，见 §九）

批次⑦/⑧（ADR 0183）已把「只依赖容器的装配」全部收进清单：派生配置、声明对象、延迟代理都能写进 YAML。
剩余 84 处里 72 处按设计永久保留；可收口的主体是「依环境变量或宿主参数在运行期决定」的
`AddEnvSwitch<T>`、`Options.Create(captured)`、捕获命令行参数这类。`factory:` 仍表达不了，两条路线：

1. **新增 `envSwitch:` 字段**（推荐）：用「服务 + 环境变量 + 选择键 + 两个实现」描述，
   生成器输出与 `AddEnvSwitch` 等价的运行期分支。优点是 YAML 一眼可读；代价是 schema 与诊断（新 `JCC4036+`）
   要设计，且必须先在 Composition/Engine/CLI 三个编译单元验证解析。
2. **实例注册的窄版本**：允许 YAML 引用「已构建的静态单例」或 `Options.Create` 的常量来源，
   改动小、风险低，但覆盖面有限。

不建议做的事：把 `AddEnvSwitch` 的分支搬回宿主入口（等于把组装重新散进 C#）；
把测试用 `TestPipelineRegistration` 迁进清单（测试容器与宿主装配语义不同）。

## 七、踩过的坑（下次别重犯）

1. **`Lazy<T>` 值重载 = 立即求值**。`new Lazy<T>(sp.GetRequiredService<T>())` 会立刻构造 `AgentWorktreeService`，
   而它的 `IEnumerable<IWorktreeCreateMiddleware>` 里 `WorktreeConfigMiddleware` 等又依赖同一个 Lazy
   → 无限递归 → 插件 Actor 消费线程卡死（`Loaddream` / `Loadcode-index` 报 10s `ActorAskDeadlockException`，
   `jcc -p hi` 永不退出）。必须写 `new Lazy<T>(() => sp.GetRequiredService<T>())`。
   排查手段：`dotnet-dump collect` + `dotnet-dump analyze -c "clrstack -all"`，栈里能直接看到工厂帧重复。
2. **场景条目重复注册**：带 `scenarios:` 的 `factory:` 条目只进场景入口；宿主既调全量入口又调场景入口会重复注册，
   判定办法是看生成文件里同一 `PartId` 是否出现两次。
3. **工厂参数就是服务契约**：`factory:` 的参数类型必须已注册（可选参数也按必填处理），否则解析时抛
   `InvalidOperationException`。同一方法名有多个合法重载会报 `JCC4034`，请改成唯一签名。
4. **`Verify-*.py` 参数**：是 `--dump <json>`，不是把 json 当 exe 路径传；直接传 json 会 `WinError 193`。
5. **两个 `dotnet test` 并行会抢 `Testing.Common.dll`**（`CS2012`）。测试串行跑。
6. **`jcc` 不在 PATH**：用 `.\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`，`gh` 子命令同理。
7. `jcc gh pr checks <n> --watch` 会跑很久（本次约 20 分钟），放后台等通知，不要反复 `--refresh` 轮询。
8. **「drain 30s 竞态」结论作废（2026-12-05 实测纠正）**：`jcc -p hi` 首跑 30s 与 Dream 无关。
   `JCC_DEBUG_TIMING=1` 真机打点：`DrainBackgroundWorkAsync: 3ms`、`Program.Main: 4720ms`；
   401 失败路径不会触发 stop hook，`_inFlight` 恒为 `null`。
   真正的 30s 来自 **hub 物化复制**：每次编译后指纹变化，`ResolveHubLaunchPath` 会新建
   `%LOCALAPPDATA%\jcc\hub\{指纹}\` 并复制 461 个文件 / 203.5MB（实测目录创建时刻 = 首跑时刻），
   叠加冷 JIT 后为 33.08s；第 2–10 次稳定 2.4–4.9s。属开发期一次性成本，不在验收 60s 内失败，
   不要再去改 drain 预算。
   **已修（2026-12-05，§十）**：改为「未变文件建硬链接、只复制变化文件」，物化 1098ms → **52ms**
   （硬链接 457 / 复制 4），首跑 26.8s → **5.3s**。同时修掉「递归删除被占用副本会删一半」的隐患。

## 八、待确认/遗留

- 批次⑧已通过 PR #866 squash 合并（CI 22 绿）；批次⑨基于用户 rebase 后的 `main`（含 #867/#868）。
- 台账、ADR 0182 §6/§8、ADR 0183、ADR 0184 已更新到批次⑨（数值与证据见第四节、各自 §6）。
- 已澄清：所谓「30s drain 竞态」不成立，首跑 33s 是 hub 物化 + 冷启动（§七 第 8 条）。
- 剩余 **67** 处手写注册里，可继续收口的只剩「捕获宿主参数 / 构造副作用 / 子系统自有入口」，
  按 ADR 0183 的「不迁边界」保留，不再逐批迁移。

## 九、批次⑨：`envSwitch:` 进清单（2026-12-05）

按 §六 路线 1 落地，ADR 见 [0184](../../implemented/adr/component_strategy/0184-env-switch-in-yaml.md)。

| 项 | 内容 |
|---|---|
| 机制 | 清单新增 `envSwitch:` / `envValue:` / `whenMatch:` / `whenMiss:`；生成器输出 `EnvSwitchRegistrar.Select<TService>`，未命中且无 `whenMiss` 时返回 `null` 并由装配循环跳过 |
| 迁移 | 8 处 `AddEnvSwitch`：`IFileSystem`、`IKvStoreLeaseFactory`、`IHttpClientProvider`、`INotificationService`、`ITaskService`、`IClockService`、`IProcessService`、`IConsoleOutput` |
| 零件 | 新增 `Core.DependencyInjection.EnvSwitchParts`（14 个静态工厂，返回服务接口类型） |
| 删除 | `ServiceRegistration.CoreServices.cs` 的 6 个 `internal` 切换方法（HttpClientProvider / Notification / TaskService / Clock / Process / ConsoleOutput）及 `AddFileOperationServices` 内 2 处调用 |
| 保留手写 | `TransportMode` 分支（宿主参数）、韧性层（构造参数）、浏览器自动化（反向判定），原因见 ADR 0184 §3 |
| 台账 | 仍 84 处（`AddEnvSwitch` 不计入该口径）；收益是清单可读与运行期分支单一化 |
| 目录/分类 | `services` 889 → 897；`typed` 基线 1017 → 1025（`--write`） |
| 验收 | `Build-AllDomains` 全部通过；`jcc -p hi` 默认与 `JCC_FILE_SYSTEM_MODE=InMemory` 均 exit=10 且无解析失败；`Verify-PartCatalog` 897；`Composition.Tests` 1205、`Pipelines.Tests` 84；`Run-Acceptance.ps1 -NoGif` 默认 60s 得 `PASS=42` |

## 十、收尾：清掉剩余遗留（2026-12-05）

| 项 | 处理 | 验证 |
|---|---|---|
| `envSwitch` + `scenarios:` 是未执行的死路径 | 生成器直接报 `JCC4036`（场景条目只进场景入口，与完整宿主互斥），删除生成端场景分支；ADR 0184 同步 | 全仓编译通过 |
| `INotificationService` / `ITaskService` 的命中分支未验 | `Composition.Tests` 新增 3 个契约测试，走生成器产出的真实 `AddJoinCodeCompositionAutoRegisteredServices`，分别断言 Console 命中、默认回落、Memory 命中 | `ManifestEnvSwitch` 3/3 通过 |
| 同类「固定 `Task.Delay` 后断言」 | 临时脚本扫出 176 处，逐条看语义：绝大多数是「延迟后断言未发生」的负向用例。实际有竞态的是异步 Actor 消费的正向断言，已改 7 处（`GuardianJournalIntegrationTests` 5 + `LoopDiagnosticJournalAdvancedTests` 2）为轮询等待 | 两个测试类连跑 2 轮 14/14 |
| 首跑 33s | 见 §七 第 8 条：增量物化 + 占用判定 | 物化 52ms；`jcc -p hi` 5.3s；exit=10 |
| Engine 宿主 3 处 | `HousekeepingModule` 两条 `AddHostedService` 工厂改由 `engine.yaml` 的工厂零件声明（`service: Microsoft.Extensions.Hosting.IHostedService`）；`SlashCommandModule` 的 `ChatCommandRegistry` 构造内注册改为 `EngineParts.CreateChatCommandRegistry` 零件 | 台账 76 → 73；生成代码含 3 条描述符；全仓编译通过；真机 exit=10；验收 PASS=42 |
| 韧性层 2 处 | `IResilientHttpClientProvider` 的两个运行期分支改为 `di.yaml` 的 `envSwitch`（`JCC_RESILIENCE_ENABLED=0` 命中零重试工厂，其余走默认策略工厂）；删除 `RegisterResilientHttpClientProviderSwitch` 及其调用 | 台账 82 → 76；`ManifestEnvSwitch` 5/5；真机默认与 `JCC_RESILIENCE_ENABLED=0` 均 exit=10 |
| `AddEnvSwitch` 辅助 3 处 | 8 处切换迁完后只剩测试在用，两个重载删除；两个韧性测试改为走生成器产出的真实装配入口 | Composition.Tests 全绿 |
| `Options.Create(config)` 1 处 | 改由 `CoreParts.CreateWorkflowOptions(WorkflowConfig)` 声明进 `di.yaml`（`service/IOptions<WorkflowConfig>`） | 生成注册可解析，宿主真机 exit=10 |
| `TransportMode` 2 处 | 查调用方：`AddTransportServices` / `AddStdioTransport` / `AddSseTransport` / `AddAllTransports` 全仓零调用，不是宿主参数分支而是死扩展。删除生产端与测试端重复定义（两文件归档 `.xxx`），4 处 `GlobalUsings` 同步移除；`IAgentTransport` 两个实现保留 | 台账 84 → 82；全仓编译通过；`Transport.Impl.Tests` 218 通过；`jcc -p hi` exit=10；验收 PASS=42 |

## 十一、批次⑫：CLI / Dream 宿主装配收口（2026-12-05）

| 项 | 处理 | 验证 |
|---|---|---|
| `CliModule` 3 处 | `ChatCommandRegistry` / `ICmdMap` / `CommandServices` 的装配 lambda 收进 `JoinCode.App.Modules.CliParts`，由 `services/cli.yaml` 的 `factory:` 条目声明；`CliModule` 只保留场景入口。CLI 是 exe，生成器按「声明类型所在程序集」过滤，条目只落进 `AddJccAutoRegisteredServices`（`CliRegistrationModule` 调用） | 生成代码含 3 条描述符；真机 exit=10 |
| `PipeModule` 1 处 | `BridgePipeHostedService` 改由 `cli.yaml` 的 `bridge-pipe` 场景 + `service: Microsoft.Extensions.Hosting.IHostedService` + `CliParts` 工厂声明；`RegisterPipeServices` 只做场景调用，保留 PipeModule 的加载顺序 | 生成代码 `case "bridge-pipe"` 命中；`jcc bridge_serve` 空 stdin 退出 0 并输出 `session_info` |
| `ActiveRuntimeClock` 1 处 | `ServiceRegistration.Bridge` 的 lambda 改由 `di.yaml` 的 `CoreParts.CreateActiveRuntimeClock()` 声明 | 生成代码含描述符；真机 exit=10 |
| Dream 插件容器 1 处 | 独立 ServiceProvider 的 `PhysicalFileSystem` 改由 `dream.yaml` 的 `dream-core` 场景 + `DreamParts.CreatePhysicalFileSystem()` 声明（主容器 misc_io 切换对插件容器不可见，注释已写明） | `Dream.Tests` 220 通过；生成代码含场景条目 |
| 保留手写（本批复核） | `CliModule` 的 `CommandServices` 之所以能迁，是因为初始化只依赖容器；`llm/core`、`EngineApplicationBuilder`、`ApplicationBuilder`、`SDK`、`Vault`、`TUI`、`PluginServiceRegistration` 仍捕获宿主参数、自建容器或构造后副作用，按 ADR 0182/0183 不迁 | — |
| 台账 | 73 → 67（composition DI 5→4、dream 10→9、其余 19→15） | `Scan-ManualServiceRegistrations.py` 67/67 |
| 目录/分类 | `services` 897 → 900（+`IActiveRuntimeClock` 等清单声明）；`typed` 基线 1025 → 1036（`--write`） | `Verify-PartCatalog` 900；`Verify-ServiceClassification` 1036 |
| 验收 | `Build-AllDomains` 全部通过；`jcc -p hi` exit=10；`Composition.Tests` 1205、`Pipelines.Tests` 84、`Dream.Tests` 220、`Host.Tests SlashCommandModuleTests` 3；`Run-Acceptance.ps1 -NoGif` `PASS=42` | 全部通过 |
