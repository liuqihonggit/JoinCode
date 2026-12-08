# TASK165 — P0 基座：零件目录、冻结接口、Profile 分片、门禁
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 总纲：[TASK164](TASK164-零件化总纲-零件目录与YAML单一装配.md) · ADR：[0178](../adr/component_strategy/0178-parts-catalog-and-yaml-single-composition.md)
> **定位**：所有并行流的地基。P0 不改任何业务行为，只把「零件目录」「YAML 分片」「校验」三件事做成可依赖的公共能力。
> **合并顺序**：第一个合并；合并后其他流从该 commit 开工作树。

## 1. 一页速览

| 项 | 内容 |
|---|---|
| 目标 | 冻结 `PartDescriptor`/`IPartCatalog`；生成零件目录；profile 按域分片；三方一致性门禁；停放台账 |
| 非目标 | 不迁移 185 工厂（P1）、不改 DI 装配策略（P2）、不动工具/命令（P3/P4） |
| 独占文件 | 见 §2 |
| 前置 | 无；建议先读 [TASK164 §3 基线](TASK164-零件化总纲-零件目录与YAML单一装配.md) |
| 验收 | `--dump-nodes --json` 258/120 零变化 + 真机 `[ORDER]` 序列零变化 + 三道新门禁绿 + 负向实验红 |

## 2. 文件所有权（仅本任务可改）

```
modules/abstractions/abstractions_primitives_attributes/src/Part*.cs          # 新增模型与特性（不删旧特性）
modules/generators/part_catalog_generator/                                   # 新项目（netstandard2.0 analyzer）
modules/composition/composition/node_registry/profile/NodeProfileLoader.cs   # 分片解析
modules/composition/composition/node_registry/profile/NodeProfile.cs         # 新增 IncludeFiles（如需要）
modules/composition/composition/Composition.csproj                          # 内嵌资源通配 + 新生成器引用
modules/apps/cli/core/commands/core/Program.cs                               # 仅 dump 扩展段（275-412）
resources/composition/root.yaml                                              # 新建
resources/composition/parked.yaml                                            # 新建
resources/profiles/base.yaml                                                 # 改为 name + includes
resources/profiles/base/                                                     # 新建分片目录
non_deliverables_tools/scripts/Verify-PartCatalog.py                         # 新建
non_deliverables_tools/scripts/Verify-ProfileFragments.py                    # 新建
non_deliverables_tools/scripts/Verify-ParkedParts.py                         # 新建
```

**禁止**改：`modules/composition/pipelines/registration/**`（P1）、各域实现类（P1/P2）、`resources/tools/**`（P3）、`McpInitModule.cs`（P4）。

## 3. 施工步骤

### S1 冻结模型（零行为变更）

在 `abstractions_primitives_attributes` 新增：

- `PartKind` 枚举（11 值，见 TASK164 §2）。
- `PartDescriptor` record（字段见 TASK164 §2）。
- `IPartCatalog` 接口。
- 参数化节点工厂接口（P1 依赖，必须在本波冻结）：

```csharp
public interface INodeFactory { object Create(IServiceProvider services); }
```

- `NodeFactoryAttribute` 增加可选 `Type? factory = null`；生成器对带 `Factory` 的节点生成 `sp => new XxxNodeFactory().Create(sp)`，无 `Factory` 仍走 `sp.GetRequiredService<T>()`（现有 58 处零改动）；`Factory` 未实现 `INodeFactory` 或无参构造 → 诊断 `JCC4023`。
- 诊断标签常量 `PartDiagTags`（`[PART-CATALOG]`/`[COMPOSE]`/`[PARKED]`）。

要求：纯数据模型，不引用 DI/运行时；保持 NativeAOT 兼容。

### S2 零件目录生成器

新建 `modules/generators/part_catalog_generator/PartCatalog.Generator.csproj`（`netstandard2.0`，`IsRoslynComponent=true`，`EnforceExtendedAnalyzerRules=true`），实现 `IIncrementalGenerator`：

1. 扫描策略与现有生成器保持一致：
   - Exe 或声明 `AutoRegisterScope=CurrentAssembly` 的程序集只扫自身；其余扫完整闭包。
   - 复用 `[NodeFactory]` 扫描逻辑（可从 `NodeFactoryCatalogGenerator` 抽取公共代码，但**不要改**该生成器行为）。
2. 产出 `Core.DependencyInjection.PartCatalog_<Assembly>.Create()`，返回 `IReadOnlyList<PartDescriptor>`：
   - `[NodeFactory(consumer,nodeId)]` → `Kind` 由 consumer 对应契约推断：在 P0 用**显式映射表**（`consumer → PartKind`）生成；映射表读取 `resources/composition/root.yaml` 的 `consumers:` 段（编译期读取文件），未知 consumer 报诊断 `JCC4020`。
   - `[Register(typeof(I), lifetime)]` → `Kind=Service`，`Id = "service/" + 接口短名`；重复 ID 报诊断 `JCC4021`。
   - 其他来源（Tool/CliCommand）本波不扫描，P3 追加；目录允许缺省。
3. `partId` 规则（写入生成器常量与文档）：
   - 节点：`"{consumer}:{nodeId}"`（沿用现有关键字，避免迁移期两套 ID）
   - 服务：`"service/{InterfaceShortName}"`；无接口时 `"service/{ImplShortName}"`
4. 诊断：`JCC4020` 未知 consumer、`JCC4021` 重复 partId、`JCC4022` 空 ID；全部 `Error`，带文件行列。

> ⚠️ 增量编译：新增 `[Register]`/`[NodeFactory]` 后必须 `dotnet build --no-incremental`，否则生成器不重扫（AGENTS.md 既有教训）。

### S3 Profile 分片

1. 新增根清单 `resources/composition/root.yaml`：

```yaml
schema: 1
profiles: [base, ci, headless, sdk]
consumers:
  chat-pipeline: middleware
  query-pipeline: middleware
  command-guard-chain: guard
  llm-providers: provider
  agent-roles: role
  capabilities: capability
  cli-commands: command-group
  tool-groups: capability
  # ...与 base.yaml 现有 consumer 一一对应
```

2. 把 `base.yaml` 按域拆到 `resources/profiles/base/*.yaml`。**内容零改动**，只移动（用 Python 脚本按 consumer 块切分，脚本须先单文件验证再全量，禁止 PowerShell 写文件）。
   - 建议分片：`chat.yaml`（chat/preprocess/chatinit/chatadmin/compact/query 之外的基础管道）、`preprocess.yaml`、`query.yaml`、`guard.yaml`、`llm.yaml`、`tools.yaml`、`commands.yaml`、`prompt.yaml`、`timeline.yaml`、`shell.yaml`。
   - 每个分片顶部写 `# 归属: P1/P3/...` 与 `# 契约: middleware|guard|...` 注释，便于并行流识别。
3. `base.yaml` 改为：

```yaml
name: base
schema: 1
includes-files:
  - base/chat.yaml
  - base/preprocess.yaml
  - base/query.yaml
  - base/guard.yaml
  - base/llm.yaml
  - base/tools.yaml
  - base/commands.yaml
  - base/prompt.yaml
  - base/shell.yaml
  - base/timeline.yaml
```

4. `NodeProfileLoader`：
   - 内嵌资源枚举从 `JoinCode.Composition.Profiles.*.yaml` 扩展为支持子目录（逻辑名 `JoinCode.Composition.Profiles.base.chat.yaml` 或保留相对路径，二者择一并写死校验）。
   - 解析 `includes-files`：按相对路径在内嵌资源/外部目录中查找；缺失、循环、空文件 → `InvalidOperationException`，消息含 `[PROFILE-FRAGMENT]` 与完整链。
   - 外部 `JCC_PROFILE_DIR`：同名分片整体覆盖；新增文件即新增分片；覆盖后仍走同一校验。
   - **保持** `inherits/excludes/overrides/includes` 现有语义不变。
5. `Composition.csproj`：把 4 条显式 `EmbeddedResource` 改为通配：

```xml
<EmbeddedResource Include="$(RepoRoot)resources/profiles/**/*.yaml"
                  LogicalName="JoinCode.Composition.Profiles.%(RecursiveDir)%(Filename)%(Extension)" />
```

并保留根目录文件的逻辑名兼容（`base.yaml` → `JoinCode.Composition.Profiles.base.yaml`）。改完必须用 `--dump-nodes` 验证 4 个 profile 都能解析。

### S4 dump 与停放台账

1. `--dump-nodes --json` 增加字段（保持旧字段不变，避免破坏门禁）：

```json
{
  "schema": 1,
  "parts": { "nodeCount": 258, "serviceCount": 0, "byKind": { "middleware": 84 } },
  "factorySources": { "handwritten": 185, "catalog": 58, "both": 0 },
  "parked": [ { "id": "service/IFoo", "reason": "...", "adr": "0178" } ],
  "fragments": [ { "profile": "base", "file": "base/chat.yaml", "consumers": 3 } ]
}
```

2. 新增 `resources/composition/parked.yaml`：

```yaml
schema: 1
parked:
  - id: service/IFoo
    reason: "由插件在运行期注册，不进主容器"
    adr: "0178"
    owner: P2
    expires: "P2 合并时复核"
```

3. 启动打点：`[PART-CATALOG] nodes=.. services=.. parked=..`（JCC_DEBUGLOG=1）。

### S5 门禁

- `Verify-PartCatalog.py`：解析 `--dump-nodes --json` + 生成器输出的目录清单（可加 `--dump-parts --json` 隐藏参数），检查：
  1. profile 声明的每个 `consumer:node` 在目录中有对应零件；
  2. 目录中的每个节点零件至少被一个 profile 声明，或在 parked；
  3. `kind/contract` 与 `root.yaml` 映射一致；
  4. 重复 partId = 0。
- `Verify-ProfileFragments.py`：分片文件存在、无循环、无重复 `consumer:node`、`root.yaml` 覆盖所有 consumer。
- `Verify-ParkedParts.py`：parked 项必须有 reason/adr/owner；数量对比基线只减不增（基线写入脚本常量并在文档登记）。
- 接入 CI：在 `.github/workflows/ci-unit-tests.yml` 增加一个 `Verify parts composition` step（或复用现有 node gate job）；**不改**其他 workflow 结构。

每个门禁必须做负向实验：临时删除一条声明/制造重复 → 退出码非 0 且指名文件；恢复后绿。

## 4. 验收

### 4.1 编译

```powershell
dotnet build modules/generators/part_catalog_generator/PartCatalog.Generator.csproj -c Debug
dotnet build modules/composition/composition/Composition.csproj -c Debug --no-incremental
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed
```

### 4.2 零行为变更对账

```powershell
$env:JCC_DEBUGLOG='1'
artifacts/bin/JoinCode/Debug/net10.0/jcc.exe --dump-nodes --json > .xxx/logs/p0-nodes.json
python non_deliverables_tools/scripts/Verify-NodeConsistency.py
python non_deliverables_tools/scripts/Verify-ProfileFragments.py
python non_deliverables_tools/scripts/Verify-PartCatalog.py
python non_deliverables_tools/scripts/Verify-ParkedParts.py
```

判据：

- `nodeCount=258`、`consumerCount=120`；契约分布与 TASK164 §3 完全一致。
- 4 个 profile 均可解析：`--profile ci|headless|sdk --dump-nodes --json` 不报错。
- 真机 `jcc.exe -p "hi"`（无 key）日志中 `[ORDER] middleware` 行数与改动前一致（先录制基线，改动后逐行 diff）。

### 4.3 真机纵深防御（本波适用项）

| 项 | 操作 | 判据 |
|---|---|---|
| A1/A2 | 启动 `-p hi` | 60s 内退出，退出码与基线一致 |
| B4 | 外部 profile 注入 `ghost-node` | 启动失败，错误含 `consumer:node` 与 `[COMPOSE]` |
| B5 | 同一 provider 消费点声明两个同协议节点 | 启动失败并指出冲突 |
| C1 | 见 P5 时钟开关（若未就绪，登记为「P5 后补」） | — |
| 埋点 | `JCC_DEBUGLOG=1` | 出现 `[PART-CATALOG]`、`[PROFILE-FRAGMENT]` 各至少 1 条 |
| GIF | 启动过程 | 至少 1 条 GIF 或等价完整日志+时间戳，登记路径 |

### 4.4 负向实验

1. 删除 `base/query.yaml` 一条节点声明 → `Verify-PartCatalog.py` 报「目录有、声明无」；恢复绿。
2. 在两个分片写同一个 `consumer:node` → 启动失败 + `Verify-ProfileFragments.py` 红；恢复绿。
3. `base.yaml` 的 `includes-files` 指向不存在文件 → 启动失败，消息含文件路径；恢复绿。

## 5. 交付清单

- [ ] `PartKind/PartDescriptor/IPartCatalog` 冻结并写入 TASK164 §2（如实现与文档有差异，以文档为准改代码）。
- [ ] `PartCatalog.Generator` 新项目 + 3 条诊断 + 单测（生成结果快照）。
- [ ] `resources/composition/root.yaml`、`parked.yaml`、`resources/profiles/base/*.yaml`。
- [ ] `Composition.csproj` 通配内嵌 + 外部覆盖验证。
- [ ] `--dump-nodes --json` 新字段（旧字段不变）。
- [ ] 三道新门禁 + CI step + 负向实验记录。
- [ ] 真机零变更对账记录（`.xxx/logs/p0-*`）+ GIF/日志。
- [ ] 本文件 §6 回填验收结果。

## 6. 验收结果（施工后回填）

> 施工分支：`part/a-20261203`（工作树 `../w1-a-20261203`，起点 `d142601eb`）。
> 全部证据在 `.xxx/logs/p0/`（该目录在 .gitignore 内，不随提交分发）。

| 项 | 命令 | 结果 |
|---|---|---|
| 编译 | `dotnet build modules/generators/part_catalog_generator/PartCatalog.Generator.csproj -c Debug`<br>`dotnet build modules/composition/composition/Composition.csproj -c Debug`<br>`dotnet build modules/apps/cli/JoinCode.csproj -c Debug` | 三处均 `已成功生成`，0 警告 0 错误 |
| 节点对账 | `jcc.exe --dump-nodes --json > .xxx/logs/p0/p0-nodes.json` | `nodeCount=258`、`consumerCount=120`；与改动前基线 `.xxx/logs/p0/baseline-nodes.json` 的**旧五个字段逐字节一致**（脚本 `json.dumps(sort_keys=True)` 对比：`旧字段完全一致: True`，新增字段仅 `schema/parts/parked/fragments`） |
| 契约分布 | 同上 `parts.byKind` | `Middleware=84, Guard=12, Provider=8, Capability=8, Role=4, CommandGroup=4`，与 TASK164 §3 基线完全一致 |
| 工厂来源 | 同上 `parts.factorySources` | `{handwritten: 200, catalog: 58, both: 0}`（P0 只观测不改动；P1 目标 handwritten=0） |
| 零件目录规模 | 同上 `parts.serviceCount` | `830`（Composition 闭包内 `[Register]` 服务数；闭包外的域由各自程序集持有，P2 再收口） |
| 分片解析 | `jcc.exe --profile ci\|headless\|sdk --dump-nodes --json` | 4 个 profile 全部解析成功，均 `nodeCount=258 / consumerCount=120`；打点 `[PROFILE-FRAGMENT] profile=base fragments=10 nodes=258` |
| 门禁（正向） | `Verify-ProfileFragments.py` / `Verify-PartCatalog.py` / `Verify-ParkedParts.py` / 既有 `Verify-NodeConsistency.py` | 四道全绿：`profile=4 分片=10 consumer=30`；`nodes=258 services=830 consumers=120`；`entries=0 baseline=0`；既有门禁 `258 节点 / 120 消费点` |
| 门禁（负向） | 见下方「负向实验」 | 4 项全部按预期变红并指名文件/键，恢复后回绿 |
| 真机 A1/A2 | `JCC_DEBUGLOG=1 jcc.exe -p "hi"`（60s 看门狗） | `exit=10`（与改动前基线一致，无 key 的既有退出码），耗时 `5184ms`，未触发超时 |
| 真机顺序零变化 | `[ORDER] middleware` 逐行 diff | 16 行 `[ORDER]` 与改动前基线 `.xxx/logs/p0/baseline-order.txt` **完全一致**（`diff` 无输出） |
| 埋点 | `JCC_DEBUGLOG=1` | `[PROFILE-FRAGMENT] profile=base fragments=10 nodes=258`；`[PART-CATALOG] nodes=258 services=830 parked=0 fragments=10`；`[PARKED] parked=0` |
| 故障注入接缝 | `JCC_FAULT_AT=part:chat-pipeline:chat-timing-mw jcc.exe -p hi` | `exit=1`，日志含 `[FAULT] 故障注入命中零件 'chat-pipeline:chat-timing-mw'`，无半装配（进程直接失败退出） |
| GIF/证据 | — | **未录制**：录制器属 P5（`Record-RunGif.ps1` 尚未交付）。等价证据：`.xxx/logs/p0/a1-run.err`（完整启动日志）+ `.xxx/logs/p0/baseline-order.txt` / `.xxx/logs/p0/p0-order.txt`（逐行顺序对账） |
| 未覆盖路径 | 详见下表 | 6 项，均写明原因 |

### 6.1 负向实验（故意破坏 → 红 → 恢复 → 绿）

| # | 破坏方式 | 期望 | 实测 |
|---|---|---|---|
| 1 | 删掉 `base/query.yaml` 里 `query-token-budget-mw` 一条声明，重编译后 dump | 门禁报「工厂无声明」 | `[FAIL] 工厂无声明: 1 项 —— query-pipeline:query-token-budget-mw`，退出码 1；恢复后 `[OK]` |
| 2 | 在 `base/web.yaml` 追加一个 `chat-pipeline: chat-timing-mw` 块（跨分片重复） | 分片门禁红 | `[FAIL] 节点重复声明: 'chat-pipeline:chat-timing-mw' 同时出现在 'base/chat.yaml' 与 'base/web.yaml'`；恢复后 `[OK]` |
| 3 | 外部 profile（`JCC_PROFILE_DIR`）让 `includes-files` 指向不存在的分片 | 启动 fail-closed 且指出路径 | `exit=1`，`[PROFILE-FRAGMENT] 分片不存在: 'base/no-such-fragment.yaml'` |
| 4 | 外部 profile 在自己的 `consumers` 里重复声明 `chat-pipeline:chat-timing-mw`（与内嵌分片撞车） | 启动 fail-closed 且指出两处来源 | `exit=1`，`[PROFILE-FRAGMENT] 节点重复声明: 'chat-pipeline:chat-timing-mw' 同时出现在 '...profiles-neg2\base.yaml' 与 'base/chat.yaml'` |
| 5 | 停放台账加一条缺 `adr` 的条目 / 加一条合规条目（超基线） | 两次都红 | 缺字段：`[FAIL] 停放零件 'service/IFoo' 缺少 adr`；补全后：`[FAIL] 停放数量 1 超过基线 0`；恢复后 `[OK]` |

### 6.2 未覆盖路径与原因

| 项 | 原因 |
|---|---|
| B5（同一互斥消费点声明两个 provider → 启动失败） | **判据当前不可构造**：`NodeProfileResolver` 合并 `inherits`/`includes`/`consumers` 时一律按 `id` 建字典去重，同一 `consumer:node` 无法在解析结果里出现两次；而 `provider` 契约本就允许多个**不同 id**（`sandbox-providers` 自己就声明 4 个）。引入启动期互斥 fail-fast 属行为变更，不在 P0 范围（P0 = 零行为变更）。建议在 P3/P5 单独立项。 |
| C1/C2/C3（时间回拨） | 归 P5（`TestTimeProvider` 与 `[CLOCK]` 打点未交付），本波无开关可拉。 |
| A3（连续启动/退出 50 次）、A4（启动即中断）、A5（极小终端） | 归 P5 的循环 harness；P0 只做 A1/A2 单次取证。 |
| D2（mock 500/畸形 JSON/超时） | 需 MockServer harness（P5），P0 未改网络路径。 |
| GIF 录制 | 录制器 `Record-RunGif.ps1` 属 P5 交付；本波用完整日志 + 逐行顺序 diff 作等价证据（路径见上表）。 |

### 6.3 与 TASK164 §2 冻结签名的差异（需 B/P1–P5 知悉）

1. `IPartCatalog.TryGet` 的输出参数实现为 `[NotNullWhen(true)] out PartDescriptor?`，其余签名与 TASK164 §2 逐字一致。
   原因：仓库启用可空引用类型 + `JCC11003` 禁止 `!` 抑制，`out PartDescriptor`（非可空）在「未命中返回 null」的语义下只能用抑制运算符实现。
   调用写法不变（`if (catalog.TryGet(id, out var part))`）。
2. `PartDescriptor` 字段与顺序完全按 TASK164 §2 冻结，无增减。
3. `INodeFactory` 与 `NodeFactoryAttribute.Factory` 按 §S1 冻结：`Factory` 为可选属性（`Type?`），未设置时生成器行为与现有 58 处完全一致（`sp.GetRequiredService<T>()`）。

### 6.4 实现口径说明（供后续流对账）

- **服务零件 ID**：`service/{接口短名}`；同一接口在同一编译单元内有多个实现时，自动拉长为 `service/{接口短名}/{实现短名}`（实测 `IAgentRoleNode` 8 个实现、`IAgentToolMiddleware` 5 个实现等）。这是 TASK167 §2.1「短名撞车要消歧」的具体落地。
  > 2026-12-04 更新：该拉长规则已由 [ADR 0179](../../implemented/adr/component_strategy/0179-service-partid-single-source.md) 废止 —— 目录与运行期统一为「接口短名；`IHostedService` 用实现短名」，多实现共享一个开关。
- **节点零件 ID**：`{consumer}:{nodeId}`（与 profile 声明键一致，迁移期不引入第二套 ID）。
- **dump 字段位置**：顶层 `factorySources` 已被 TASK100 的「逐键来源表」占用，若改成聚合计数会直接破坏 `Verify-NodeConsistency.py`。故聚合计数放在 `parts.factorySources = {handwritten, catalog, both}`，顶层 `factorySources` 原样保留（`只增不改` 的唯一自洽解）。
- **profile 分片嵌入**：`Composition.csproj` 改为 `resources/profiles/**/*.yaml` 通配 + `%(RecursiveDir)` 逻辑名；`NodeProfileLoader.IndexProfileResources` 把逻辑名归一化成正斜杠相对路径（Windows 的 `%(RecursiveDir)` 带反斜杠）。
- **外部覆盖语义**：外部 `JCC_PROFILE_DIR` 仍按文件名整体覆盖顶层 profile；其 `includes-files` 先按相对路径在外部目录找（同名分片整体覆盖），找不到回落内嵌。**新增能力**：外部目录可以只放一个分片文件来覆盖内嵌分片，不必整份 profile 重写。
- **故障注入接缝**：`FaultInjection.ThrowIfTargeted(partId)` 由 P0 提供最小可用实现（`abstractions_primitives_attributes/src/parts/FaultInjection.cs`，签名冻结），调用点在 `NodeServiceResolver.TryResolve`（唯一解析入口）。P5/B 接管语义增强时保持签名不变即可。

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策: P1 的「185 处 F() → [NodeFactory]」采用「YAML 节点绑定 + 生成器」而非逐个实现类打标注 -->
<!-- 原因: 用户给定的文件边界只允许改 modules/composition|generators|abstractions_primitives_attributes，185 处实现类分布在 modules/apps、modules/cognition、modules/guard 等被禁止修改的目录；此外 ADR 0178 D2 的终局是「YAML 是唯一组合声明」，绑定表放数据里比逐个类标注更接近终局 -->
<!-- 替代方案: 在每个实现类上加 [NodeFactory]（TASK166 S2 原文）—— 违反文件边界，且与「删一个节点只改 YAML」目标不一致，故不采用；待所有权开放后再收敛为标注 -->
<!-- 验证: P1 阶段实施（P0 仅冻结 INodeFactory/Fatory 支持） -->

