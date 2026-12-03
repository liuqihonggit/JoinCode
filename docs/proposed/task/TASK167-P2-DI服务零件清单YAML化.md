# TASK167 — P2 DI 服务零件清单 YAML 化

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

- `partId = "service/" + 接口短名`（无接口时用实现短名）。
- 生成器检测重复短名：若两个不同命名空间的接口同名 → 用 `service/{Namespace}.{ShortName}` 消歧，并在 dump 中提示。重复仍无法消歧时诊断 `JCC4021`（Error）。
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

- [ ] 服务零件目录生成 + 3 条诊断 + dump 服务段。
- [ ] `ServicePartPolicy` + 内嵌/外部 YAML 加载 + fail-closed。
- [ ] 生成代码注入策略（默认全开，零行为变更）。
- [ ] `resources/composition/services/*.yaml` 分域分类 + `manual.yaml` 台账。
- [ ] `Scan-ManualServiceRegistrations.py` + 门禁 + 负向实验。
- [ ] 真机开关/关键服务/生命周期/资源错误验收 + GIF/日志。
- [ ] 回填 §7 与 TASK164 §9 台账。

## 7. 验收结果（施工后回填）

| 项 | 命令 | 结果 |
|---|---|---|
| 编译/回归 | | |
| 默认全开注册数对账 | | |
| 禁用插件服务 | | |
| 禁用关键服务（fail-closed） | | |
| 生命周期覆盖 | | |
| manual 台账 | | |
| 门禁负向 | | |
| GIF/证据 | | |
| 未覆盖路径 | | |
