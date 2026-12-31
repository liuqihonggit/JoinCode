# TASK402 — 旧字符串 ID 分层与统一 JSON 边界适配

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241 第四十四条；TASK359；TASK399

## 1. 问题边界

`abstractions_primitives_shared/ids` 有 80 个旧字符串强类型 ID（67 个 `readonly record struct`、13 个 `sealed record class`），存在三类重复与边界风险：

1. **无分层目录**：8 个有同领域 Entity 投影的旧 ID 与 28 个外部/协议标识、44 个局部键混在一起，难以判断哪些只允许停留在 DTO/协议边界、哪些不得纳入 `ObjectId` 映射；容易再次把旧 ID 当作第二份实体身份存储。
2. **80 份重复 JSON 转换器**：每个 ID 文件都复制一份 `HandleNull` + `Read` + `Write` 模板，差异仅在空值策略、空白校验和错误文案；新增或调整边界规则需要改 80 处。改造前 80 个文件共 5299 行。
3. **80 份重复 ID 本体实现**：每个类型都复制空值归一化、`Parse` 校验、`TryParse`、`CompareTo`、`New` 与空值格式化等样板，差异分散为 11 个语义变体；TASK402 前一批只统一了 JSON 转换器，80 个 ID 文件仍有 1893 行非注释代码。调整任一校验或归一化规则仍需要改 80 处。

## 2. 方案

- **分层目录**：新增 `resources/jcca/legacy_id_catalog.yaml`，为 80 个旧 ID 建立唯一分层登记：
  - `entity_boundary`（8 个：SessionId、AgentId、TaskId、TeamId、GoalId、PlanId、BuildId、SandboxId）：有同领域 Entity 投影，只允许停留在 DTO/协议/持久化边界，领域内部使用 `ObjectId`，不另存第二份对象身份。
  - `external_protocol`（28 个）：外部系统/协议/运行器标识，不纳入 `ObjectId` 映射，保留强类型并在边界解析一次。
  - `local_key`（44 个）：索引/子结构/局部键，不纳入 `ObjectId` 映射，保留强类型。
- **统一边界适配器**：新增 `ids/support/StringIdJsonConverter<TId>`，集中实现 `HandleNull`、`Read`、`Write` 与错误文案模板；80 个具体 `*IdJsonConverter` 只绑定 `From` 与 `Value` 两个入口。`ExecutionId`、`SandboxId` 的空白非法校验和 `ChunkId` 的 `字符串或 null` 文案通过小型覆写保留，JSON 线上格式与异常语义不变。
- **共享值/解析内核**：新增 `ids/support/StringIdValue`（空值归一化、取值、序数比较）与 `ids/support/StringIdCore`（`Parse` 校验、`TryParse` 构造、JSON 严格校验、GUID/查询/16 位标识生成），作为 80 个旧 ID 的唯一语义实现。67 个 struct ID 的私有存储统一为 `StringIdValue`，13 个 class ID 统一委托 `StringIdCore`；各 ID 文件只保留公开 API 转发与 XML 文档，公开签名、构造可见性、异常类型/文案与 JSON 行为保持不变。
- **门禁固化**：扩展 `Verify-LegacyIdCatalog.py` 校验目录对账（无缺登/重登/幽灵条目）、分层合法、每个转换器继承统一基类且无 `public override Read/Write` 样板、旧 ID 文件不直接保存 `ObjectId`、旧 ID 文件禁止复制空值归一化/参数校验/序数比较/GUID 生成/空值格式化逻辑且必须委托 `StringIdCore`；接入 `ci-architecture.yml` 静态契约门禁并同步重生成 `docs/reference/gates.md`。

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 80 个旧 ID 三层分类目录与登记对账 | `resources/jcca/legacy_id_catalog.yaml`、`Verify-LegacyIdCatalog.py` | 是 | 是（门禁通过：entity_boundary=8 / external_protocol=28 / local_key=44） |
| 单一 JSON 边界适配器基类替代 80 份转换器样板 | `StringIdJsonConverter<TId>`、80 个 `*IdJsonConverter` | 是 | 是（旧 ID 目录 5299 行 → 4273 行含 support 内核 160 行，净减 1026 行；`TypedIdJson` 契约测试 324 通过；`Abs.Core.Tests` 2368 通过） |
| 80 个旧 ID 本体语义收敛到共享值/解析内核 | `StringIdValue`、`StringIdCore`、80 个 `*Id` 文件 | 是 | 是（80 个 ID 非注释代码 1893 行 → 1550 行，语义实现全部收口到 2 个内核文件 119 行；公开 API 与 JSON 契约不变；`Abs.Core.Tests` 2368 通过；`TypedIdJson` 324 通过） |
| 旧 ID 分层、边界适配与共享内核门禁接入 CI | `Verify-LegacyIdCatalog.py`、`ci-architecture.yml`、`docs/reference/gates.md` | 是 | 是（五类校验通过；参考页 `Sync-OrgReferenceDocs.py --check` 通过；`Verify-PrimitiveCatalog.py` 基线 21 类 12892 处对账通过） |
| 全仓编译回归 | 241 个工程 | 是 | 是（`Build-AllDomains.ps1` 241/241 通过） |
