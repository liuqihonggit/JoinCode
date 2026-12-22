# ADR 0184 — 环境切换声明进服务清单（`envSwitch:`）

> 根因：ADR 0182/0183 把「怎么造」全部收进 YAML 之后，仍有一类装配留在 C#：按环境变量在运行期二选一的实现。它们由 services.AddEnvSwitch<T>(JccEnvVar.X, "Mode", alt, dflt) 表达，读 Core.DependencyInjection.ServiceRegistration.CoreServices.cs 看不到「默认是谁、替代是谁」，只看到一串 lambda；而清单（services/*.
> 触发条件：涉及「环境切换声明进服务清单（envSwitch:）」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-05 落地：机制 + 8 处迁移，验收见 §6）
- 日期：2026-12-05
- 关联：[0180](0180-service-manifest-yaml-single-truth.md)（服务装配 YAML 唯一真相）· [0182](0182-yaml-assembly-factory-instance.md)（factory/instance 表达式零件）· [0183](0183-factory-method-parameters-from-di.md)（工厂参数由 DI 解析）
- 前置：`modules/abstractions/infrastructure_configuration/EnvSwitchRegistrar.cs`（`AddEnvSwitch` 两种重载）

## 1. 背景

ADR 0182/0183 把「怎么造」全部收进 YAML 之后，仍有一类装配留在 C#：
按环境变量在运行期二选一的实现。它们由 `services.AddEnvSwitch<T>(JccEnvVar.X, "Mode", alt, dflt)` 表达，
读 `Core.DependencyInjection.ServiceRegistration.CoreServices.cs` 看不到「默认是谁、替代是谁」，
只看到一串 lambda；而清单（`services/*.yaml`）里同一个服务还写着 `type:` 的默认实现，
两处真相并存。

`AddEnvSwitch` 的行为固定为三条：

1. 读环境变量，值与 `altMode` 忽略大小写比较；
2. 命中 → 注册替代实现，未命中 → 注册默认实现（第二重载不带默认，未命中即不注册）；
3. 两条分支都经 `TraceFactory` 写 `JCC_DI_TRACE` 日志。

## 2. 决策

**D1：清单新增 `envSwitch:` 声明，分支实现仍是 C# 工厂零件。**

```yaml
- id: service/IFileSystem
  envSwitch: FileSystemMode              # JccEnvVar 成员名（不是环境变量字面量）
  envValue: InMemory                     # 命中值，忽略大小写
  whenMatch: Core.DependencyInjection.EnvSwitchParts.CreateInMemoryFileSystem
  whenMiss: Core.DependencyInjection.EnvSwitchParts.CreatePhysicalFileSystem   # 可省略
  lifetime: singleton
```

- `envSwitch` 与 `type:` / `factory:` / `instance:` 互斥（同一条目只写一种声明）。
- `whenMatch` 必填，`whenMiss` 可省略；**省略 = 未命中不注册**，由清单里同 id 的 `type:` 条目提供默认实现
  （与第二个 `AddEnvSwitch` 重载的语义一致）。
- 两个分支的写法与 `factory:` 完全一致：静态方法，参数由 DI 解析（ADR 0183）。
- **不支持 `scenarios:`**：场景条目只进场景入口、不进完整宿主装配，而 `envSwitch` 的使用方都在完整宿主里，
  写了也无法生效。出现 `scenarios:` 直接报 `JCC4036`，不做静默降级。
- 服务类型推导与 `factory:` 一致：优先 `service:`，否则取 `whenMatch` 返回类型，
  且短名必须等于 `id` 去前缀；`whenMiss` 若存在，返回类型短名也必须相同。

**D2：命中判定与 DI Trace 由运行期助手统一负责，生成代码不复制分支逻辑。**

`EnvSwitchRegistrar.Select<TService>(envVar, matchValue, serviceName, matchFactory, missFactory)`
返回 `ServiceDescriptor?`：命中/未命中按 D1，两条分支都经既有 `TraceFactory` 打点；
未命中且没有默认工厂时返回 `null`。

生成器产出：

```csharp
("service/IFileSystem", global::Infrastructure.Configuration.EnvSwitchRegistrar.Select<global::IO.FileSystem.IFileSystem>(
    global::JoinCode.Abstractions.Configuration.AppData.JccEnvVar.FileSystemMode,
    "InMemory", "IFileSystem",
    static sp => global::Core.DependencyInjection.EnvSwitchParts.CreateInMemoryFileSystem(),
    static sp => global::Core.DependencyInjection.EnvSwitchParts.CreatePhysicalFileSystem(sp.GetRequiredService<global::IO.FileSystem.PhysicalFileSystem>()))),
```

描述符数组元素类型因此改为 `(string PartId, ServiceDescriptor? Descriptor)`，装配循环跳过 `null`。

**D3：诊断新增两条，编号接续 `JCC4036`/`JCC4037`。**

- `JCC4036`：`envSwitch` 声明不完整（缺 `envValue` / `whenMatch`）或与其它声明字段并存。
- `JCC4037`：`envSwitch` 指定的 `JccEnvVar` 成员不存在，或两个分支返回的服务类型不一致。
- 分支工厂的签名错误仍报 `JCC4034`，`id` 与服务类型不匹配仍报 `JCC4035`（复用，不另立编号）。

**D4：运行期白名单与零件目录同步承认 `envSwitch`。**

- `ServicePartsLoader` 接受 `envSwitch` / `envValue` / `whenMatch` / `whenMiss` 四个字段（未知字段仍 fail-closed），
  并把条目视为「已由编译期校验的表达式条目」。
- `PartCatalogGenerator` 用服务类型登记目录条目（与 `factory:` 同口径）。
- `Verify-ServiceClassification.py` / `Verify-PartCatalog.py` 的「带注册声明」判定加入 `envSwitch:`。

## 3. 迁移范围

本批只迁 Composition 层 8 处 `AddEnvSwitch`：

| 服务 | 环境变量 | 命中实现 | 未命中 |
|---|---|---|---|
| `IFileSystem` | `FileSystemMode` | `InMemoryFileSystem` | `PhysicalFileSystem` |
| `IKvStoreLeaseFactory` | `FileSystemMode` | `InMemoryKvStoreLeaseFactory` | `PithosKvStoreLeaseFactory` |
| `IHttpClientProvider` | `HttpMode` | `MockHttpClientProvider` | `DefaultHttpClientProvider` |
| `INotificationService` | `NotificationMode` | `ConsoleNotificationService` | 不注册（沿用清单默认） |
| `ITaskService` | `TaskServiceMode` | `TaskService` | 不注册（沿用清单默认） |
| `IClockService` | `ClockMode` | `FakeClockService` | `PhysicalClockService` |
| `IProcessService` | `ProcessMode` | `NoOpProcessService` | `PhysicalProcessService` |
| `IConsoleOutput` | `ConsoleMode` | `NoOpConsoleOutput` | `PhysicalConsoleOutput` |

不迁边界：

- ~~`TransportMode` 分支（`transport_impl/dependency_injection/ServiceRegistration.cs`）~~：
  原本判定为「键是宿主传入的构造参数」。2026-12-05 复核发现该扩展全仓零调用（生产与测试都没有），
  已作为死代码归档，不再属于不迁边界。
- 韧性层开关（`JCC_RESILIENCE_ENABLED` 影响构造参数而非实现类型）与浏览器自动化
  （`≠Puppeteer` 的反向判定 + 无默认注册）：`envSwitch:` 的「等于命中值」语义表达不了，继续手写。
- 测试宿主里直接调用 `AddEnvSwitch` 的用例（验证机制本身，保留 API）。

## 4. 影响与风险

- 注册顺序：表达式条目在生成代码里排在类型条目之后，因此 `envSwitch` 必然覆盖同 id 的 `type:` 默认实现，
  与原先「`AddInfrastructureServices` 后注册 wins」一致。
- 服务类型必须能被 Composition 编译单元看见（工厂零件放在 `Core.DependencyInjection`）。
- 零件目录新增条目会抬高 `serviceCount`；`service-classification-baseline.txt` 需同步 `--write`。

## 5. 验收判据

- 生成代码对 `whenMiss` 省略的条目只产生「命中才注册」；`null` 描述符被装配循环跳过。
- 写错 `envSwitch` 成员名 / 缺 `whenMatch` / 与 `type:` 并存 → 编译期 `JCC4036`/`JCC4037`。
- `jcc -p hi` exit=10，无 `No service for type`。
- `JCC_FILE_SYSTEM_MODE=InMemory` 与默认两种真机运行都能解析 `IFileSystem`。
- `Verify-PartCatalog` / `Verify-ServiceClassification` / `Scan-ManualServiceRegistrations` 全绿。
- `Run-Acceptance.ps1 -NoGif` PASS 数不回退。

## 6. 落地记录（2026-12-05）

| 项 | 内容 |
|---|---|
| 清单解析 | `ServiceManifestYaml.Part` 新增 `EnvSwitch` / `EnvValue` / `WhenMatch` / `WhenMiss` 四个字段 |
| 生成器 | `BuildEnvSwitchRegistration` + `TryResolveFactoryExpression`（与 `factory:` 共用签名规则）；`GenerateRegistrationCode` 描述符数组改为 `(string, ServiceDescriptor?)` 并跳过 `null`；`scenarios:` 报 `JCC4036`（不支持场景化切换） |
| 运行期 | `EnvSwitchRegistrar.Select<TService>`（`ServiceDescriptor?`，经 `TraceFactory` 打点，支持 lifetime） |
| 零件目录 | `PartCatalogGenerator.TryCreateEnvSwitchEntry` 以服务类型登记；两个 Verify 脚本把 `envSwitch:` 计入「有注册声明」 |
| 白名单 | `ServicePartsLoader` 承认四个新字段（未知字段仍 fail-closed） |
| 工厂零件 | 新增 `modules/composition/composition/dependency_injection/core/EnvSwitchParts.cs`（14 个静态方法，返回服务接口类型） |
| 迁移 | 删除 `ServiceRegistration.CoreServices.cs` 6 个 internal 切换方法与 `AddFileOperationServices` 中 2 处 `AddEnvSwitch`；对应 `services/*.yaml` 新增 8 条 `envSwitch:` 条目；测试改为覆盖 `EnvSwitchRegistrar.Select` |
| 台账 | `Scan-ManualServiceRegistrations.py` 仍为 84 处（`AddEnvSwitch` 本来不计入该口径，收益是 YAML 可读性而非计数） |

验收证据：

| 判据 | 实测 |
|---|---|
| 全仓编译 | `Build-AllDomains.ps1` 全部 `True`，末行「全部通过」 |
| 真机（默认分支） | `jcc -p hi` exit=10，无 `No service for type` / `ActorAskDeadlockException` |
| 真机（命中分支） | `JCC_FILE_SYSTEM_MODE=InMemory` 时 exit=10，无解析失败；7 个环境变量全开时同样 exit=10 |
| `--dump-nodes --json` | `services=897`（+8，对应 8 条 envSwitch 目录条目） |
| `Verify-PartCatalog.py` | `[OK] nodes=258 services=897 consumers=120` |
| `Verify-ServiceClassification.py` | `typed=1025 baseline=1025`（已 `--write`） |
| `Scan-ManualServiceRegistrations.py` | `合计: 84 处 / 台账登记 84 处` |
| 单测 | `Composition.Tests` 1197 通过、`Pipelines.Tests` 84 通过 |
| `Run-Acceptance.ps1 -NoGif` | `PASS=42 FAIL=0 SKIP=0`（默认 60s 超时，未放大） |

未验证路径：`whenMiss` 省略的条目（`INotificationService` / `ITaskService`）在命中条件下的实现替换只用单元测试覆盖了
`Select` 返回值，未在真机断言具体类型；两者命中分支不改变启动/退出行为，风险低于文件系统与时钟分支。

## 7. 后续（2026-12-05，第二轮收口）

- **韧性层已迁移**：`IResilientHttpClientProvider` 两分支改由 `di.yaml` 的 `envSwitch` 声明
  （`JCC_RESILIENCE_ENABLED=0` 命中零重试工厂，其余命中默认超时+重试+熔断工厂）。§3「韧性层继续手写」作废。
- **`AddEnvSwitch` 已删除**：8 处迁移后它只剩测试在用，两个重载连同测试调用一并移除；
  运行期切换现由生成器调用 `EnvSwitchRegistrar.Select` 承担。§3「测试宿主保留 API」作废。
- 浏览器自动化仍是反向判定 + 无默认注册，继续手写。
- 台账 84 → 82（删 transport 死扩展）→ 76（本次：韧性 2 + 辅助 3 + `Options.Create(config)` 1）。

<!-- 🤖 Auto Decision: 2026-12-05 -->
<!-- 决策: `envSwitch` 字段用扁平四键（envSwitch/envValue/whenMatch/whenMiss），不引入嵌套 YAML 块 -->
<!-- 原因: 现有解析器是单层 key:value，扁平键零解析风险；命中/默认两分支已覆盖全部 8 处迁移 -->
<!-- 替代方案: 嵌套 envSwitch: {key, value, then, else}（可扩展多分支，但要重写解析器缩进模型，收益不足，暂不采用）-->
<!-- 验证: 全仓编译通过；services=897；Composition.Tests 1197；验收 PASS=42 ✅ -->
