# TASK165 — P0 基座：零件目录、冻结接口、Profile 分片、门禁

> 总纲：[TASK164](TASK164-零件化总纲-零件目录与YAML单一装配.md) · ADR：[0178](../adr/0178-parts-catalog-and-yaml-single-composition.md)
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

| 项 | 命令 | 结果 |
|---|---|---|
| 编译 | | |
| 节点对账 | | |
| 分片解析 | | |
| 门禁（含负向） | | |
| 真机 | | |
| GIF/证据 | | |
| 未覆盖路径 | | |
