# TASK169 — P4 能力与插件清单 YAML 化
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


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

- [x] `CapabilityPluginCatalog`（静态工厂表，替代原 `[CapabilityPlugin]` 生成器方案 — 见 §8 决策记录）+ `McpInitModule` 目录驱动。
- [x] `resources/composition/capabilities.yaml`、`resources/composition/plugins.yaml` + 外部覆盖（`JCC_CAPABILITIES_DIR` / `JCC_PLUGINS_FILE`）+ fail-closed 加载。
- [x] `EngineServiceContext` 由 capabilities.yaml 的 `context` 字段决定解析哪些服务（非能力字段不动）。
- [x] `Verify-Capabilities.py` + 负向实验。
- [x] 关 dream/code-index/todo 真机验收 + 必需/可选插件失败路径 + 证据日志。
- [x] 回填 §8 与 TASK164 §9 台账。

## 8. 验收结果（施工后回填）

| 项 | 命令 | 结果 |
|---|---|---|
| 编译 | `dotnet build modules/apps/engine/JoinCode.Engine.csproj -c Debug`；`dotnet build modules/apps/cli/JoinCode.csproj -c Debug`；`Build-AllDomains.ps1 -Changed -IncludeUntracked` | 前两者 `0 个警告 0 个错误`；全仓按需编译 `按需编译全部通过 (1 个项目)` |
| 默认 profile 打点对账 | `Test-CapabilityComposition.ps1` → `P4-CAPS-DEFAULT` | PASS（5.3s，exit=10）：`[CAPS-MANIFEST] capabilities=7 plugins=6`；6 插件全 `loaded`；`[CAPS]` 全 on |
| 关 dream | `P4-CAPS-NO-DREAM`（外部 profile `inherits: base` + `excludes: [capabilities:dream]`） | PASS：`[CAPS-PLUGIN] dream=skip gate=dream`，无 `dream=loaded`，exit=10 |
| 关 code-index | `P4-CAPS-NO-CODEINDEX` | PASS：`[CAPS-PLUGIN] code-index=skip gate=code-index`，无 `code-index=loaded` |
| 关 todo | `P4-CAPS-NO-TODO` | PASS：`[CAPS] todo=off` + `[CAPS-CTX] ... todo=null`（服务确实没解析，不是配置写了没人读） |
| 必需插件缺失 | `P4-GHOST-REQUIRED`（外部 plugins 文件加 `required: true` 幽灵） | PASS：exit=1，`[COMPOSE] required 插件 'ghost' 没有实现工厂（type: Not.Exists.GhostPlugin）` |
| 可选插件缺失 | `P4-GHOST-OPTIONAL` | PASS：exit=10 正常结束，`[COMPOSE] 插件 'ghost' 未实现` + `[CAPS-PLUGIN] ghost=missing` |
| 插件 ondemand | `P4-PLUGIN-ONDEMAND`（外部 plugins 文件 dream `load: ondemand`） | PASS：`[CAPS-PLUGIN] dream=ondemand`，无 `dream=loaded` |
| YAML 非法 | `P4-CAPS-DUP-ID`（外部 capabilities 重复 id） | PASS：exit=1，`[YAML-PARSE] ...:7:5 能力 id 'todo' 重复声明` |
| 资源错误 | `P4-RES-CAPS-MISSING` / `P4-RES-PLUGINS-MISSING` | PASS：exit=1，`[COMPOSE-RESOURCE]` 带缺失路径与处置 |
| 门禁 | `python non_deliverables_tools/scripts/Verify-Capabilities.py` | `[OK] 能力/插件清单一致: capabilities=7 plugins=6 gated=2 catalog=6`；services 绑定已对照 `--dump-nodes --json` 的 `parts.services`（830 个服务零件） |
| 门禁负向 | `.xxx/negative_caps_gate.py`（ghost-plugin / context-typo） | 两条均 `[FAIL]` 准确变红（yaml-only=ghost-gate / context 字段不是属性），`finally` 恢复后 `[OK]` |
| 全量验收 | `pwsh non_deliverables_tools/scripts/acceptance/Run-Acceptance.ps1` | rebase 后 PASS=29 FAIL=0 SKIP=11 → `.xxx/logs/acceptance/20261203-220354/summary.md`（P4 suite 10/10 PASS） |
| GIF/证据 | `Record-RunGif.ps1`（随全量验收执行） | `.xxx/records/20261203-220529-run.gif`（30 帧 / 613KB / `-p hi`） |
| 证据目录 | `.xxx/logs/acceptance/<stamp>-p4-*` | 每个 case 一个目录（stdout/stderr 原样保留）；`[CAPS]`/`[CAPS-PLUGIN]`/`[CAPS-CTX]`/`[COMPOSE]` 打点行见 `stderr.txt` |

### 8.1 未覆盖路径与原因

1. **services → 服务零件绑定（2026-12-03 rebase 后已解决）**：P2/P0 交付后门禁改为读 `--dump-nodes --json` 的 `parts.services`（830 个），强校验 `service/*` 是否存在；`IGoalEngine`/`IGoalRegistry`/`IDreamTaskRegistry` 属手写注册（`manual-services.yaml` 台账），没有零件 ID，故对应能力改为 `services: []` 并在 YAML 注释说明。
2. **background 插件的「运行期加载异常」仍是记日志降级**：`required` 目前保证的是「清单声明/工厂缺失 → 启动 fail-closed」；`load: background` 的加载期异常沿用 TASK037 后台化语义（不阻塞启动），未改成 fail-closed —— 否则 4 个基础插件回到启动关键路径，等于撤销启动开销优化。若后续要「后台加载失败也退出」，需在 `McpPluginBootstrap` 加失败回传通道，单独立项。
3. **关能力后的交互路径（如 `/todo` 提示文案）未逐条点选**：以 `[CAPS-CTX] todo=null` 作为「消费方会走空分支」的运行时证据；交互层文案属 UI 验收，不在本流所有权内。
4. **默认基线中 `dream=null`**：`IDreamTaskRegistry` 在 `EngineServiceContext` 解析时点尚未注册（改动前同一条件表达式同样为 null），非 P4 引入；`[CAPS] dream=on` 表示能力开关注入正确。
5. **dump 的 capabilities[] 仍未存在**：P0 的 `--dump-nodes --json` 已提供 `parts`（nodeCount/serviceCount/byKind/factorySources/services），但没有 capabilities 段；当前以 `[CAPS-MANIFEST]` 打点 + `Verify-Capabilities.py` 三方对账替代。补 capabilities 段属 CLI dump 所有权（A 流），需要时另开变更单。
6. **before/after 对比口径**：改动前 `StartPluginLoads` 固定加载 4 个基础插件 + `dream`/`code-index`（门控开时），共 6 个；改动后 `[CAPS-PLUGIN]` 逐条 `loaded` 同样 6 个，未增删插件、未改并行/后台语义（`McpPluginBootstrap` 调用形态不变）。

### 8.2 与 §3.2 的偏差（架构决策）

- **放弃 `[CapabilityPlugin]` 特性 + 源码生成器，改用 `CapabilityPluginCatalog` 静态表**：
  - 原因：P0 的 `part_catalog_generator` 尚未交付，且 `modules/generators/`、`modules/composition/` 属其他流独占路径，本流不得修改。
  - 等价性：工厂仍是编译期引用（AOT 安全、无字符串反射），YAML 的 `type` 只做静态对账；`Verify-Capabilities.py` 双向校验 YAML ↔ 目录。
  - 代价：新增插件除 YAML 外仍需在目录加一行工厂；待 P0 生成器就绪后可平滑替换为生成目录，YAML 与消费方代码不变。

### 8.3 A 流 P0/P1/P2 rebase 后的整合（2026-12-03）

| 项 | 变更 | 证据 |
|---|---|---|
| 门禁读 profile 分片 | `Verify-Capabilities.py` 不再只读 `base.yaml`，改为跟随 `includes-files` 汇总 `capabilities` 消费点（P0 把消费点搬到 `base/tools.yaml`） | 修复前门禁报「profile-only=7 yaml-only=[]」；修复后 `[OK]` |
| 工具表面门禁 | `Verify-ToolSurface.py` 的 `cli-commands` 读取同样跨分片 | 修复前「profile 声明 0」，修复后 4 表一致 |
| services 绑定强校验 | 改读 `jcc --dump-nodes --json` 的 `parts.services`（830 个服务零件）；`IGoalEngine`/`IGoalRegistry`/`IDreamTaskRegistry` 属手写注册（`manual-services.yaml`），改为 `services: []` 并在 YAML 注释说明 | 门禁 `[OK]`；P0/P1 门禁（PartCatalog/ProfileFragments/ParkedParts/NodeConsistency/NoHandwrittenNodeFactory）全绿 |
| CI 红 1：锁原语 | `ServicePartPolicy`（P2 新增）用 7 处 `lock`，撞 JCC4008「存量锁只减不增」 | 改为「不可变快照 + CAS」：四张映射打包成 `Snapshot`，`Load` 用 `Interlocked.CompareExchange` 整体替换，读方只做 `Volatile.Read`；`Verify-NoLockPrimitives` 恢复 `64 处存量`通过 |
| CI 红 2：工具组门禁 | `Verify-ToolGroupNodes.py` 只读 `base.yaml`，P0 已把 `tool-groups` 消费点搬进 `base/tools.yaml` | 改为合并 `includes-files` 分片的 consumers；本地 `[OK] 三处清单一致（13 组）` |
| CI 红 3：显式顺序门禁 | `Verify-ExplicitOrder.py` 首条 `jcc prompt` 在刚构建的产物上冷启动 >12s，超时后输出为空被误判成「段落漂移」 | 首条命令宽限 60s（`WARMUP_TIMEOUT_SECONDS`），后续命令仍 12s；本地复跑 `段落 49/68，模块 9/9` 通过 |
| 编译 | A 流合并后 CLI 重新编译 | `0 个警告 0 个错误` |
| 服务零件策略真机 | 外部 `JCC_SERVICES_DIR` 禁用 `service/KvStoreTtlCleanupService`（零锁快照改造后） | `[COMPOSE] services loaded=1 files=2 disabled=1 source=external(1 overridden)` + `[SERVICE-PART] disabled=...`，启动 `exit=10` |
| 真机 | P4 suite 10/10 PASS；全量 PASS=29 FAIL=0 SKIP=11 | `.xxx/logs/acceptance/20261203-223107/summary.md`；GIF `.xxx/records/20261203-223244-run.gif` |

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策: 插件清单加载改用运行时 YAML（内嵌 + JCC_PLUGINS_FILE 外部覆盖），工厂用 CapabilityPluginCatalog 静态表 -->
<!-- 原因: A 流 P0 生成器未交付，且 modules/generators|composition 非本流所有权；静态表保持 AOT 安全且可被门禁双向校验 -->
<!-- 替代方案: [CapabilityPlugin] 特性 + 源码生成器（依赖 P0，暂不采用）；字符串反射加载（AOT 下不可靠，否决）-->
<!-- 验证: Engine/CLI 编译 0 警告；P4 10/10 PASS；门禁负向两条均红 ✅ -->

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策: EngineServiceContext 的门控字段集合由 capabilities.yaml 的 context 声明驱动，删除六个硬编码布尔量 -->
<!-- 原因: 「哪个能力关掉会失去哪个服务」应能从 YAML 读出，否则新增能力仍要改引擎代码 -->
<!-- 替代方案: 保持代码内布尔量 + 仅插件 YAML 化（改动小但只完成一半，否决）-->
<!-- 验证: 关 todo 后 [CAPS-CTX] todo=null；默认 profile 全 on 与改动前语义一致 ✅ -->
