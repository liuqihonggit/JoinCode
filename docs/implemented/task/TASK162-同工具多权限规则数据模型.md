# TASK162 同一工具多条权限规则数据模型

## 状态

实施完成（编译 / 回归 / 全仓编译通过后回填）。

## 一、审计来源

本项来自 TASK160 的 9 条权限遗留审计第 7 条：**同一工具的多条 allow / deny 规则在数据模型层被折叠，只保留最后一条**。

审计不采信文档口径，直接追到实现代码：

| 证据位置 | 事实 | 后果 |
|---|---|---|
| `modules/guard/guard_permission/core/PermissionConfig.cs` | `AutoApprovedTools` / `AutoRejectedTools` 原为 `ImmutableHamT<string, ToolPermissionRule>`，键=工具名、值=单条规则 | 数据结构本身无法表达“同一工具多条规则” |
| `modules/guard/guard_permission/tool_handlers/core/PermissionRulesFileLoader.cs` | settings 的 allow / deny 逐条 `SetItem(toolName, rule)` | `Bash(npm run:*)` 后再写 `Bash(npm test:*)`，前者被后者覆盖 |
| `modules/guard/guard_permission/tool_handlers/classification/ToolListPermissionMiddleware.cs` | 取 `rules.TryGetValue(tool)` 的单条规则判定 | 只有最后一条规则参与参数匹配 |
| `modules/guard/guard_permission/tool_handlers/safety/middlewares/WebFetchPermissionMiddleware.cs` | 遍历 `config.AutoApprovedTools.Values`（每条 value 是单规则） | 同工具多域名规则同样被折叠 |
| `modules/guard/guard_permission/core/PathPermissionChecker.cs` | 同上遍历 `.Values` | 同工具多路径规则同样被折叠 |

用户可感知现象：settings 同时配置

```json
{"current":{"permissions":{"allow":["Bash(npm run:*)","Bash(npm test:*)"]}}}
```

只有最后一条 `Bash(npm test:*)` 生效，`npm run build` 仍要求确认。

## 二、方案

### 2.1 数据模型：工具名 → 规则组

`PermissionConfig` 新增：

- `ToolPermissionRuleGroup`：`Rules: ImmutableList<ToolPermissionRule>`，按 `RuleContent`（忽略大小写）去重替换；空内容代表工具级规则。
- `ToolPermissionRuleMapExtensions`：
  - `AllRules()` — 展开全部工具的全部规则；
  - `RulesFor(tool)` — 取某工具规则组，不存在返回空列表；
  - `Upsert(rule)` — 同工具同内容替换、其余保留；
  - `AddRange(rules)` — 逐条 Upsert，同工具多条全部保留；
  - `ToToolRuleMap()` — 单规则序列投影为多规则映射（默认配置 / Builder 使用）。

`AutoApprovedTools` / `AutoRejectedTools` 类型改为 `ImmutableHamT<string, ToolPermissionRuleGroup>`。

### 2.2 加载：按组保留基线 + 全量叠加 settings

`PermissionRulesFileLoader.RebuildToolRules` 从“按工具覆盖”改为“按规则粒度重建”：

1. 对每个工具组，只保留 `Origin != Settings/Runtime` 的基线规则；
2. 再 `AddRange(settingsRules)`，同一工具的 settings 多条规则全部进入同一组；
3. 删除 settings 规则后，组内不再有该内容，热加载撤回语义与 TASK160 保持一致。

### 2.3 判定：同工具任意规则命中即命中

- `ToolListPermissionMiddleware.MatchesRule`：`rules.RulesFor(tool).Any(rule => MatchesArguments(rule.RuleContent, args))`；
- `WebFetchPermissionMiddleware` / `PathPermissionChecker`：改用 `AllRules()` 展开后再按工具名过滤；
- deny 仍优先于 allow；工具级（`RuleContent` 为空）规则仍表示整工具。

### 2.4 运行时写入

以下写入点由 `SetItem(tool, rule)` 改为 `Upsert(rule)`，保证运行时批准不清除同工具其他规则：

- `PermissionChecker.AddToAutoApproved` / `AddToAutoRejected`；
- `PermissionManager.RestoreDangerousRulesAsync` 使用 `AddRange(_strippedRules)`；
- `EngineApplicationBuilder` 的 `--allowed-tools` / `--disallowed-tools` 合并。

`PermissionManager.StripDangerousRulesAsync` 以规则为粒度收集，恢复时逐条放回。

## 三、非目标

- 不改 settings.json 的字符串规则格式（`Tool(content)` 解析仍是唯一入口）。
- 不引入规则优先级排序；同工具多规则按“任意命中”处理，deny 全局优先。
- 不改 ask 规则结构（`AskRules` 本就是列表，天然支持多条）。

## 四、验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ToolPermissionRuleGroup` + `ToolPermissionRuleMapExtensions`（`PermissionConfig.cs`） | `PermissionConfig`、Builder、Loader、Checker、Manager、Middleware | ✅ | ✅ 单测 + 全仓编译 |
| `PermissionRulesFileLoader.RebuildToolRules` 按组保留 Unknown + `AddRange` settings（`PermissionRulesFileLoader.cs`） | 启动加载 / 热加载 | ✅ | ✅ `PermissionRuleReloadAndCacheTests.CheckPermissionAsync_SameToolMultipleAllowRules_AllEffective` |
| `ToolListPermissionMiddleware.MatchesRule` 对 `RulesFor(tool)` 做 `Any`（`ToolListPermissionMiddleware.cs`） | Bash / File / 其他工具 allow/deny 判定 | ✅ | ✅ `ToolListPermissionGranularTests.Invoke_TwoPrefixRulesSameTool_BothMatch` |
| `WebFetchPermissionMiddleware` 改用 `AllRules()` | WebFetch 域名 deny/ask/allow | ✅ | ✅ Guard.Security 全量回归 |
| `PathPermissionChecker` 改用 `AllRules()` | 路径级 allow/deny 规则提取 | ✅ | ✅ Guard.Security 全量回归 |
| `PermissionChecker.AddToAutoApproved/AddToAutoRejected` 改 `Upsert` | 运行时永久批准 / 拒绝 | ✅ | ✅ `PermissionCheckerTest` / `PermissionManagerTest` |
| `PermissionManager.Strip/Restore` 规则粒度保留 | 危险工具规则临时剥离 | ✅ | ✅ `PermissionManagerTest` |
| `EngineApplicationBuilder` CLI 参数合并改 `Upsert` | `--allowed-tools` / `--disallowed-tools` | ✅ | ✅ 全仓编译 |

## 五、回归记录

### 5.1 红 → 绿

- 红测试 `CheckPermissionAsync_SameToolMultipleAllowRules_AllEffective` 在旧 `HAM<string, 单规则>` 模型下失败：`npm run build` 返回 `IsApproved=False`，失败信息“Bash(npm run:*) 必须生效”。
- 改造后该测试通过；同时新增 `ToolListPermissionGranularTests.Invoke_TwoPrefixRulesSameTool_BothMatch`，断言同一工具两条前缀规则都可放行。

### 5.2 单元 / 集成回归（全部通过）

| 测试项目 | 结果 |
|---|---|
| `Guard.Security.Tests` | 1338 / 1338 |
| `Guard.Config.Tests` | 1389 / 1389 |
| `McpToolDispatch.Tests` | 537 / 537 |
| `Host.Tests` | 1476 / 1476 |
| `NativeTui.Host.Tests` | 189 / 189 |
| `NativeTui.Tests` | 3395 / 3395 |
| `NativeGui.Core.Tests` | 423 / 423 |
| `NativeGui.Host.Tests` | 50 / 50 |
| `Integration.Tests`（权限过滤） | 29 / 29 |

### 5.3 全仓编译

`Build-AllDomains.ps1`：`solution / native_tui / native_gui(Core) / native_gui(Host)` 全部 `True`，输出“全部通过”。

<!-- 🤖 Auto Decision: 2026-11-30 -->
<!-- 决策: 用“工具名 → 规则组”嵌套模型，而不是把 key 改为复合键（tool + content） -->
<!-- 原因: 现有消费方大量按工具名 ContainsKey / Remove，保留外层工具键可最小化语义变化；组内按内容去重又满足多规则并存 -->
<!-- 替代方案: 复合键 HAM<string, rule>（key = "Bash\nnpm run:*"）— 所有工具级查询都要拆键，改动面更大且易漏 -->
<!-- 验证: 编译通过，TASK162 红测试转绿，待全量回归 -->
