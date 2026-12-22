# ADR 0181 — 手写 DI 的保留边界：清单只声明类型装配

> 根因：ADR 0180 把「实现类型 → 服务类型 + 生命周期 + 场景」收进 resources/composition/services/*.yaml，[Register] 特性已清零。交接文档记录剩余 153 处 services.Add*（Scan-ManualServiceRegistrations.py --json 口径），并要求在扩展清单表达力（如 factory: / instance:）与保留手写之间做决策。本 ADR 给出逐行复核后的边界。
> 触发条件：涉及「手写 DI 的保留边界：清单只声明类型装配」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-04 落地：6 处迁移 + 5 处口径修正，台账 153 → 142，`Run-Acceptance` PASS=42 FAIL=0）
  · **D1 被 [0182](0182-yaml-assembly-factory-instance.md) 取代**（扩展 `factory:` / `instance:`，YAML 声明组装、C# 只做零件）；D2–D5 继续有效
- 日期：2026-12-04
- 关联：[0180](0180-service-manifest-yaml-single-truth.md)（服务装配 YAML 唯一真相）· [0179](0179-service-partid-single-source.md)（服务 partId 单一规则）
- 前置：`docs/proposed/task/交接-服务装配迁移剩余任务.md` 第六节（144 处工厂委托待决策）

## 1. 背景

ADR 0180 把「实现类型 → 服务类型 + 生命周期 + 场景」收进 `resources/composition/services/*.yaml`，`[Register]` 特性已清零。
交接文档记录剩余 153 处 `services.Add*`（`Scan-ManualServiceRegistrations.py --json` 口径），并要求在扩展清单表达力（如 `factory:` / `instance:`）
与保留手写之间做决策。本 ADR 给出逐行复核后的边界。

## 2. 逐行复核（153 处，2026-12-04）

| # | 类别 | 数量 | 代表位置 | 能否由清单声明 |
|---|---|---|---|---|
| 1 | 纯类型注册（漏网） | 6 | `dream/dependency_injection` 4、`CoreServices.cs:72`（IKvStore）、`hands/.../ServiceRegistration.cs:14` | ✅ 已迁移（§5） |
| 2 | 生成器源码里的输出字符串 | 5 | `AotHandlerRegistryGenerator.cs:189,193`、`McpToolDispatchGenerator.cs:675`、`ServiceRegistrationGenerator.cs:441,564` | ❌ 不是手写装配，属口径误计 |
| 3 | 测试管道 / 独立 app 自建容器 | 31 | `TestPipelineRegistration.cs` 24、`dream/core/pipeline/app/Program.cs` 7 | ❌ 容器不由宿主装配入口构建 |
| 4 | 运行期条件分支 | 2 | `transport_impl/.../ServiceRegistration.cs:12-13`（按 `TransportMode` 选实现） | ❌ 场景粒度是「容器」不是「运行模式」 |
| 5 | 派生配置（从 `WorkflowConfig` / `IOptions` 取字段并加工） | ~55 | `ServiceRegistration.Bridge.cs:30-43`、`ServiceRegistration.Mcp.cs:40-56`、`CoreServices.cs:76,99` | ❌ 必须执行代码，清单不承担表达式求值 |
| 6 | 管道组装（`PipelineBuilder` 链式顺序即语义） | ~25 | `DataDrivenPipelineComposition.Registration.cs`、`ServiceRegistration.Bridge.cs:100-179` | ❌ 装配顺序是配置本身，不是类型映射 |
| 7 | 别名 / 装饰器 / `Lazy` / `Options.Create` | ~10 | `CliModule.cs:20`、`ServiceRegistration.Bridge.cs:54,58-59`、`agents/...:14` | ❌ 一个实例多身份，不是类型映射 |
| 8 | 现成实例 / 静态成员（依赖运行时局部量） | ~10 | `ApplicationBuilder.cs:96,114`、`EngineApplicationBuilder.cs:42-44`、`hands:14` 之外实例 | ❌ 值来自命令行/环境变量折算 |
| 9 | 独立容器专属装饰逻辑 | ~9 | `SubAgentStallDefenseExtensions.cs`（构造后 `Start()`） | ❌ 构造带副作用 |

## 3. 决策

**D1：清单只声明「类型装配」，不扩展 `factory:` / `instance:` 字段。**

条目可表达的范围保持 ADR 0180 §2 定义：`id` + `type` + 可选 `lifetime` / `service` / `scenarios`。

**D2：可迁入清单的充分条件（三条必须同时成立）。**

1. 注册能等价改写成 `Add{Lifetime}<服务类型, 实现类型>()`（宿主服务为 `AddHostedService<实现>()`）；
2. 实现类型在承载该注册的程序集编译单元可见；
3. 不携带派生、条件、别名或构造副作用语义。

不满足任一条即保留手写，并在 `resources/composition/manual-services.yaml` 台账登记原因类别。

**D3：台账是「命令式注册」的唯一清单，只减不增。**

新增手写注册必须同步抬 `total`（门禁 `Scan-ManualServiceRegistrations.py` 直接红）。

**D4：台账口径修正——生成器源码中的注册输出字符串不计入。**

`modules/generators/**` 里 `sb.AppendLine($"...services.AddSingleton...")` 是**生成代码的模板**，不是宿主装配；
把它计入手写台账会让「只剩多少处待收口」失真。扫描器跳过以 `sb.AppendLine(` 开头的行。

**D5：每批迁移走完整闭环。**

编译 → 真机 `jcc -p hi`（exit=10）→ `--dump-nodes` / 三个门禁 → 台账下调 → commit；批内不混入无关改动。

## 4. 否决的备选方案

**A. 扩展 `factory:` / `instance:` 字段。**
复核后真正能落地的只有 4 处：`ClockSeam.Current`（CLI/Engine 各 1）、`ClockServiceFactory.Create()`、`NodeRegistry.Build(sp)`。
成本要动三处核心（清单解析器、注册生成器、运行期 `ServicePartsLoader` 白名单）加编译期诊断与门禁；
更关键的是它把清单变成「可以写任意表达式」的脚本入口——后续每省略一段代码就新增一个字段，清单的只读可审计性随之丧失。
收益 4 处、代价是长期表达力膨胀，不划算。

**B. 把 lambda 主体抽成静态工厂方法，再由清单引用。**
这些 lambda 捕获宿主方法参数（`WorkflowConfig config`、`ProviderConfig providerConfig`、`CommandLineOptions options`、`IFileSystem fs`），
静态方法拿不到；要么把参数改造成服务（改变解析时序），要么把参数继续透传（等于只换了书写位置）。两种都不满足 D2 第 3 条。

**C. 用 `scenarios:` 表达运行期条件分支。**
场景描述「哪个容器需要它」，`TransportMode.Stdio/Sse` 是同一容器内的运行期选择；ADR 0180 §2.7 已给出否决理由，本 ADR 沿用。

## 5. 本批迁移（纯类型注册 6 处）

| 服务 | 清单 | 原手写位置 |
|---|---|---|
| `IChatCompletionClient` | `dream.yaml`（`dream-core`） | `services/dream/.../ServiceRegistration.cs:79` |
| `ISessionScanner` | `dream.yaml`（`dream-core`） | 同文件 `:81` |
| `IDreamTaskPersistence` | `dream.yaml`（`dream-core`） | 同文件 `:85` |
| `ConsolidationLock` | `dream.yaml`（`dream-core`） | 同文件 `:89` |
| `IKvStore` | `misc_io.yaml` | `composition/.../ServiceRegistration.CoreServices.cs:72` |
| `VcrOptions` | `hands.yaml` | `hands/.../ServiceRegistration.cs:14` |

不迁移且理由已定：`IFileSystem`（dream 插件容器）保留手写——`misc_io.yaml` 已有同 `id` 条目，重复 `id` 落进零件目录会变成两条不同实现的同名零件；
`ActiveRuntimeClock` 保留手写——改为类型注册会被 DI 注入宿主注册的 `TimeProvider`（测试时钟接缝），与本处「显式系统时钟」的语义不同。

## 6. 验收判据

- `dotnet build modules/apps/cli/JoinCode.csproj -c Debug` 0 错误 0 警告；Dream 项目单独编译通过；
- 真机 `jcc -p hi` 退出码 10（`--dump-nodes --json` 可读）；
- `Verify-PartCatalog.py` / `Verify-ServiceClassification.py` / `Scan-ManualServiceRegistrations.py` 全绿；
- 台账 `total` 153 → 142（§2 第 1、2 类合计 11 处）；
- `Run-Acceptance.ps1` PASS 数与迁移前一致（不允许回退）。

## 7. 落地记录（2026-12-04）

| 判据 | 实测 |
|---|---|
| CLI 编译 | `0 个警告 0 个错误` |
| Dream 全量重建 | `0 个警告 0 个错误`（生成器重扫 dream.yaml） |
| 真机 `jcc -p hi` | `exit=10`（dummy key，401 属预期） |
| `--dump-nodes --json` | `services=855`（IKvStore / VcrOptions 进入零件目录） |
| `Verify-PartCatalog.py` | `[OK] 零件目录一致: nodes=258 services=855 consumers=120` |
| `Verify-ServiceClassification.py` | `typed=960 serviceIds=592 baseline=960` |
| `Scan-ManualServiceRegistrations.py` | `合计: 142 处 / 台账登记 142 处` |
| `Run-Acceptance.ps1 -NoGif` | `PASS=42 FAIL=0 SKIP=0`（与迁移前一致） |
