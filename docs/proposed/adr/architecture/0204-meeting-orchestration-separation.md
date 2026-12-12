# 0204. 会议编排层与通讯层分离

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口；目录地图与场景索引见该文件）

- 状态：proposed
- 日期：2026-12-12
- 决策者：用户 + 项目架构组
- 关联：[DSG061](../../design/DSG061-多模型会议系统配置驱动架构.md) · [ADR 0178](../../../implemented/adr/component_strategy/0178-parts-catalog-and-yaml-single-composition.md) · [ADR 0203](0203-fair-round-robin-speaking-scheduling.md)

## 背景

用户要把聊天室扩展为多模型会议：每成员不同模型、模型可经自定义 URL（反向代理/多端口）接入、双层额度（成员级 + 会议级默认 200 USD）、额度不足掉线、开会提示、傻瓜化 JSON 配置、代码零件化用 YML 组装。

调研发现：接入点、模型覆盖、定价、成本统计、零件化装配都已有现成基础；`IQueryServiceFactory.Create(ProviderConfig, ...)` 已是按 config 创建服务而非全局绑定。真正的问题是职责边界——把额度/模型/配置逻辑塞进 `TeamManager`，会让它同时背负"通信"与"会议编排"两种职责，且每加一种策略都要改通讯层。

## 决策

**D1 — 两层分离**：通讯层（Team/ChatRoom）只负责成员增删、消息投递、可见性、轮盘点名、水位、沉默/让贤，**不感知**额度、模型接入、掉线、配置。编排层（Meeting）作为独立零件消费 `ITeamManager`（发消息/推进轮盘/查成员），负责 JSON 配置加载、每成员连接画像、双层额度账本、掉线判定、开会提示。

**D2 — 零件化装配**：编排层各能力按 `PartKind` 登记为可替换零件（`connection-profile` / `budget-ledger` / `presence-policy` / `meeting-brief` / `round-robin-scheduler`），用 YAML profile 的 `consumers:nodes` 装配。换策略 = 换节点 id + 真机验收，不改通讯层。复用 ADR 0178 的 `NodeProfileLoader` / `JCC_PROFILE_DIR` / fail-closed 语义，不另造装配机制。

**D3 — 每成员连接画像**：成员级 `ModelRef{Provider, ModelId, Endpoint, ApiKeyEnv, QuotaUsd}` 投影成 `ProviderConfig` 后交给既有 `IQueryServiceFactory.Create`。禁止走全局单例 `ProviderCatalog.Current.CurrentModel` 发起成员发言（那会让所有成员共用一个端点/模型）。密钥只存环境变量名，不落盘明文。

## 替代方案

1. **把额度/模型逻辑塞进 TeamManager**：放弃。职责混淆，每加策略都改通讯层，违背单一职责；且通讯层已有稳定契约与持久化，爆炸半径大。
2. **另造一套装配机制**：放弃。项目已有 ADR 0178 零件目录 + YAML profile + 外部覆盖 + fail-closed，重造会分裂配置体系。
3. **所有成员共用全局 ProviderConfig.Current**：放弃。无法支持"每成员不同模型/不同端口"，直接违背核心诉求 3 和 6。
4. **明文密钥写入 meeting.json**：放弃。配置安全红线，只存环境变量名。

## 后果

- 正面：通讯层保持纯净；编排策略可插拔替换；每成员不同端点/模型成为自然结果；反向代理/多端口场景零引擎改造。
- 正面：复用已验真的零件化与端点工厂，新增代码主要是零 IO 纯逻辑零件 + DTO，可确定性单测。
- 负面：多一层编排层与数据同步（配置 → 连接画像 → 通讯层字段）；JSON schema 与 YAML profile 需要同时维护（配置与装配分离是刻意代价）。
- 中性：额度双层规则（成员级先扣、会议池后扣）与掉线语义写在 DSG061，属于业务规则，不进 ADR。
