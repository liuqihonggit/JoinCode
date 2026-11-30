# TASK158 — 权限确认「始终允许」作用域收口

> 状态：实施完成 · 日期：2026-11-30 · 基线：`f1eaef397`（#784）
> 来源：TASK070 P1/P2 落地后的独立复核（#491 已实现解析器/前缀匹配/持久化，但 AlwaysAllow 的多宿主副作用与内容规则判定仍有语义缺口）
> 原则：确认处理器只负责采集用户决策；批准副作用由工具执行器唯一落地。内容规则只按内容命中，命中不了继续判定链（fail-closed），禁止退化成整工具放行。
> **后续变更（TASK161 / ADR 0171）**：本文“Allow → 临时批准工具 1 分钟 + 同等级会话批准”已被单次执行票据取代；会话级危险等级批准已删除，`PermissionConfirmationEffects` 已归档。AlwaysAllow 的作用域规则持久化结论仍然有效。

## 一、问题取证

| # | 现象 | 证据 | 影响 |
|---|------|------|------|
| 1 | TUI AlwaysAllow 写工具级永久规则 | `TuiPermissionConfirmationHandler.ApplyTemporaryApproval` → `ApproveToolPermanentlyAsync(toolName, null)`；随后 `PermissionAwareToolExecutor` 又按 command 写前缀规则 | `Bash(npm run build:*)` 之外的所有 Bash 也被永久放行 |
| 2 | CLI/GUI AlwaysAllow 临时整工具批准 30 分钟 | `CliPermissionConfirmationHandler`/`GuiPermissionConfirmationHandler` 对 AlwaysAllow 调 `ApproveToolTemporarily(toolName, 30min)` | 选择“始终允许 npm run”后 30 分钟内任意 Bash 免确认 |
| 3 | 运行时内容规则不进入判定集合 | `PermissionChecker.AddToAutoApproved(toolName, ruleContent)` 有内容时不把 toolName 加入 `_autoApprovedTools`；`ToolListPermissionMiddleware` 先查 `HashSet.Contains(toolName)` | AlwaysAllow 后的重试仍二次弹窗；前缀规则等于没生效 |
| 4 | 非前缀内容规则被当整工具放行 | `ToolListPermissionMiddleware.MatchesRule`：只要 `RuleContent` 不以 `:*` 结尾就 `return true` | `WebFetch(domain:example.com)` 放行任意域名；未知内容规则同样放大权限 |

## 二、收口设计

1. **单一副作用所有者**：新增 `PermissionConfirmationEffects`（abstractions/guard），TUI/CLI/GUI 共用：
   - `Allow` → 临时批准工具 1 分钟 + 同等级会话批准（维持现有“允许本次”闭环）；
   - `AlwaysAllow` → **不在处理器内批准**，由 `PermissionAwareToolExecutor` 按 `arguments.command` 或 `context.PermissionRuleContent` 生成作用域规则并持久化；
   - `Deny` → 无批准。
2. **规则内容匹配唯一实现**：`PermissionRuleParser.MatchesArguments`：
   - 工具级（`RuleContent` 空）→ 整工具命中；
   - `prefix:*` → `command` 前缀；
   - 精确内容 + `command` → 命令完全相等；
   - `domain:host` + WebFetch `url` → 主机完全相等；
   - 其余无法判定 → false（继续判定链）。
3. **运行时规则即时生效**：`AddToAutoApproved` 有内容时也把工具名加入判定集合，由内容匹配决定是否命中。
4. **执行器规则来源**：Shell 类优先 `command:*`；否则沿用 `context.PermissionRuleContent`（WebFetch `domain:host`）；都没有才工具级。

## 三、非目标

- 一次持久化多条同工具规则（`AutoApprovedTools` 仍是 `工具名 → 单规则` 数据模型；本次不扩容器）。
- settings.json 删除规则后的热加载撤回（现有 loader 只增量添加；独立问题）。
- `Allow` 档从 1 分钟整工具临时批准改为单次执行票据（涉及重试管道契约，独立任务）→ **已由 TASK161 完成**。

## 四、实施步骤

1. 红测试：`PermissionConfirmationEffectsTests`、TUI/GUI 处理器测试（AlwaysAllow 不再本地批准）、`PermissionRuleParserTests`、`ToolListPermissionGranularTests`、`PermissionCheckerTest`、`PermissionAwareToolExecutorTest`（WebFetch ruleContent 持久化）。
2. 实现 `PermissionConfirmationEffects` 并接线三个宿主。
3. 实现 `PermissionRuleParser.MatchesArguments` / `ExtractWebFetchRuleContent`，改造 `ToolListPermissionMiddleware`。
4. `PermissionChecker.AddToAutoApproved` 补集合写入；执行器补 `PermissionRuleContent` 来源。
5. 定向测试 → 受影响域全量 → 全仓编译（跨域契约）→ `jcc --selftest` 冒烟。
6. 单一 PR：代码 + 测试 + 本文档验收表。

## 五、验收表（四列强制）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `PermissionConfirmationEffects.Apply`（`modules/abstractions/guard/security/permission/PermissionConfirmationEffects.cs`） | `modules/apps/native_tui_host/TuiPermissionConfirmationHandler.cs`、`modules/apps/cli/adapters/CliPermissionConfirmationHandler.cs`、`native_gui/src/NativeGui.Core/hosting/GuiPermissionConfirmationHandler.cs` | ✅ | ✅ `PermissionConfirmationEffectsTests` 4/4；TUI `TuiPermissionConfirmationTests`、GUI `GuiPermissionConfirmationHandlerTests` 均断言 AlwaysAllow 不本地批准；真机探针选择“始终允许”后 settings 无裸 `Bash` 规则 |
| `PermissionRuleParser.MatchesArguments` / `ExtractWebFetchRuleContent`（`modules/abstractions/guard/security/permission/PermissionRuleParser.cs`） | `ToolListPermissionMiddleware`、`PermissionCheckMiddleware`、`WebFetchPermissionMiddleware` | ✅ | ✅ `PermissionRuleParserTests` 命令前缀/精确/域名矩阵；`ToolListPermissionGranularTests` 覆盖域名命中/不命中、未知规则 fail-closed、deny 前缀未命中；真机探针第二条命令仍弹确认 |
| `PermissionChecker.AddToAutoApproved(toolName, ruleContent)` 写入判定集合（`modules/guard/guard_permission/tool_handlers/core/PermissionChecker.cs`） | `PermissionAwareToolExecutor` AlwaysAllow 后的同回合重试 | ✅ | ✅ `PermissionCheckerTest` 运行时前缀规则即时生效、非匹配命令落确认；真机探针首条命令始终允许后未二次弹窗 |
| `PermissionAwareToolExecutor.ResolveAlwaysAllowRuleContent`（`modules/mcp/mcp_tool_dispatch/core/execution/PermissionAwareToolExecutor.cs`） | TUI / CLI / GUI 确认后的规则持久化 | ✅ | ✅ `PermissionAwareToolExecutorTest` 覆盖 Shell 前缀与 WebFetch `domain:example.com`；真机探针 settings 实际落盘 `bash(echo task158:*)` |

## 六、真机验收记录（ADR 0080，非 mock 单元测试）

探针：`non_deliverables_tools/scripts/task158_permission_always_allow_probe.py`

- 方式：`pywinpty` 起真实 `jcc.exe` 交互 REPL（ConPTY），本地 mock OpenAI SSE 返回两次 Bash 工具调用；隔离 `JCC_APP_DATA_FOLDER`，占住 3457 端口逼 direct fallback，`JCC_PERMISSION_MODE=default`。
- 步骤：第一条 `echo task158` 弹确认 → 数字 `2`（始终允许）→ 回合闸门 `3 pass`/`5 done` 收尾；读取 settings；第二条 `echo other` → 断言再次弹确认 → 数字 `3`（拒绝）。
- 结果：`EXIT=0`，`settings allow = ['bash(echo task158:*)']`；无裸 `Bash`；第二条命令再次弹确认。
- 该探针同时证明：内容规则即时生效、前缀规则不越权、settings 持久化格式正确、TUI 确认副作用未再写宽工具级规则。

## 七、回归结果

| 范围 | 结果 |
|------|------|
| `Guard.Security.Tests`（含新增 `PermissionConfirmationEffectsTests` / 规则矩阵） | 1347/1347 |
| `McpToolDispatch.Tests` | 536/536 |
| `NativeTui.Host.Tests` | 190/190 |
| `NativeGui.Core.Tests` | 423/423 |
| `NativeTui.Tests` | 3399/3399 |
| `Guard.Config.Tests` | 1389/1389 |
| `Host.Tests` | 1489/1489 |
| `Integration.Tests --filter FullyQualifiedName~Permission` | 29/29 |
| `Build-AllDomains.ps1`（solution + native_tui + native_gui host/core） | 全部通过（`artifacts/task158-build-all-final.log`） |


