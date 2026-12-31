# TASK399 — ObjectId 唯一身份映射与实体 Registry 收编

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241 第四十四条；TASK398

## 1. 问题边界

TASK398 已统一对象引用与强类型边界，但进程内身份映射仍有重复与生命周期缺口：

1. `ObjectIdManager` 的 `Register` 遇重复 ObjectId 静默跳过，`Unregister` 只按 ID 删除；旧实例释放可能误删同 ID 新实例。
2. `_typeIndex` 以 `Register<T>` 的声明类型建索引，经 `EntityResolver.Register(Entity)` 注册的实体全部落在 `Entity` 桶，按具体实体类型查询不可靠。
3. 16 个实体专用 `Registry` 继承 `MapRegistry<ObjectId,T>`，各自再存一份对象字典，状态变更靠 `SecondaryIndex` 和手工 `Add/Remove/Reindex` 同步。
4. `McpOutputStorage` 与 `BinaryContentStorage` 每次持久化都新建 `FileContentEntity` 且从不释放，静态身份映射会无界增长；`EntityReaper` 与 `PluginResourceScanner` 仍直接访问底层映射。
5. `SessionScope._entities` 以 `ObjectId -> Entity` 保存完整对象，`WorkflowPluginBase._resources` 以 `ObjectId -> PluginResourceBase` 保存引用，均与全局 `ObjectIdManager` 身份映射重复。
6. 无显式会话实体（无 `sessionId` 且无 `SessionContext`）把自身 `ObjectId` 当会话根并创建自会话作用域；实体释放只移除成员，空作用域永久留在 `SessionRouter`，独立创建/释放的实体会累积孤儿作用域。
7. `SessionCache` 仍以 `ImmutableHamT<string, Entity>` 保存对象引用；`ObjectIdManager` 缺少按 `ObjectType` 的注册数量诊断，生命周期泄漏难以直接观测。

## 2. 方案

- **唯一身份映射**：`ObjectIdManager` 是唯一 `ObjectId -> object` 存储；同一实例重复注册幂等，不同实例占用同一 ObjectId 抛 `InvalidOperationException`；`Unregister(id, expected)` 校验实例身份；类型索引改按运行时类型记录并支持可赋值类型查询。
- **唯一入口**：`EntityResolver` 暴露 `GetAll<T>`、`Count`、`IsRegistered`、`Clear`；`EntityReaper` 与 `PluginResourceScanner` 全部改走该入口。
- **Registry 收编**：新增 `EntityRegistryView<TEntity>` 只查询 `EntityResolver`，不持有字典；16 个实体专用 Registry 保留原类名与查询/转换方法，改继承该视图，实体构造/释放不再手工维护第二份映射。
- **生命周期**：文件内容规范记录在存储方法内使用 `await using` 并在投影 DTO 后释放；存储路径关闭会话作用域注册，避免独立临时记录留下孤儿 scope。
- **会话作用域与插件资源表去重**：`SessionScope` 只保存 `ObjectId` 成员集合与 `ObjectType -> ObjectId` 分桶索引，`Resolve`/`TryGet`/`GetAll` 统一从 `ObjectIdManager` 解析；`WorkflowPluginBase._resources` 只保存 `ObjectId` 成员，资源解析与卸载释放统一经 `EntityResolver`。
- **临时自会话作用域回收**：`Entity` 保留既有自会话根契约并标记 `OwnsSessionScope`；`EntityResolver.Register` 经 `SessionRouter.GetOrCreateScope(sessionId, ephemeral)` 创建临时作用域；`EntityResolver.Unregister` 移除成员后，若临时作用域为空则关闭并经 CAS 从路由移除。`SessionScope` 增加 `IsClosed`/`TryRegister`/`TryCloseIfEmpty` 处理关闭与并发注册竞态，显式会话作用域与 `SessionContext` 作用域保持原有保留语义。
- **身份数量诊断与缓存去重**：`ObjectIdManager.GetTypeCounts()` 按 `ObjectType` 汇总运行时类型索引，`EntityResolver.GetTypeCounts()` 转发该入口；`SessionCache` 只保存 `key -> ObjectId`，`SetAsync` 用 CAS 替换 ID 并释放旧缓存实体，失败时释放新建临时缓存实体，`Contains` 结合过期判断。
- **释放契约清理**：删除 `ServiceEntity.Dispose()`、`BashProcessEntity.Dispose()` 两个仅调用基类的冗余覆写。
- **门禁**：新增 `Verify-EntityIdentity.py`，禁止生产代码在身份底座外直接访问 `ObjectIdManager`，禁止以 `ObjectId` 为键的平行 `MapRegistry`/`SecondaryIndex`、实体层手工注册，以及集合按值保存 `Entity`/`PluginResourceBase` 对象引用。

## 3. 分批计划

| 阶段 | 工作项 | 具体内容 | 退出判据 | 状态 |
|---|---|---|---|---|
| P0 身份映射正确性 | 注册/注销/类型索引 | 重复注册快速失败；实例安全注销；运行时类型索引与可赋值查询；补充身份映射测试 | `EntityResolverTests` 覆盖重复注册、实例安全注销、类型查询与释放；实体工程编译通过 | 已完成 |
| P1 唯一入口 | `EntityResolver` 门面 | 增加 `GetAll<T>`/`Count`/`IsRegistered`/`Clear`；迁移 `EntityReaper`、`PluginResourceScanner` 与注释口径 | 生产代码除 `entity_base` 外零直接 `ObjectIdManager.` 访问 | 已完成 |
| P2 Registry 收编 | `EntityRegistryView` + 16 个 Registry | 删除实体专用 `MapRegistry<ObjectId,T>`/`SecondaryIndex` 主存储，改查询视图；移除实体构造 `Registry.Add` 与 `Dispose` 清理 | 生产代码零 `MapRegistry<ObjectId`/`SecondaryIndex<ObjectId`；相关实体/执行/Worktree 测试通过 | 已完成 |
| P3 生命周期与门禁 | 文件记录 + 静态门禁 | 临时 `FileContentEntity` `await using` 释放并跳过会话作用域；新增 `Verify-EntityIdentity.py`；更新 TASK 索引 | 二进制内容测试通过；门禁通过；全仓构建通过 | 已完成 |
| P4 对象引用级去重 | 会话作用域 + 插件资源表 | `SessionScope` 仅存 ObjectId 成员与类型分桶；`WorkflowPluginBase._resources` 仅存 ObjectId 成员并统一经 `EntityResolver` 解析释放 | 会话/插件资源释放测试通过；无对象级平行映射 | 已完成 |
| P5 生命周期与释放契约 | 临时自会话作用域 + 缓存 + 诊断 + 门禁 | 空临时自会话作用域随实体释放关闭回收；`SessionCache` 仅存 ObjectId 并在替换时释放旧实体；新增 `GetTypeCounts`；删除冗余 `Dispose`；门禁禁止集合按值保存对象引用 | `EntityResolverTests`/`SessionScopeTests` 覆盖作用域归零、类型计数、缓存替换释放；全仓构建与门禁通过 | 已完成 |

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ObjectIdManager` 唯一身份映射与实例安全注册/注销 | `EntityResolver`/`SessionScope`/`Entity`/全局测试 | 是 | 是（`EntityResolverTests` 覆盖重复注册抛错、旧实例注销不误删、运行时类型查询与释放移除） |
| `EntityResolver` 统一查询门面 | `EntityReaper`/`PluginResourceScanner`/实体视图/消费方 | 是 | 是（生产代码零绕过访问；插件资源扫描 8 用例通过） |
| `EntityRegistryView` 与 16 个实体 Registry 收编 | Build/Cron/Mcp/Notification/Permission/Repo/Sandbox/ShellTask/Session/Task/Goal/Plan/Cache/ToolExecution/Team/Worktree | 是 | 是（实体工程与全仓 241 工程构建通过；Worktree 123、MCP 工具执行 45、Infra 工具执行/Registry 45 用例通过） |
| 临时 `FileContentEntity` 生命周期收口 | `McpOutputStorage`/`BinaryContentStorage` | 是 | 是（二进制内容存储 51 用例通过；记录在投影后自动释放且不创建孤儿会话作用域） |
| `SessionScope` 只存 ObjectId 成员与类型分桶 | `SessionRouter`/`EntityResolver`/会话隔离测试 | 是 | 是（`Abs.Core.Tests` 2368 通过；会话/实体解析测试覆盖释放后作用域计数归零） |
| `WorkflowPluginBase` 资源表只存 ObjectId 成员 | `WorkflowPluginBase`/`PluginManager`/插件资源扫描 | 是 | 是（插件资源释放测试覆盖资源随释放消失；`Plugins.Tests` 193 通过，5 个 `NativePluginHostE2ETests` 依赖本地未发布 Native DLL） |
| 无显式会话实体的自会话临时作用域随释放回收 | `Entity`/`EntityResolver`/`SessionRouter`/`SessionScope`/`SessionScopeRef` | 是 | 是（`Abs.Core.Tests` 2368 通过，含 64 个独立实体释放后作用域计数归零；`Clock.Tests` 311 通过，保留主 Agent 自会话根可发现性） |
| `GetTypeCounts` 按类型诊断身份数量 | `ObjectIdManager`/`EntityResolver` | 是 | 是（`EntityResolverTests` 覆盖注册/释放后按类型计数变化） |
| `SessionCache` 只保存 ObjectId 且替换释放旧实体 | `SessionCache`/`SessionScope`/缓存实体 | 是 | 是（`SessionScopeTests` 覆盖缓存 ID 索引、替换后旧实体释放、缓存不保存 Entity 引用） |
| 冗余 `Dispose` 覆写清理 | `ServiceEntity`/`BashProcessEntity` | 是 | 是（实体工程与全仓构建通过） |
| 唯一身份映射与对象引用级平行映射静态门禁 | `non_deliverables_tools/scripts/Verify-EntityIdentity.py` | 是 | 是（扫描 5546 个生产文件通过；与 JCC-A 第四十四条一致） |
