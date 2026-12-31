# TASK400 — 会话作用域与插件资源表身份去重

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241 第四十四条；TASK399

## 1. 问题边界

TASK399 已收口实体专用 Registry，但仍有对象引用级重复存储：

1. `SessionScope._entities` 以 `ObjectId -> Entity` 保存完整对象，与全局 `ObjectIdManager` 身份映射重复；会话只需要保存成员关系与类型分桶。
2. `WorkflowPluginBase._resources` 以 `ObjectId -> PluginResourceBase` 保存完整对象引用，与全局身份映射重复；插件资源表只需要保存所属资源的 `ObjectId` 成员集合。

## 2. 方案

- `SessionScope` 改为只保存 `ObjectId` 成员集合与 `ObjectType -> ObjectId` 分桶索引；`Resolve`、`TryGet`、`GetAll` 统一从 `ObjectIdManager` 解析实例。
- `SessionScope.Unregister(id, expected)` 通过全局映射校验实例身份；`EntityResolver.Unregister` 先移除会话成员再移除全局对象，确保会话校验时全局对象仍可读取。
- `WorkflowPluginBase._resources` 仅保存 `ObjectId` 成员（`byte` 占位）；`Resources` 经 `EntityResolver` 解析，`ReleaseResourcesAsync` 按 ID 解析后释放。
- 补充插件资源随释放从资源表消失与会话作用域释放后计数归零的测试。

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `SessionScope` 只存 ObjectId 成员与类型分桶 | `SessionRouter`/`EntityResolver`/会话隔离测试 | 是 | 是（Abs.Core 完整测试 2362 通过；会话/实体解析测试覆盖释放后作用域计数归零） |
| `WorkflowPluginBase` 资源表只存 ObjectId 成员 | `WorkflowPluginBase`/`PluginManager`/插件资源扫描 | 是 | 是（Plugins.Tests 79 过滤测试、Guard.Config.Tests 30 过滤测试、WorkflowPluginBaseTests 13 通过） |
| 全仓构建回归 | 全仓 241 工程 | 是 | 是（241 个工程构建通过） |
