# TASK401 — 身份生命周期零泄漏与释放契约统一

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241 第四十四条；TASK403

## 1. 问题边界

TASK403 已去除作用域和插件资源表里的对象引用重复存储，但身份生命周期仍有缺口：

1. 无显式会话实体（无 `sessionId` 且无 `SessionContext`）把自身 `ObjectId` 当会话根并创建自会话作用域；实体释放只移除成员，空作用域永久留在 `SessionRouter`，独立创建/释放的实体会累积孤儿作用域。
2. `ObjectIdManager` 缺少按 `ObjectType` 的注册数量诊断，生命周期泄漏难以直接观测。
3. `SessionCache` 仍以 `ImmutableHamT<string, Entity>` 保存对象引用，与 `ObjectIdManager` 唯一身份映射重复；覆盖/移除缓存项时旧缓存实体的释放路径不统一。
4. `ServiceEntity`、`BashProcessEntity` 存在仅调用 `base.Dispose()` 的冗余释放覆写。
5. `Verify-EntityIdentity.py` 尚未禁止集合以值保存 `Entity` / `PluginResourceBase` 对象引用，存在再次引入对象级重复映射的入口。

## 2. 方案

- **临时自会话作用域回收**：`Entity` 保留既有自会话根契约（未显式会话且无 `SessionContext` 时 `SessionId` 回退自身 `ObjectId`），并标记 `OwnsSessionScope`。`EntityResolver.Register` 经 `SessionRouter.GetOrCreateScope(sessionId, ephemeral)` 创建临时作用域；`EntityResolver.Unregister` 移除成员后，若临时作用域为空则关闭并经 CAS 从路由移除。
- **并发注册闭合**：`SessionScope` 增加 `IsClosed`/`TryRegister`/`TryCloseIfEmpty`，注册与关闭双重检查；统一入口在作用域关闭时重试获取新作用域，避免关闭与并发注册产生孤立成员。显式会话作用域与 `SessionContext` 作用域保持原有保留语义。
- **身份数量诊断**：`ObjectIdManager.GetTypeCounts()` 按 `ObjectType` 汇总运行时类型索引，`EntityResolver.GetTypeCounts()` 转发该诊断入口。
- **缓存去重**：`SessionCache` 只保存 `key -> ObjectId`；读取经 `EntityResolver` 解析；`SetAsync` 用 CAS 替换 ID 并释放旧缓存实体，失败时释放新建临时缓存实体；`Contains` 结合过期判断。
- **释放契约清理**：删除 `ServiceEntity.Dispose()`、`BashProcessEntity.Dispose()` 两个仅调用基类的冗余覆写。
- **门禁扩展**：`Verify-EntityIdentity.py` 新增禁止 `ImmutableHamT`、`Dictionary`、`ConcurrentDictionary`、`ConcurrentBag` 以值保存 `Entity` / `PluginResourceBase` 对象引用的检查。

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 无显式会话实体的自会话临时作用域随释放回收 | `Entity`/`EntityResolver`/`SessionRouter`/`SessionScope`/`SessionScopeRef` | 是 | 是（`Abs.Core.Tests` 2366 通过，含 64 个独立实体释放后作用域计数归零；`Clock.Tests` 311 通过，保留主 Agent 自会话根可发现性） |
| `GetTypeCounts` 按类型诊断身份数量 | `ObjectIdManager`/`EntityResolver` | 是 | 是（`EntityResolverTests` 覆盖注册/释放后按类型计数变化） |
| `SessionCache` 只保存 ObjectId 且替换释放旧实体 | `SessionCache`/`SessionScope`/缓存实体 | 是 | 是（`SessionScopeTests` 覆盖缓存 ID 索引、替换后旧实体释放、缓存不保存 Entity 引用；`Abs.Core.Tests` 2366 通过） |
| 冗余 `Dispose` 覆写清理 | `ServiceEntity`/`BashProcessEntity` | 是 | 是（实体工程与全仓构建通过） |
| 消除对象引用级平行映射门禁 | `Verify-EntityIdentity.py` | 是 | 是（扫描 5544 个生产文件通过，与 JCC-A 第四十四条一致） |
