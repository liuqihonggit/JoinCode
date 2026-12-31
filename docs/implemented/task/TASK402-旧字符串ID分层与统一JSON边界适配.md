# TASK402 — 旧字符串 ID 分层与统一 JSON 边界适配

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241 第四十四条；TASK359；TASK399

## 1. 问题边界

`abstractions_primitives_shared/ids` 有 80 个旧字符串强类型 ID（67 个 `readonly record struct`、13 个 `sealed record class`），存在两类重复与边界风险：

1. **无分层目录**：8 个有同领域 Entity 投影的旧 ID 与 28 个外部/协议标识、44 个局部键混在一起，难以判断哪些只允许停留在 DTO/协议边界、哪些不得纳入 `ObjectId` 映射；容易再次把旧 ID 当作第二份实体身份存储。
2. **80 份重复 JSON 转换器**：每个 ID 文件都复制一份 `HandleNull` + `Read` + `Write` 模板，差异仅在空值策略、空白校验和错误文案；新增或调整边界规则需要改 80 处。改造前 80 个文件共 5299 行。

## 2. 方案

- **分层目录**：新增 `resources/jcca/legacy_id_catalog.yaml`，为 80 个旧 ID 建立唯一分层登记：
  - `entity_boundary`（8 个：SessionId、AgentId、TaskId、TeamId、GoalId、PlanId、BuildId、SandboxId）：有同领域 Entity 投影，只允许停留在 DTO/协议/持久化边界，领域内部使用 `ObjectId`，不另存第二份对象身份。
  - `external_protocol`（28 个）：外部系统/协议/运行器标识，不纳入 `ObjectId` 映射，保留强类型并在边界解析一次。
  - `local_key`（44 个）：索引/子结构/局部键，不纳入 `ObjectId` 映射，保留强类型。
- **统一边界适配器**：新增 `ids/support/StringIdJsonConverter<TId>`，集中实现 `HandleNull`、`Read`、`Write` 与错误文案模板；80 个具体 `*IdJsonConverter` 只绑定 `From` 与 `Value` 两个入口。`ExecutionId`、`SandboxId` 的空白非法校验和 `ChunkId` 的 `字符串或 null` 文案通过小型覆写保留，JSON 线上格式与异常语义不变。
- **门禁固化**：新增 `Verify-LegacyIdCatalog.py` 校验目录对账（无缺登/重登/幽灵条目）、分层合法、每个转换器继承统一基类且无 `public override Read/Write` 样板、旧 ID 文件不直接保存 `ObjectId`；接入 `ci-architecture.yml` 静态契约门禁并同步重生成 `docs/reference/gates.md`。

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 80 个旧 ID 三层分类目录与登记对账 | `resources/jcca/legacy_id_catalog.yaml`、`Verify-LegacyIdCatalog.py` | 是 | 是（门禁通过：entity_boundary=8 / external_protocol=28 / local_key=44） |
| 单一 JSON 边界适配器基类替代 80 份转换器样板 | `StringIdJsonConverter<TId>`、80 个 `*IdJsonConverter` | 是 | 是（旧 ID 目录 5299 行 → 4497 行含 41 行基类，净减 802 行；`TypedIdJson` 契约测试 324 通过；`Abs.Core.Tests` 2368 通过） |
| 旧 ID 分层与边界适配门禁接入 CI | `Verify-LegacyIdCatalog.py`、`ci-architecture.yml`、`docs/reference/gates.md` | 是 | 是（四类校验通过；参考页 `Sync-OrgReferenceDocs.py --check` 通过；`Verify-PrimitiveCatalog.py` 基线 12901 处对账通过） |
| 全仓编译回归 | 241 个工程 | 是 | 是（`Build-AllDomains.ps1` 241/241 通过） |
