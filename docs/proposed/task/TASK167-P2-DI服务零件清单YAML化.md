# TASK167 — P2 DI 服务零件清单 YAML 化
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 总纲：[TASK164](TASK164-零件化总纲-零件目录与YAML单一装配.md) · 前置：[TASK165 P0](TASK165-P0-零件目录基座与Profile分片.md) 已合并
> **定位**：把约 965 处 `[Register]` 变成可观测、可禁用、可覆盖生命周期的服务零件；消除「DI 真装配 / 节点表旁路」两套事实。
> **策略**：默认全开 + YAML 只写例外，避免一次性重写 965 处特性。

## 1. 一页速览

| 项 | 内容 |
|---|---|
| 目标 | 每个 `[Register]` 服务有稳定 `service/{InterfaceName}` partId；YAML 可 disable/lifetime 覆盖；未分类服务数可观测并逐域下降 |
| 非目标 | 不重写 `AddCoreServices` 等显式注册函数（列为 manual，单列台账）；不改节点契约；不动工具/命令 |
| 前置事实 | `[Register]` 定义：[RegisterAttribute.cs](file:///d:/project/w1/modules/abstractions/abstractions_primitives_attributes/src/RegisterAttribute.cs)；生成器：[ServiceRegistrationGenerator.cs](file:///d:/project/w1/modules/generators/mcp_tool_dispatch_generator/ServiceRegistrationGenerator.cs)；生成入口 `Add{Assembly}AutoRegisteredServices`；装配入口 `AddWorkflowServices`：[ServiceRegistration.cs](file:///d:/project/w1/modules/composition/composition/dependency_injection/core/ServiceRegistration.cs#L11-L90) |
| 独占文件 | 生成器 `ServiceRegistrationGenerator.cs`、`resources/composition/services/`、`modules/composition/composition/dependency_injection/core/ServiceRegistration.cs`（仅插入策略加载） |
| 验收 | 外部 YAML 禁用一个插件服务 → 真机启动且功能消失；禁用关键服务 → 启动 fail-closed；注册数与 dump 一致；Test 宿主全绿 |

## 2. 设计

### 2.1 服务零件 ID

- **ADR 0179 统一口径**（2026-12-04 落地）：`partId` 只表达「一个可开关的能力单元」。
  - 普通接口：`partId = "service/" + 接口短名`，与实现数量、所在程序集无关；多实现共享一个开关。
  - `IHostedService`：`partId = "service/" + 实现短名`（它没有消费契约）。
  - 目录（`PartCatalogGenerator`）与运行期（`ServiceRegistrationGenerator`）使用同一规则；
    不再做「多实现追加实现名」，也不再做 `service/{Namespace}.{ShortName}` 消歧 ——
    不同命名空间的接口同名会撞 ID，由诊断 `JCC4021`（Error）在编译期拦截，改实现命名或拆接口。
- 生命周期取 `[Register]` 参数；YAML 可覆盖为 `singleton|scoped|transient`。

### 2.2 策略对象（AOT 安全）

在 `abstractions_primitives_attributes`（或 P0 的 `Parts` 命名空间）新增：

```csharp
public static class ServicePartPolicy {
    public static bool IsLoaded { get; private set; }
    public static void Load(ServicePartDocument document);   // 启动期调用一次
    public static bool IsEnabled(string partId);             // 未加载/未列出 → true
    public static ServiceLifetime? LifetimeOverride(string partId);
    public static IReadOnlyList<string> Unclassified(IEnumerable<string> allPartIds);
}
```

- **未加载默认全开**：测试宿主、旧入口零改动仍绿。
- 加载后：`parts[{id, enabled, lifetime, reason}]` 精确匹配；`default: enabled|disabled`。
- 非法 schema/未知 lifetime/重复 id → 抛 `InvalidOperationException`，消息含 `[COMPOSE]` 与文件行号（fail-closed）。

### 2.3 生成代码注入策略

生成器把每条注册改为：

```csharp
if (ServicePartPolicy.IsEnabled("service/IFoo")) {
    services.AddSingleton<IFoo, Foo>();   // 生命周期按覆盖分支选择
} else if (!ServicePartPolicy.IsExplicitlyDisabled("service/IFoo")) {
    throw new InvalidOperationException(
        "[COMPOSE] 服务零件 'service/IFoo' 被禁用但没有 reason；请在 services/*.yaml 写明原因");
}
```

- 生命周期覆盖：生成 `IsEnabled` + `LifetimeOverride` 的组合分支（三个固定分支，无反射）。
- 每条注册生成一个 `[SERVICE-PART] id=... enabled=...` 打点（JCC_DEBUGLOG=1），用于真机取证与对账。
- 生成器新增诊断：
  - `JCC4021` 服务 partId 重复
  - `JCC4024` `[Register]` 接口类型不是接口/类
  - `JCC4025` 生命周期参数非法

### 2.4 装配入口加载 YAML

在 `ServiceRegistration.AddWorkflowServices` 最前面（构建容器之前）加载一次：

```csharp
ServicePartPolicy.Load(ServicePartDocumentLoader.LoadEmbedded());  // 可被 JCC_SERVICES_DIR 外部覆盖
```

- 内嵌资源：`resources/composition/services/**/*.yaml`（`Composition.csproj` 通配）。
- 外部覆盖：`JCC_SERVICES_DIR`（新增 `JccEnvVar.ServicesDir`），同名文件整体覆盖，新文件新增；目录缺失/解析失败 → fail-closed。
- 加载打点：`[COMPOSE] services loaded=<n> disabled=<n> overrides=<n> source=<embedded|external>`。

### 2.5 manual 注册台账（不假装已覆盖）

`AddCoreServices` / `AddToolServices` / 各插件 `RegisterServices` 里的显式 `services.Add*` 不走 `[Register]`，本波**不重写**，但必须可见：

- 新增脚本 `Scan-ManualServiceRegistrations.py`：静态扫描 `modules/**` 中的 `services.Add(Singleton|Scoped|Transient|HostedService|Singleton<...>)`，输出 `manual-services.json`（类型 + 文件:行号）。
- `resources/composition/services/manual.yaml` 登记每项的 `reason` 与 `owner`；门禁要求「扫描到但未登记」为红。
- 目标：manual 数量只减不增；后续批次逐步迁到 `[Register]` 或明确标注「基础设施手动装配」。

## 3. 施工步骤（小步可编译）

1. **P2a 只读目录**：生成器输出服务零件目录 + `--dump-parts` 服务段 + 打点；**不改注册行为**。验收：注册数量与改动前一致（对比启动日志 `Add...AutoRegisteredServices: N services`）。
2. **P2b 策略空转**：生成代码注入 `IsEnabled`（未加载恒 true）+ 生命周期分支；跑全量测试与真机，确认零行为变化。
3. **P2c 加载 YAML**：`ServicePartPolicy.Load` + 内嵌/外部覆盖 + 门禁；先只登记 1 个可安全禁用的服务做真机实验（如 `service/ITelemetrySink` 或等价）。
4. **P2d 分域分类**：按域（apps/llm/guard/storage/cognition/tools/mcp…）逐批写 `services/*.yaml` 的 disable/lifetime；每批真机启动 + 相关功能冒烟。
5. **P2e manual 台账**：扫描脚本 + `manual.yaml` + 门禁；数字写进 TASK164 §9 台账。

## 4. 验收（纵深防御）

### 4.1 编译与回归

```powershell
dotnet build modules/generators/mcp_tool_dispatch_generator/McpToolDispatch.Generator.csproj -c Debug
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed
dotnet test test/unit/host.tests -c Debug --no-build
dotnet test modules/composition/composition_tests/Composition.Tests.csproj -c Debug --no-build
```

### 4.2 真机开关攻击

| 项 | 操作 | 判据 |
|---|---|---|
| 外部覆盖生效 | `JCC_SERVICES_DIR=.xxx/p2-services`，其中 `telemetry.yaml` 禁用 `service/ITelemetrySink` | `[COMPOSE] disabled=1`；启动成功；`[SERVICE-PART] ... enabled=false`；遥测打点消失 |
| 关键服务禁用 | 禁用 `service/IFileSystem` 或 `service/ISettingsLoader` | 启动 fail-closed，错误含 `[COMPOSE]` 与 partId；不得带病启动 |
| 生命周期覆盖 | 把某 scoped 服务改为 singleton | 启动日志显示覆盖生效；相关测试/功能不回归 |
| 缺 reason | 禁用但 YAML 不写 `reason` | 启动失败并提示补 reason |
| 默认全开 | 删除 `JCC_SERVICES_DIR` | 与基线注册数一致 |
| 资源错误 | `JCC_SERVICES_DIR` 指向不存在目录 | fail-closed，错误含路径与处置 |
| A1/A2 | 启动 `-p hi` | 60s 内退出，退出码与基线一致 |
| GIF | 启动 + 禁用服务后的功能对比 | `.xxx/records/p2-*.gif` 或等价日志 |

### 4.3 对账

- `--dump-parts --json` 的 `serviceCount` == 生成器目录条目数 == YAML 分类数 + 未分类数。
- 启动日志中各 `Add*AutoRegisteredServices: N services` 在「默认全开」时与 P0 基线逐项一致（记录 before/after 表）。
- `manual-services.json` 数量与 `manual.yaml` 登记数一致。

### 4.4 负向实验

1. YAML 写未知 partId → 启动失败并列出最近似 ID（编辑距离或前缀提示）。
2. 同一 partId 两条配置 → 启动失败。
3. 生成器删除一条 `[Register]` → 目录少一项且 `Verify-PartCatalog.py` 报告「YAML 引用无实现」；恢复绿。

## 5. 风险与边界

| 风险 | 处置 |
|---|---|
| 生成代码所在程序集引用不到 `ServicePartPolicy` | 策略类型放最底层抽象；若个别程序集不引用，改为生成 `Func<string,bool>` 注入参数，由装配层传入 |
| 测试宿主未加载策略导致误判 | 未加载=全开；禁止在测试里默认禁用 |
| 禁用关键服务导致难以定位 | `IsExplicitlyDisabled` 与 `IsEnabled` 分离：显式禁用必须带 reason，且启动 fail-closed 而非静默 |
| 显式 `services.Add*` 无法被 YAML 管控 | 明确列入 manual 台账，不宣称已覆盖；后续批次迁移 |
| `[Register]` 数量巨大，一次分类不现实 | 分域批次 + 「未分类数只减不增」门禁 |

## 6. 交付清单

- [x] 服务零件目录生成 + 3 条诊断 + dump 服务段（P0 已产出目录；本波补 `parts.services` 明细）。
- [x] `ServicePartPolicy` + 内嵌/外部 YAML 加载 + fail-closed。
- [x] 生成代码注入策略（默认全开，零行为变更 —— 1217 + 84 测试全绿、启动退出码与基线一致）。
- [x] `resources/composition/services/default.yaml`（机制就位、例外为空）+ `manual-services.yaml` 台账。
- [x] `Scan-ManualServiceRegistrations.py` + 门禁 + 负向实验。
- [x] 真机开关/关键服务/生命周期/资源错误验收（GIF 归 P5，见 §7.5）。
- [x] 回填 §7（P2d 分域分类与 P2 台账数字见 §7.4 / §7.5）。

## 7. 验收结果（施工后回填）

### 7.1 实现口径（与原计划的差异）

| 项 | 计划 | 实际 | 原因 |
|---|---|---|---|
| 服务 partId | `service/{接口短名}`，多实现用 `service/{命名空间}.{短名}` 消歧 | 生成代码**固定** `service/{接口短名}`（无接口时用实现短名）；目录（dump）侧仍保留 `service/{接口}/{实现}` 消歧 | 生成器只扫本程序集闭包，同一接口在不同程序集里可能被判成 1 或 2 个实现，用计数结果当 ID 会让**同一服务的 ID 随编译单元漂移**。固定短名 = 语义稳定（`service/IFoo` 表示「这个接口的全部实现」），YAML 好写、可预测 |
| 生成代码形态 | `if (IsEnabled) { Add... } else if (!IsExplicitlyDisabled) { throw }` | `(PartId, Descriptor)[]` + 单循环：`IsEnabled` → `services.Add(LifetimeOverride ? 重建 : 原描述符)`；禁用走 `NoteDisabledPart` 打点 | 描述符数组原本就是批量注册（1359 次调用），按对加 partId 不改变性能特征；「禁用必须写 reason」在**解析期**就 fail-closed，比在注册点抛更早、更准 |
| 生命周期覆盖 | 三个固定分支 | `WithPartLifetime`：按 `ImplementationType` / `ImplementationFactory` 重建描述符，实例注册原样返回 | 无反射、AOT 友好；`ServiceDescriptor` 没有 `WithLifetime`，只能重建 |
| `JCC_SERVICES_DIR` | 新增 `JccEnvVar.ServicesDir` | 字面量常量（<c>ServicePartsLoader</c>） | 该枚举在 `abstractions_primitives_configuration`，不在本轮文件边界内；已登记为跟进项（§7.5） |
| 加载点 | `AddWorkflowServices` 最前面 | 同 | 必须在任何 `Add*AutoRegisteredServices` 之前 —— 生成代码逐条问策略 |

### 7.2 逐项结果

| 项 | 命令 | 结果 |
|---|---|---|
| 编译/回归 | `Composition.csproj` + 全依赖重编 CLI；`Composition.Tests`、`Pipelines.Tests` | **0 警告 0 错误**；测试 1217 + 84 全绿（串行跑） |
| 默认全开 | 无 `JCC_SERVICES_DIR`，`JCC_DEBUGLOG=1 jcc -p hi` | `[COMPOSE] services loaded=0 files=1 disabled=0 lifetimeOverrides=0 source=embedded`；`exit=10`（与基线一致） |
| 目录对账 | `--dump-nodes --json` | `parts.serviceCount=830` == `parts.services` 明细 830 条；ID 唯一；`Verify-PartCatalog` 绿 |
| 禁用插件服务 | `JCC_SERVICES_DIR=.xxx/p2-services`（禁用 `service/KvStoreTtlCleanupService` + 写 reason） | `loaded=1 files=2 disabled=1 source=external(1 overridden)`；`[SERVICE-PART] disabled=service/KvStoreTtlCleanupService reason=P2 验收…`；启动成功 `exit=10` |
| 禁用关键服务 | 禁用 `service/IFileSystem` | `exit=1`，消息 `[COMPOSE] 服务零件 'service/IFileSystem' 被禁用，但它是启动必需项（原因: …）`，未建容器 |
| 生命周期覆盖 | `service/IContextHierarchy`（scoped）→ `singleton` | `lifetimeOverrides=1`；启动成功 `exit=10`，功能无回归 |
| 缺 reason | 禁用但不写 `reason` | `exit=1`，消息点名 `services/p.yaml` 与零件 ID |
| 资源错误 | `JCC_SERVICES_DIR` 指向不存在目录 | `exit=1`，消息含绝对路径与处置 |
| 同一 partId 两条配置 | 外部文件重复 `id` | `exit=1`，消息含文件名与 ID |
| YAML 引用无实现 | `services/default.yaml` 加一条 `service/INotARealInterface` | `Verify-PartCatalog` 红并点名 `services/default.yaml` + ID；恢复后绿 |
| manual 台账 | `Scan-ManualServiceRegistrations.py` | 扫描 187 处 / 台账 `total: 187` 绿；台账不抬则新增手写注册即红 |

### 7.3 门禁改动

- `Verify-PartCatalog.py`：新增两条 —— `parts.services` 明细条数 == `serviceCount` 且
  `(id, implementation)` 不重复（同一 id 允许多实现共享一个开关，ADR 0179）；
  `resources/composition/services/*.yaml` 里的每个 `service/IXxx` 必须**精确命中**目录 ID
  （不再前缀匹配），否则说明「禁用了一条不存在的零件」。
- `Scan-ManualServiceRegistrations.py`（新）+ `resources/composition/manual-services.yaml`（台账）：
  静态统计 `services.Add*` 的 187 处手写注册，台账钉总数、只减不增；`--json` 出逐文件明细，`--write` 提示新基线。
- `ci-unit-tests.yml`：在 `Verify-NoHandwrittenNodeFactory` 之后接入台账门禁。

### 7.4 服务零件清单现状

`resources/composition/services/default.yaml` 保持 `parts: []` —— 965 处 `[Register]` **尚未逐域分类**，
未列出的服务一律按 `[Register]` 原样注册（默认全开）。分域分类（P2d）按批次往这里补，
每批都要真机启动 + 相关功能冒烟；本波只交付机制与验收，不虚构「已分类」。

> 2026-12-03 更新（B-4 第一批）：新增 `services/housekeeping.yaml`（2 条）与 `services/telemetry.yaml`（5 条），
> 真机 `[COMPOSE] services loaded=7 files=3 disabled=0 lifetimeOverrides=0`、`serviceCount` 仍 830、`Verify-PartCatalog` 绿。
> 余 823 条未分类，按域分批推进（分类只登记 `id`，不带行为改动）。
>
> 2026-12-04 更新（第二批，PR #839）：新增 `services/sandbox.yaml`（9 条）与 `services/scheduling.yaml`（25 条），
> **累计 41 / 830 已分类**（housekeeping 2 + telemetry 5 + sandbox 9 + scheduling 25）；余 789 条，
> 第三批及覆盖率门禁（消费 `ServicePartPolicy.Unclassified`）交 w2。
>
> 2026-12-04 更新（ADR 0179 口径统一）：多实现不再按实现拉长 ID，四份清单去重为
> **30 条配置覆盖 41 个类型 / 830**（sandbox 8→2、scheduling 6→1、telemetry 1→1、housekeeping 1→1）；
> 真机 `[COMPOSE] services loaded=30 files=5 disabled=0`，`serviceCount` 仍 830，
> `distinctIds=569`（一个开关覆盖多个实现），`Verify-PartCatalog` 绿。
>
> 2026-12-04 更新（第三批 + 合并对齐）：#843 新增 `bridge` / `mcp` / `hotspot` 三域；
> #845 合并后 `bridge` 49→27、`mcp` 52→26，跨文件重复的 `service/IWorkflowPlugin` 只保留
> `telemetry.yaml` 一处。**累计 98 条配置覆盖 158 个类型 / 830**；真机
> `[COMPOSE] services loaded=98 files=8 disabled=0`，`serviceCount` 仍 830、YAML 98 条精确命中；
> `Verify-ServiceClassification.py` 基线由 41 抬到 98（只增不减）。

### 7.5 未覆盖路径（如实登记）

| 项 | 原因 |
|---|---|
| 965 处 `[Register]` 逐域分类（P2d） | 需要逐域真机冒烟，本波次只做机制 + 单点实验（禁用一个后台服务、覆盖一个 scoped 服务） |
| `JCC_SERVICES_DIR` 未进入 `JccEnvVar` 枚举 | **已修（A-4，commit `1e04edd27`）**：`JccEnvVar.ServicesDir` + `ToValue()`，`ServicePartsLoader` 不再保留字面量；外部目录禁用零件与目录缺失两条真机路径均验证 |
| 启动期「未知 partId 列最近似 ID」 | **已实现**：`ServicePartsLoader.ValidateAgainstCatalog` 用编译期目录（同一 ADR 0179 口径）校验 `services/*.yaml` 的每个 `service/*`，未知即 fail-closed，消息带来源文件与 Levenshtein 最近似候选。真机：`service/ISandboxProvidr` → exit=1「最相似候选: service/ISandboxProvider」；旧两层形态 → 候选 `service/ISandboxProvider, service/SandboxProviderBase, service/ISandboxManager`；正向 123 条零告警。`JCC_FAULT_AT` 的幽灵目标提示由 B-3 完成；CI 侧 `Verify-PartCatalog` 仍做精确匹配兜底 |
| 「禁用后功能消失」的直接观测 | `-p` 单轮不启动后台服务，宿主服务的功能无从观察；证据取「该注册被跳过」（`[SERVICE-PART] disabled=…` + 容器内无该 `IHostedService`） |
| `manual-services.yaml` 逐条登记 | 187 处逐条写 reason 价值低、噪音高；改为按 owner 分桶 + 总数为界，明细由 `--json` 提供 |
| GIF 证据 | 录制器归 P5；本波次证据为日志（`.xxx/logs/p2/*.err`）与 dump JSON |

### 7.6 partId 单一真相（ADR 0179，2026-12-04 已落地）

**原分叉（已修）**：运行期用接口短名（hosted 用实现短名），目录则按「多实现追加实现名」拉长；
`Verify-PartCatalog` 用前缀匹配，两种写法都能过门禁，分叉因此长期隐藏。
实测 41 条已登记配置里 **16 条是死配置**（housekeeping 1、sandbox 8、scheduling 6、telemetry 1）——
只写 `default: enabled` 时行为无害，但一旦补 `enabled: false` / `lifetime` 会静默不生效。

**决策**（详见 [ADR 0179](../../implemented/adr/component_strategy/0179-service-partid-single-source.md)）：
`partId` 只表达「一个可开关的能力单元」——普通接口 `service/{接口短名}`（多实现共享一个开关），
`IHostedService` 用实现短名 `service/{实现短名}`。目录生成器删除拉长逻辑，门禁改精确匹配，
YAML 去重改写；`--dump-nodes` 仍是一个 `[Register]` 一条明细，允许多条共享同一 `id`。

**实装与证据**：

| 项 | 结果 |
|---|---|
| 目录生成器 | `PartCatalogGenerator` 删除 `serviceCounts` 拉长；服务重复 ID 不再报 `JCC4021`，改按 `(id, implementation)` 去重 |
| 门禁 | `Verify-PartCatalog.py`：`(id, implementation)` 唯一 + YAML 精确匹配；负向实验写 `service/ISandboxProvider/BubblewrapSandboxProvider` → `[FAIL] 引用不存在的服务零件`，恢复后 `[OK]` |
| 数据 | 四份清单 41 条 → 30 条（sandbox 8→2、scheduling 6→1）；`serviceCount` 仍 830、`distinctIds=569` |
| 真机 | `[COMPOSE] services loaded=30 files=5 disabled=0`，`jcc -p hi` exit=10；外部目录禁用 `service/KvStoreTtlCleanupService` → `[SERVICE-PART] disabled=...` + `disabled=1`，证明 hosted 实现名 ID 精确命中运行期策略 |
| 门禁/验收 | 10 个 `Verify-*.py` + `Scan-ManualServiceRegistrations` 全绿；全量验收 `PASS=43 FAIL=0 SKIP=0`（`.xxx/logs/acceptance/20261204-014053/summary.md`） |

**仍未做**：启动期「未知 partId 列最近似 ID」——口径已统一，但需要生成期已知 ID 集合或运行期查询对账，另立项；
当前由 CI 门禁精确拦截。**明确不做**：单独禁用一个实现（那属于提供方策略配置，不应给 partId 加层级）。
