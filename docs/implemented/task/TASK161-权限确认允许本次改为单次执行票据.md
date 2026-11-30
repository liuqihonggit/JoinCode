# TASK161 — 权限确认“允许本次”改为单次执行票据

> 状态：实施完成 · 日期：2026-11-30 · 基线：`fe1ec1ee0`（TASK160）
> 来源：TASK160 代码审计结论 #6（Allow / AlwaysAllow 作用域过宽）
> 原则：确认结果只作用于“用户刚看到的那一次调用”；会话级危险等级批准一律移除。

## 一、问题与代码证据

| # | 问题 | 代码证据 | 影响 |
|---|------|----------|------|
| 1 | “允许本次”退化为整工具 1 分钟批准 | `PermissionConfirmationEffects.Apply` 对 `Allow` 调 `ApproveToolTemporarily(toolName, 1min)`；`PermissionManager` 的 `_approvedTools` 按工具名命中 | 用户允许 `Bash(npm run build)` 后，1 分钟内任意 `Bash` 命令免确认 |
| 2 | 会话级危险等级批准放行同类所有命令 | 同一 `Apply` 对 `Allow/AlwaysAllow` 均调 `ApproveLevelTemporarily`；`DangerousCommandProtectionMiddleware` 命中 `ApprovedLevels` 直接 `next` | 允许一次红灯命令后，整个会话内同等级命令全部免确认 |
| 3 | 处理器承担副作用，职责越界 | TUI/CLI/GUI 三个处理器都注入 `IToolPermissionManager` 并调用 `PermissionConfirmationEffects` | UI 层与权限状态耦合，三端难以保证一致 |
| 4 | 执行器明明知道“这一次”却没有票据 | `PermissionAwareToolExecutor.HandlePendingConfirmationAsync` 用同一 `toolName + arguments` 立即重跑管道，但只用工具级临时批准关闭二次确认 | 无法表达“仅这次重跑放行” |

## 二、修复设计

1. **单次执行票据**：`ToolExecutionContext.IsPermissionApprovedOnce`（默认 false）。
   - `PermissionAwareToolExecutor` 仅在确认允许后的 retry 上下文置 true；
   - `PermissionCheckMiddleware` 见到票据直接 `next`，不查工具级/会话级批准；
   - 票据随 retry 上下文结束而消失，下一次 `ExecuteAsync` 必须重新确认。
2. **处理器去副作用**：TUI / CLI / GUI 只返回用户选择，不再注入 `IToolPermissionManager`；
   删除 `PermissionConfirmationEffects`（归档到 `.xxx`）及其测试。
3. **移除会话级危险等级批准**：删除 `IToolPermissionManager.ApproveLevelTemporarily`、
   `PermissionManager` 委托、`PermissionChecker._approvedLevels/IsLevelApproved`、
   `PermissionCheckContext.ApprovedLevels`，以及 `DangerousCommandProtectionMiddleware` 的同级自动放行分支。
4. **保留 AlwaysAllow 持久化**：仍由执行器按 command / ruleContent 生成作用域规则并写 settings；
   retry 同样使用单次票据，避免持久化失败时二次弹窗。

## 三、非目标

- TASK162：同一工具多条规则的数据模型（settings 写 `Bash(npm run:*)` + `Bash(npm test:*)` 仍只保留最后一条）。
- TASK070/TASK142/TASK151 文档状态与统计修正。

## 四、四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `ToolExecutionContext.IsPermissionApprovedOnce`（`modules/mcp/mcp_tool_dispatch/core/execution/ToolExecutionContext.cs`） | `PermissionAwareToolExecutor` retry 上下文、`PermissionCheckMiddleware` | ✅ | ✅ `HandlePendingConfirmation_UserAllowOnce_TicketConsumedByRetryOnly`：首次重试成功，第二次调用重新确认并被拒 |
| 执行器确认后只发单次票据（`PermissionAwareToolExecutor.HandlePendingConfirmationAsync`） | TUI/CLI/GUI 所有确认路径 | ✅ | ✅ 同上；`UserAllowOnce_DoesNotApproveWholeToolOrLevel` 断言无临时/永久批准 |
| 处理器只返回选择、无权限副作用（TUI/CLI/GUI） | 三个宿主确认闭环 | ✅ | ✅ TUI 17/17、GUI 10/10；处理器构造不再依赖 `IToolPermissionManager` |
| 删除会话级危险等级批准（接口/管理器/Checker/中间件/上下文） | `IToolPermissionManager` 全部实现方 | ✅ | ✅ `Guard.Security.Tests` 1336/1336；同等级自动放行用例已随能力移除 |

## 五、回归记录

- 红测试：TUI `Handler_*` 3 条先失败（仍记录 `Execution` 等级批准）；执行器单次票据用例先失败（`first.IsError=True`）。
- 绿测试（均排除 `Integration/Benchmark/Flaky` 分类）：
  - `McpToolDispatch.Tests`：537/537 通过；
  - `Guard.Security.Tests`：1336/1336 通过；
  - `Guard.Config.Tests`：1389/1389 通过；
  - `NativeTui.Host.Tests`：189/189 通过；
  - `NativeTui.Tests`：3395/3395 通过；
  - `NativeGui.Core.Tests`：423/423 通过；
  - `NativeGui.Host.Tests`：50/50 通过；
  - `Host.Tests`：1476/1476 通过；
  - `Integration.Tests` 权限过滤：29/29 通过。
- 全仓编译 `Build-AllDomains.ps1`：`solution`、`native_tui`、`native_gui`（Core/Host）全部通过，输出“全部通过”。
