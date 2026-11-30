# TASK160 — 权限规则热加载撤回与权限缓存一致性

> 状态：实施完成 · 日期：2026-11-30 · 基线：`ada66eec2`（#787 TASK158）
> 审计闭环：第 6 条由 TASK161（提交 `6e7fbc2b0`）修复，第 7 条由 TASK162（提交 `350f3249d`）修复，第 8/9 条文档债已同步。
> 来源：TASK158 合并后的代码审计（不采信文档口径，逐条追到加载器/判定链/缓存实现）
> 原则：settings.json 是持久化规则的唯一来源；删除规则必须撤回，规则变更必须失效旧缓存，缓存键必须覆盖权限粒度。

## 一、代码审计结论

| # | 结论 | 代码证据 | 影响 | 判定 |
|---|------|----------|------|------|
| 1 | settings 删除规则不撤回 | `PermissionRulesFileLoader.LoadAsync` 只 `SetItem`/`Add`；`Permissions` 为空直接 `return`；`PermissionChecker.SyncRuleSet` 只从“配置字典仍存在的键”同步 | 删除 allow 后进程内继续放行；删除 deny 后继续拒绝；直到重启 | 真缺陷，本次修复 |
| 2 | 规则热加载不失效权限缓存 | `PermissionManager.CheckPermissionAsync` 先查 5 分钟缓存；`PermissionChecker.RefreshRulesIfChangedAsync` 重载后只改配置，不碰 `SessionRouter` 缓存 | 新增 deny 被旧 allow 缓存掩盖最长 5 分钟 | 真缺陷，本次修复 |
| 3 | WebFetch 缓存键漏 URL | `PermissionManager.IsKeyParameter` 仅 `path/command/operation/action`；WebFetch 判定粒度是 `url` 主机 | `example.com` 批准后，`evil.com` 在同会话 5 分钟内命中同一 `web_fetch:noargs` 缓存 | 真缺陷（跨域名越权），本次修复 |
| 4 | Ask 规则重载重复累积 | `PermissionRulesFileLoader.LoadAsync` 对 `AskRules` 只 `Add`，从不清空 | 每次 settings 变更 Ask 列表成倍增长；删除 ask 规则不生效 | 真缺陷，本次修复 |
| 5 | 启动规则加载存在竞态 | `ServiceRegistration` fire-and-forget `LoadPermissionsFromSettingsAsync`；`PermissionChecker` 构造函数同时快照 mtime | 若快照早于加载完成，首次判定误判“未变化”，启动 allow 规则永久缺失 | 真缺陷，本次以“首判定必读一次”修复 |
| 6 | Allow / AlwaysAllow 作用域过宽 | `PermissionConfirmationEffects.Apply` 对 Allow `ApproveToolTemporarily(1min)` + 对两类动作 `ApproveLevelTemporarily`；后者让同危险等级所有命令会话内免确认 | “允许本次”实际放行同工具任意命令 1 分钟，并放行同等级命令整会话 | 真缺陷，已由 TASK161 修复（提交 `6e7fbc2b0`） |
| 7 | 同一工具多条规则被折叠 | `PermissionConfig.AutoApprovedTools` 为 `HAM<toolName, 单规则>`；loader 逐个 `SetItem` | settings 写 `Bash(npm run:*)` + `Bash(npm test:*)` 只有最后一条生效 | 真缺陷，已由 TASK162 修复（提交 `350f3249d`） |
| 8 | TASK070 文档状态陈旧 | 文档三批次均勾选完成，但状态仍 `proposed`；文末保留 TASK069/三级弹窗两项后续 | 待办盘点误判 | 文档债，已更新状态并区分未纳入后续 |
| 9 | TASK142/TASK151 测试数陈旧 | 文档写 `NativeTui.Tests 3393`，当前稳定基线 3395（TASK160 回归记录同为 3395） | 统计失真 | 文档债，已标注当时基线与当前基线 |

## 二、修复设计

1. **规则来源标记**：`ToolPermissionRule.Origin`（`Unknown/Settings/Runtime`）。
   - `Unknown` = 内置默认 / CLI 参数 / 测试注入，热加载保留；
   - `Settings` = settings.json 解析结果，热加载整体重建；
   - `Runtime` = 运行时永久批准，先移除，再由 settings 重建（settings 是唯一持久化源）。
2. **加载器重建而非追加**：`PermissionRulesFileLoader.LoadAsync` 先解析 settings 四段，再以“保留 Unknown + 叠加 Settings”重建 allow/deny/ask/overrides；返回 `bool` 表示读取成功，失败时调用方保留旧规则。
3. **首判定必读**：`PermissionChecker` 构造不再快照 mtime，首判定强制走一次加载，消除 fire-and-forget 竞态。
4. **规则版本信号**：`PermissionChecker.RefreshRulesIfChangedAsync()` 返回是否重建；`PermissionManager` 在查缓存前调用，变更时清空会话权限缓存、临时工具批准，并重置会话级危险等级。
5. **缓存键覆盖 URL**：`IsKeyParameter` 增加 `url`，WebFetch 不再跨域名复用。

## 三、非目标

- TASK161：Allow/AlwaysAllow 改为单次执行票据、移除会话级等级批准。
- TASK162：同工具多规则数据模型。
- TASK070/TASK142/TASK151 文档状态与统计修正。

## 四、四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `PermissionRuleOrigin` + `ToolPermissionRule.Origin`（`modules/guard/guard_permission/core/PermissionConfig.cs`） | `PermissionRulesFileLoader` 重建策略；`PermissionChecker` 运行时规则标记 | ✅ | ✅ 单测：删除 settings 规则保留 Baseline 规则 |
| `PermissionRulesFileLoader.LoadAsync` 重建 allow/deny/ask/overrides（`.../tool_handlers/core/PermissionRulesFileLoader.cs`） | `ServiceRegistration` 启动加载、`PermissionChecker` 热加载 | ✅ | ✅ 单测：删除撤回、Ask 不重复；权限域 1352 条回归 |
| `PermissionChecker.RefreshRulesIfChangedAsync` 返回变更信号 + 首判定必读（`.../core/PermissionChecker.cs`） | `PermissionChecker.CheckPermissionAsync`、`PermissionManager.CheckPermissionAsync` | ✅ | ✅ 单测：settings 删除后判定转确认 |
| `PermissionManager` 规则变更清缓存/临时批准 + URL 缓存键（`.../core/PermissionManager.cs`） | 工具执行权限前置缓存 | ✅ | ✅ 单测：新增 deny 立即生效、WebFetch 跨 URL 不共享缓存 |

## 五、回归记录

- 新增 `PermissionRuleReloadAndCacheTests`：5/5 通过（先红后绿）。
- `Guard.Security.Tests`：1352/1352 通过。
- 跨域回归（均排除 `Integration/Benchmark/Flaky` 分类）：
  - `Guard.Config.Tests`：1389/1389 通过；
  - `McpToolDispatch.Tests`：536/536 通过；
  - `NativeTui.Host.Tests`：190/190 通过；
  - `NativeGui.Core.Tests`：423/423 通过；
  - `Host.Tests`：1485/1485 通过；
  - `NativeTui.Tests`：3395/3395 通过；
  - `Integration.Tests` 权限相关过滤（`FullyQualifiedName~Permission`）：29/29 通过。
- 全仓编译 `Build-AllDomains.ps1`：`solution`、`native_tui`、`native_gui`（Core/Host）全部通过，输出“全部通过”。
