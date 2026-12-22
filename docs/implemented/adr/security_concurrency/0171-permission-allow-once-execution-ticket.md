# 0171 — 权限确认“允许本次”使用单次执行票据

> 根因：权限确认后的执行器会用同一 toolName + arguments 重跑一次管道。此前为关闭这次重跑的二次确认，采用了两层临时批准。
> 触发条件：涉及「权限确认“允许本次”使用单次执行票据」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：**accepted**
- 日期：2026-11-30
- 关联：[TASK161](../../task/TASK161-权限确认允许本次改为单次执行票据.md)、TASK158、ADR 0047
- 影响域：`guard.permission`、`mcp_tool_dispatch`、`native_tui`、`native_gui`、`apps.cli`

## 背景

权限确认后的执行器会用同一 `toolName + arguments` 重跑一次管道。此前为关闭这次重跑的二次确认，采用了两层临时批准：

1. `Allow` → `ApproveToolTemporarily(tool, 1min)`，按**工具名**命中；
2. `Allow/AlwaysAllow` → `ApproveLevelTemporarily(level)`，按**危险等级**命中且整个会话有效。

结果“允许本次 `Bash(npm run build)`”实际放行了 1 分钟内任意 `Bash` 命令，并让同危险等级的任意命令在整个会话内免确认。UI 处理器还因此承担了权限状态副作用。

## 决策

引入**单次执行票据**作为“用户刚确认的那一次调用”的唯一载体：

- `ToolExecutionContext.IsPermissionApprovedOnce` 默认 false；只有执行器在确认允许后的 retry 上下文置 true；
- `PermissionCheckMiddleware` 命中票据时直接放行本次管道，不查询工具级/等级批准；
- 票据随 retry 上下文销毁，不持久化、不跨调用复用；
- 删除工具级 `Allow` 临时批准与全部会话级危险等级批准；
- TUI/CLI/GUI 处理器只返回 `PermissionConfirmAction`，不再注入 `IToolPermissionManager`；
- `AlwaysAllow` 仍由执行器按 command / ruleContent 持久化作用域规则，retry 同样走单次票据。

## 备选方案（考虑过但放弃）

### A. 把临时批准时长从 1 分钟缩到几百毫秒

放弃：仍是时间窗，不保证“仅这次调用”；慢工具或并发调用仍可能被误放行。

### B. 按 `tool + arguments` 哈希做短期批准

放弃：参数哈希需要规范化（路径/URL/命令空格），碰撞与规范化分叉会把“相似调用”误当同一次；票据挂在上下文上更直接。

### C. 在处理器里记录“下一次调用”

放弃：处理器没有 `arguments`，无法精确匹配；且会让 UI 层继续持有权限状态，三端一致性无法保证。

## 后果

**正面**：

- “允许本次”语义收敛为精确的一次调用；
- 会话级等级批准消失，新增 deny 不再被旧等级批准绕过；
- 权限副作用只有执行器一个所有者，TUI/CLI/GUI 行为天然一致。

**负面 / 风险**：

- 依赖确认与 retry 在同一执行器调用栈内完成；若未来把 retry 拆成跨进程/跨回合，需要重新设计票据传递（当前架构不跨进程）。
- 工具内部若自行再次调用权限检查（非 retry 上下文），仍会正常触发确认，属预期 fail-closed。
