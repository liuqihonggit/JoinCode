# TASK169 — P4 能力与插件清单 YAML 化

> 总纲：[TASK164](TASK164-零件化总纲-零件目录与YAML单一装配.md) · 前置：[TASK165 P0](TASK165-P0-零件目录基座与Profile分片.md) 已合并
> **定位**：把「能力节点清单」「插件加载清单」「引擎可选服务上下文」三处硬编码收敛为一份 YAML + 编译期目录；保持 capability 契约「存在即提供」的现有语义。

## 1. 一页速览

| 项 | 内容 |
|---|---|
| 目标 | 插件加载清单、能力服务绑定由 YAML 决定；新增能力只改实现 + YAML，不改引擎装配 |
| 非目标 | 不改 `IGoalEngine` 等业务实现；不改 capability 契约语义；不动节点/工具/DI 服务清单（其他流负责） |
| 现状 | `CapabilityNodes.All` 7 项硬编码：[CapabilityNodes.cs](file:///d:/project/w1/modules/composition/composition/node_registry/capability/CapabilityNodes.cs#L27-L64)；`McpInitModule.StartPluginLoads` 6 个插件 + 2 个能力门控：[McpInitModule.cs](file:///d:/project/w1/modules/apps/engine/app/modules/McpInitModule.cs#L84-L105)；`EngineServiceContext` 22 个属性手工解析：[EngineServiceContext.cs](file:///d:/project/w1/modules/apps/engine/session/EngineServiceContext.cs#L7-L80) |
| 独占文件 | `CapabilityNodes.cs`、`McpInitModule.cs`、`EngineServiceContext.cs`、`resources/composition/capabilities/`、`resources/composition/plugins.yaml` |
| 验收 | 关 dream/code-index/todo → 插件不加载、上下文字段为 null、功能降级；关必需插件 → 启动 fail-closed |

## 2. 现状与问题

| 事实 | 位置 | 问题 |
|---|---|---|
| 能力 ID 与节点实例手写 | `CapabilityNodes.All` | 新增能力要改 3 处：常量、实例、profile |
| 插件加载手写泛型调用 | `McpInitModule.StartPluginLoads` | 新增插件要改引擎装配；顺序/并行度不可配置 |
| 上下文字段手工解析 | `EngineServiceContext.FromServiceProvider` | 22 个属性逐个 `GetService`，与能力开关注释耦合，漏一个就静默 null |
| 能力门控散落 | `CapabilitySet` + 各处 `IsEnabled` | 无法从 YAML 看出「这个能力提供哪些服务/插件」 |

## 3. 目标模型

### 3.1 能力清单 YAML

`resources/composition/capabilities.yaml`：

```yaml
schema: 1
capabilities:
  - id: todo
    summary: "待办事项增删改查"
    services: [ "service/ITodoService" ]          # 绑定到 P2 的服务 partId
    required: false
  - id: dream
    summary: "后台记忆整合"
    services: [ "service/IDreamFeature" ]
    plugin:
      id: dream
      type: JoinCode.Dream.DreamPlugin
      load: background                              # background|foreground|ondemand
      required: false
  - id: code-index
    summary: "C# 代码索引"
    services: [ "service/ICodeIndexService" ]
    plugin:
      id: code-index
      type: JoinCode.CodeIndex.CSharpLanguagePlugin
      load: background
      required: false
```

约束：

- `id` 必须与 profile `capabilities` 消费点的节点 ID 一致；不一致 → 门禁红。
- `services[].partId` 必须存在于 P2 服务目录；缺失 → 门禁红。
- `plugin.type` 必须能静态解析（编译期引用），禁止字符串反射加载。
- `required: true` 的插件/服务加载失败 → 启动 fail-closed；`false` → 记日志并降级（保持现有行为）。

### 3.2 插件目录（AOT 安全）

新增特性（实现域内标注）：

```csharp
[CapabilityPlugin("dream", Load = CapabilityLoad.Background)]
internal sealed class DreamPlugin : IWorkflowPlugin { ... }
```

- 生成器（P0 的 PartCatalog 或独立小生成器）产出静态 `PluginPartCatalog`：`pluginId → Func<IServiceProvider, ILogger?, CancellationToken, Task>`。
- `McpInitModule.StartPluginLoads` 改为遍历 YAML 声明 ∩ 已启用能力，调用目录工厂：
  - 未在目录中实现 → `[COMPOSE] plugin 'x' 未实现`，`required` 则 fail-closed。
  - `load: foreground` 在启动关键路径等待；`background` 走现有 `McpPluginBootstrap`；`ondemand` 不主动加载。
- 现有 4 个无条件插件（Telemetry/AgentRoles/LlmProviders/McpInit）在 YAML 中登记为 `required: true, load: background`，行为不变。

### 3.3 引擎可选服务上下文

- 把 `EngineServiceContext` 中「能力型」属性（GoalEngine/GoalRegistry/CronTaskStore/DreamTaskRegistry/SimpleMode/BriefMode/FastMode/Todo/Task/Memory…）改为由能力清单驱动：
  - 生成器按 `capabilities.yaml` 的 `services` 绑定，生成 `FromCapabilitySet(sp, set)` 的分支：能力开 → `GetService<T>()`；关 → null。
  - 非能力型属性（BridgeClient/WorkflowConfig/ServiceProvider/Clipboard/Workspace…）保持手工解析，不强行归类。
- 打点：`[CAPS] <id>=on/off services=[...] plugins=[...]` 保持现状并可对账。

## 4. 施工步骤

1. **S1 取证**：列出 `CapabilityNodes.All`、`StartPluginLoads`、`EngineServiceContext` 三处的一一对应关系；标出「没有消费方」的伪能力（保持不登记）。
2. **S2 目录**：新增 `CapabilityPluginAttribute` + 生成目录；`McpInitModule` 改为目录驱动（先不读 YAML，等价于现有硬编码集合）。
3. **S3 YAML 接入**：加载 `capabilities.yaml`（内嵌 + `JCC_CAPABILITIES_DIR` 外部覆盖，fail-closed），与 profile 声明交叉校验。
4. **S4 上下文生成**：按绑定生成 `EngineServiceContext` 的能力分支；非能力字段不动。
5. **S5 门禁**：`Verify-Capabilities.py`：
   - `capabilities.yaml` ↔ profile `capabilities` 节点双向一致；
   - `services` 绑定存在于 P2 目录；
   - 插件目录覆盖 YAML 中所有 `plugin.type`；
   - 无「YAML 声明但无实现」/「实现未登记」。
6. **S6 分批真机**：先关 `dream`，再关 `code-index`，再关 `todo`，逐一记录打点与功能表现。

## 5. 验收（纵深防御）

### 5.1 编译

```powershell
dotnet build modules/apps/engine/Engine.csproj -c Debug
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed
```

### 5.2 真机开关攻击

| 项 | 操作 | 判据 |
|---|---|---|
| 关 dream | 外部 profile `excludes: capabilities/dream` | `[CAPS-PLUGIN] dream=skip`；无 Dream 相关服务解析；`-p hi` 正常结束 |
| 关 code-index | `excludes: capabilities/code-index` | `[CAPS-PLUGIN] code-index=skip`；代码索引工具/命令降级，不崩溃 |
| 关 todo | `excludes: capabilities/todo` | `EngineServiceContext.TodoService == null`；`/todo` 走「能力不可用」分支 |
| 必需插件失败 | 临时让 Telemetry 加载抛异常 | 启动 fail-closed（required=true）；错误含插件 id 与原因 |
| 可选插件失败 | 让 Dream 加载抛异常 | 启动成功；`[CAPS-PLUGIN]` 记失败原因；功能降级 |
| YAML 幽灵插件 | `plugins.yaml` 加不存在的 type | 门禁红；启动 fail-closed |
| 资源错误 | `JCC_CAPABILITIES_DIR` 指向缺失目录 | fail-closed，错误含路径与处置 |
| A1/A2 | `-p hi` | 60s 内退出，退出码与基线一致 |
| GIF | 关 dream 前后启动对比 | `.xxx/records/p4-*.gif` 或等价日志 |

### 5.3 对账

- `--dump-parts --json` 的 `capabilities[]`（id/summary/services/plugin）与 YAML 完全一致。
- 启动 `[CAPS]`/`[CAPS-PLUGIN]` 打点：默认 profile 与改动前逐项一致（记录 before/after 表）。

## 6. 风险与边界

| 风险 | 处置 |
|---|---|
| 插件类型跨程序集，生成器闭包看不到 | 与 P0 的宽闭包策略一致；插件必须在 `[CapabilityPlugin]` 标注域内，必要时用显式静态工厂 |
| `required` 语义被滥用导致启动脆弱 | 默认 `false`；`true` 只用于「缺了就无法提供核心服务」的插件，逐项评审 |
| 上下文属性归类错误 | 只归类「能力型」服务；其余保持手工，宁少不滥 |
| 关能力后悬空引用 | 消费方必须走「null = 能力不可用」分支；门禁扫描 `!` 强制解引用 |
| 与 P2 服务 partId 耦合 | 绑定用 partId 字符串；P2 未完成时门禁允许「P2 目录未启用」标记，但不得静默 |

## 7. 交付清单

- [ ] `CapabilityPluginAttribute` + 插件目录生成 + `McpInitModule` 目录驱动。
- [ ] `resources/composition/capabilities.yaml` + 外部覆盖 + fail-closed 加载。
- [ ] `EngineServiceContext` 能力分支生成（非能力字段不动）。
- [ ] `Verify-Capabilities.py` + 负向实验。
- [ ] 关 dream/code-index/todo 真机验收 + 必需/可选插件失败路径 + GIF/日志。
- [ ] 回填 §8 与 TASK164 §9 台账。

## 8. 验收结果（施工后回填）

| 项 | 命令 | 结果 |
|---|---|---|
| 编译 | | |
| 默认 profile 打点对账 | | |
| 关 dream / code-index / todo | | |
| 必需/可选插件失败 | | |
| YAML 幽灵/资源错误 | | |
| 门禁负向 | | |
| GIF/证据 | | |
| 未覆盖路径 | | |
