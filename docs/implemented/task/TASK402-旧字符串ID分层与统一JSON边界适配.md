# TASK402 — 旧字符串 ID 分层与统一 JSON 边界适配

- 状态：已完成
- 日期：2027-01-01
- 对应条例：ADR 0241 第四十四条；TASK359；TASK399

## 1. 问题边界

`abstractions_primitives_shared/ids` 有 80 个旧字符串强类型 ID（67 个 `readonly record struct`、13 个 `sealed record class`），存在四类重复与边界风险：

1. **无分层目录**：8 个有同领域 Entity 投影的旧 ID 与 28 个外部/协议标识、44 个局部键混在一起，难以判断哪些只允许停留在 DTO/协议边界、哪些不得纳入 `ObjectId` 映射；容易再次把旧 ID 当作第二份实体身份存储。
2. **80 份重复 JSON 转换器**：每个 ID 文件都复制一份 `HandleNull` + `Read` + `Write` 模板，差异仅在空值策略、空白校验和错误文案；新增或调整边界规则需要改 80 处。改造前 80 个文件共 5299 行。
3. **80 份重复 ID 本体实现**：每个类型都复制空值归一化、`Parse` 校验、`TryParse`、`CompareTo`、`New` 与空值格式化等样板，差异分散为 11 个语义变体；共享内核批次后仍有 80 个壳文件承担类型声明、成员转发与 XML 文档。
4. **80 份分散声明**：类型本体、公开成员、转换器类声明与文档重复写在 80 个文件中，总计 4273 行（含 support 内核）；新增或调整一种 ID 仍要复制整份壳文件，难以保证 11 种语义变体公开 API 完全一致。

## 2. 方案

- **分层目录**：新增 `resources/jcca/legacy_id_catalog.yaml`，为 80 个旧 ID 建立唯一分层登记：
  - `entity_boundary`（8 个：SessionId、AgentId、TaskId、TeamId、GoalId、PlanId、BuildId、SandboxId）：有同领域 Entity 投影，只允许停留在 DTO/协议/持久化边界，领域内部使用 `ObjectId`，不另存第二份对象身份。
  - `external_protocol`（28 个）：外部系统/协议/运行器标识，不纳入 `ObjectId` 映射，保留强类型并在边界解析一次。
  - `local_key`（44 个）：索引/子结构/局部键，不纳入 `ObjectId` 映射，保留强类型。
- **统一边界适配器**：`ids/support/StringIdJsonConverter<TId>` 集中实现 `HandleNull`、`Read`、`Write` 与错误文案模板；所有生成的 `*IdJsonConverter` 只绑定 `From` 与 `Value` 两个入口。`ExecutionId`、`SandboxId` 的空白非法校验和 `ChunkId` 的 `字符串或 null` 文案由生成模板的受控覆写保留，JSON 线上格式与异常语义不变。
- **共享值/解析内核**：`ids/support/StringIdValue`（空值归一化、取值、序数比较）与 `ids/support/StringIdCore`（`Parse` 校验、`TryParse` 构造、JSON 严格校验、GUID/查询/生成）是 80 个旧 ID 的唯一语义实现。67 个 struct ID 的私有存储统一为 `StringIdValue`，13 个 class ID 统一委托 `StringIdCore`。
- **源生成器单一清单**：新增 `modules/generators/string_id_generator/StringId.Generator.csproj`（Roslyn `IIncrementalGenerator`），在 `ids/LegacyIdManifest.cs` 用 80 条程序集级 `StringIdDefinition` 清单统一登记名称、11 种生成形态与类型级 XML 文档；生成器在编译期生成 80 个 ID 类型本体、公开成员、XML 文档与 `*IdJsonConverter`，继续委托 `StringIdValue` / `StringIdCore` / `StringIdJsonConverter<TId>`。原 80 个壳文件归档到 `.xxx/TASK402-old-ids/*.cs.del`，`ids` 顶层只保留单一清单；公开签名、构造可见性、异常类型/文案与 JSON 契约保持不变。生成形态：`StructComparable`（54）、`StructPlain`（9）、`StructRejectEmpty`（2）、`StructWhitespace`（1）、`StructComparableWhitespacePrivateCtor`（1）、`ClassNormalizeNewGuid`（5）、`ClassNormalizeNewGuid16`（1）、`ClassNormalizeNewQuery`（1）、`ClassNormalizeNewGuidStrictParse`（2）、`ClassToolId`（2）、`ClassStrictJson`（2）。
- **门禁固化**：`Verify-LegacyIdCatalog.py` 校验分层目录与 `LegacyIdManifest.cs` 清单一一对账（无缺登/重登/幽灵条目）、分层合法、`ids` 顶层禁止逐 ID 壳文件、生成形态白名单、共享 support 文件齐备、生成器接入共享库 Analyzer、生成模板必须委托共享内核且禁止复制原始校验/归一化实现、清单与生成器不得耦合 `ObjectId`；接入 `ci-architecture.yml` 静态契约门禁并同步重生成 `docs/reference/gates.md`。

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 80 个旧 ID 三层分类目录与登记对账 | `resources/jcca/legacy_id_catalog.yaml`、`Verify-LegacyIdCatalog.py` | 是 | 是（门禁通过：entity_boundary=8 / external_protocol=28 / local_key=44） |
| 单一 JSON 边界适配器基类替代 80 份转换器样板 | `StringIdJsonConverter<TId>`、生成器的 `*IdJsonConverter` 模板 | 是 | 是（80 个转换器全部继承统一基类；`TypedIdJson` 契约测试 324 通过） |
| 80 个旧 ID 本体语义收敛到共享值/解析内核 | `StringIdValue`、`StringIdCore`、生成的 `*Id` 类型 | 是 | 是（80 个 ID 语义全部收口到 2 个内核文件 97 行；公开 API 与 JSON 契约不变；`Abs.Core.Tests` 2368 通过；`Clock.Tests` 311 通过） |
| 80 个旧 ID 由源生成器从单一清单生成 | `StringId.Generator.csproj`、`StringIdGenerator.cs`、`ids/LegacyIdManifest.cs`、`ids/support/StringIdDefinitionAttribute.cs` | 是 | 是（80 条清单覆盖 11 种形态；80 个旧壳文件归档 `.xxx/TASK402-old-ids/`；`ids` 含 support 4273 行 → 258 行，生成器源 295 行；生成 80 个 `.g.cs` 共 3282 行仅编译期存在；`Verify-LegacyIdCatalog.py`、`Verify-PrimitiveCatalog.py`、`Verify-StyleGate.py` 通过） |
| 旧 ID 分层、生成清单与共享内核门禁接入 CI | `Verify-LegacyIdCatalog.py`、`ci-architecture.yml`、`docs/reference/gates.md` | 是 | 是（五类校验通过；参考页 `Sync-OrgReferenceDocs.py --check` 通过；`Verify-PrimitiveCatalog.py` 基线 21 类 12892 处对账通过） |
| 全仓编译回归 | 242 个工程 | 是 | 是（`Build-AllDomains.ps1` 242/242 通过） |
