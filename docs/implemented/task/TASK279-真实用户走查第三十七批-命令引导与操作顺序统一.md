# TASK279 真实用户走查第三十七批 — 命令引导与操作顺序统一

- 起点：`w2 = 852de4d16`（#1051 合并后，= origin/main）。
- 方式：全新数据目录（`JCC_APP_DATA_FOLDER` 指向空目录 `.xxx/ux37/data4`）真机逐命令走查 97 个斜杠命令的帮助、空参行为、错误输入与下一步提示。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 问题与判定

| # | 输入/路径 | 修复前现象 | 判定 |
|---|-----------|------------|------|
| 1 | `/help model` | 输出 `用法: /model [list|model-id|default|info]` 后又重复 `参数: [list|model-id|default|info]`，无参数含义 | P2 帮助信息空洞，修 |
| 2 | `/help config`、`/help permissions`、`/help mcp`、`/help trust` | 只有一行 arg token 列表，子命令含义/参数说明/示例全无，源码里 `[ChatCommandArg]` 已含描述却进不了帮助 | P2 帮助不可读，修 |
| 3 | `/plan`、`/plan bogus` | 无参数静默进入计划模式；拼错的子命令被当成计划目标输出「已进入计划模式 / 目标: bogus」 | P2 误操作风险，修 |
| 4 | `/privacy-settings`、`/sampling`、`/assistant` | 只显示当前状态，不告诉用户如何修改/开关 | P3 缺下一步引导，修 |
| 5 | `/plugin`、`/config`、`/mcp`、`/trust`、`/memory`、`/worktree` | 帮助枚举顺序与生命周期不一致（如 `get|set|list|remove`），未知操作支持列表同序 | P3 操作顺序混乱，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `/help <命令>` 只渲染 `ArgumentHint` 原始 token | `ChatCommandAttribute` 新增 `Examples`；`ChatCommandBase` 用 `Lazy` 反射读取 `[ChatCommandArg]` 并映射为 `ChatCommandArgumentInfo`；`ChatCommandRegistry.ChatCommandInfo` 携带 `Arguments`/`Examples`；`HelpCommand` 输出结构化「参数」（类型/必填/默认/描述/可选值/数组元素）与「示例」，无结构化参数时不再重复输出与 `Usage` 相同的原始 hint | `HelpCommandTest` 新增 2 条（`/help plan` 结构化参数与无重复、`/help config` 生命周期顺序） |
| `/plan` 无参 toggle、未知子命令当目标 | 无参数改为查询并展示状态（含下一步提示）；未知子命令输出「未知操作 + 用法 + 进入计划模式正确写法」；删除 `TogglePlanModeAsync`；补充 `Examples` 与 action 描述；状态输出追加下一步操作 | `PlanCommandTest` 新增 2 条（无参不调用 Enter、未知子命令不带入目标） |
| 状态类命令缺修改语法 | `/privacy-settings` 补修改语法行与未知设置用法；`/sampling` 补修改与重置语法；`/assistant` 补开启/关闭提示；均补 `Examples`/参数描述 | `PrivacySettingsCommandTest`、`SamplingCommandTest` 增加断言 |
| 多子命令枚举顺序与生命周期不一致 | `ConfigCommand`（list/get/set/remove）、`TrustCommand`（list/add/remove/clear）、`PermissionsCommand`（动作描述 6 项与参数语法）、`PluginCommand`（list/install/enable/disable/uninstall）、`McpCommand`（list/status/add/enable/disable/reconnect/remove 与 add 完整语法）、`MemoryCommand`（list/search/add/edit/open/db/stats/health/cleanup）、`WorktreeCommand`（list/create/status/remove/cleanup）统一 Usage/Enum/未知提示并补 `Examples`；其余 13 个命令补参数描述或示例 | `TrustCommandTest`、`PluginCommandTest`、`McpCommandTest`、`MemoryCommandTest` 更新断言；`Gen-UserReferenceDocs.py` 刷新参考页 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 结构化参数信息 + 示例元数据 | `ChatCommandBase.Arguments/Examples`、`ChatCommandRegistry` | 是 | 是：真机 `/help model`、`/help config`、`/help permissions`、`/help mcp`、`/help trust`、`/help plan`、`/help memory` 均输出结构化参数块、可选值与示例，无重复参数行 |
| 富帮助渲染 | `HelpCommand.ShowCommandHelp` | 是 | 是：见 `.xxx/ux37/logs/v_batch.txt` 各 `/help <命令>` 段 |
| `/plan` 安全默认与错误引导 | `PlanCommand` | 是 | 是：真机 `/plan` → 状态「已关闭」+ 下一步；`/plan bogus` → 未知操作 + 正确写法；`PlanCommandTest` 2 条断言 Enter 从未调用 |
| 状态命令下一步提示 | `PrivacySettingsCommand`、`SamplingCommand`、`AssistantCommand` | 是 | 是：真机空参分别输出修改语法/重置语法/开启语法 |
| 多子命令操作顺序与示例 | 7 个多子命令 + 13 个命令元数据 | 是 | 是：真机 `/plugin bogus`、`/mcp bogus`、`/config bogus` 输出新顺序支持列表；参考页与 CLI 帮助文本已刷新并通过门禁 |

## 4. 统一验证

- 真机证据：`.xxx/ux37/logs/v_batch.txt`（全新数据目录 `data4`，14 条命令原样输出）。
- 定向测试：`HelpCommandTest`、`PlanCommandTest`、`PrivacySettingsCommandTest`、`SamplingCommandTest`、`AssistantCommandTest`、`TrustCommandTest`、`PluginCommandTest`、`McpCommandTest` 共 **140/140** 通过；`MemoryCommandTest` 元数据用例修复后通过。
- 组合层全量：**1517/1518** 通过；唯一失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 报出本机真实 `deepseek` 凭据被上游拒绝，与本批改动无关，待 CI 干净环境确认。
- 编译：`JoinCode.csproj` 0 警告 0 错误；`Build-AllDomains.ps1 -Mode Fast` 239 工程通过。
- 门禁：`Verify-TaskNumbering.py`、`Verify-ConstClassification.py`、`Verify-FeatureFlagCatalog.py`、`Verify-ExplicitOrder.py`、`Verify-SlashCommandPolicies.py`、`Gen-UserReferenceDocs.py --check` 通过。

## 5. 残余

1. 部分高级命令（`/agents`、`/room`、`/bridge`、`/ultraplan` 等）仍未补典型示例，留待下一批按真实用户走查优先级继续。
2. `/help` 顶部总览与分类列表尚未对子命令给出一步直达的常用入口提示，留待走查确认。