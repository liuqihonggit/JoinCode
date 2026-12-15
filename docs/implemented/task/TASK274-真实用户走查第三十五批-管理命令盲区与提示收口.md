# TASK274 真实用户走查第三十五批 — 管理命令盲区与提示收口

- 起点：`w2 = 5e867cb00`（#1045 合并后，= origin/main）。
- 编号说明：主干并行合入的 #1045 新增 TASK272（删除主管AI审核与PowerShell直拦）并把第三十四批台账（原 TASK271）更名为 TASK273；本批随之顺延为 TASK274。
- 方式：全新数据目录（`JCC_APP_DATA_FOLDER` 指向空目录 `.xxx/ux35/data1`~`data6`）默认走 Hub 托管，覆盖 `/help` 里尚未走查的管理/诊断/系统类命令及边界参数（缺参、多余参数、未知子命令、空会话操作）。规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。
- 上一批（#1046）收口 MCP 作用域与配置失败提示；本批把管理/诊断类命令的「无下一步」「文案与技术错误脱节」补齐。

## 1. 候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | 空配置（Hub 默认）裸 `/login` | 先列 7 个可登录供应商，紧接着「不支持的提供商: hub / 支持的提供商: …」 | P2 Hub 是路由不是可登录供应商，裸 `/login` 应回落默认 openai，修 |
| 2 | 空会话 `/rewind 1` | 「撤回失败：消息索引 1 超出范围 [0, 0]」— 技术范围对空会话无意义 | P3 与 `/rewind` 的「当前没有可撤回的对话」口径不一致，修 |
| 3 | `/workflows status nosuch` | 「未找到工作流执行记录」后只提示「使用 /workflows list 查看已加载的工作流」— list 展示的是插件名不是运行 ID | P3 补「工作流 ID 来自 /workflows run 的输出」，修 |
| 4 | `/plugin enable nosuch` / `/plugin uninstall nosuch` | 只回「插件 'nosuch' 未加载」，不告诉去哪看已加载插件 | P3 补「使用 /plugin list 查看当前已加载的插件」，修 |
| 5 | `/plugin disable McpInit` → 新进程 `/plugin list` | 回执写「重启后生效」，重启后插件仍列「已加载」；检索全仓确认 `plugins.disabledPlugins` 只有 PluginCommand 读写，启动加载链（`PlanPluginLoads`）从未消费，且清单 id（`mcp-init`）与展示名（`McpInit`）不同名 | P2 功能性缺陷，涉及 engine 插件清单映射与跨模块加载门控，本批记残余待专项处理 |
| 6 | `/help bogus` `/files` `/diff` `/diff cached` `/review` `/security-review` `/commit` `/tools` `/skills` `/agents` `/switch` `/bridge` `/stats` `/cost` `/usage` `/summary` `/history` `/thinkback` `/fork` `/theme` `/debuglog` `/env` `/goal` `/room` `/session` `/profile` `/privacy-settings` `/hooks` `/statusline` 等 | 缺参给用法、未知操作给可用清单，空态给下一步；多余参数统一「未知参数: X。用法: …」 | 正常，未改 |
| 7 | `/tools --bogus` | 当作关键词搜索返回「没有名称或描述匹配」 | 符合 `/tools [关键词]` 定义，未改 |
| 8 | `/worktree create` 无 git 的 `fail: GitCommandRunner` 日志、Hub 模式下 `--vendor`/`-m` 是否硬失败、Auto 模式是否放行 `delete_path` | 历史遗留/需产品拍板 | 未动（记残余） |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 裸 `/login` 默认供应商直接取当前会话 vendor，Hub 模式取到 `hub` 这个非登录供应商 | `PickProviderName` 仅在 `IProviderDefinitionRegistry.TryGet(configured)` 命中时用当前 vendor，否则回落默认 `openai` | `LoginCommandTest.Execute_EmptyArgs_HubVendor_FallsBackToOpenAiInsteadOfReportingHubUnsupported` |
| `/rewind <n>` 空会话在 RewindService 返回 `[0, 0]` 索引范围文案 | `RewindToMessageIndex` 读取计数后区分 `count == 0` 返回「当前没有可撤回的对话」，非空越界保留原范围提示 | `ChatContextManagerRewindTests.RewindToMessageIndex_EmptyHistory_ReportsNothingToRewind` |
| status 查不到时复用 run 的 list 提示，未说明运行 ID 来源 | 在 list 提示后追加「工作流 ID 来自 /workflows run 的输出」 | `WorkflowsCommandTest.Execute_Status_UnknownWorkflow_ShowsNotFoundInsteadOfFakeFailed` 补断言 |
| 插件未加载只报错误不给出下一步 | `/plugin enable` / `disable` / `uninstall` 未加载分支统一追加「使用 /plugin list 查看当前已加载的插件」 | `PluginCommandTest` 两处补断言 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `LoginCommand.PickProviderName` 供应商回落 | 裸 `/login` | 是 | 真机（data6，Hub 默认）：列 7 个供应商后进入「=== 登录到 openai ===」并提示输入 API Key，不再出现「不支持的提供商: hub」 |
| `RewindService.RewindToMessageIndex` 空会话文案 | `/rewind <n>` | 是 | 真机：空会话 `/rewind 1` → 「撤回失败：当前没有可撤回的对话」 |
| `WorkflowsCommand` 状态未找到提示 | `/workflows status <id>` | 是 | 真机：`/workflows status nosuch` → 「未找到工作流执行记录：nosuch」+「使用 /workflows list 查看已加载的工作流」+「工作流 ID 来自 /workflows run 的输出」 |
| `PluginCommand` 未加载下一步提示 | `/plugin enable` / `disable` / `uninstall` | 是 | 真机：`/plugin enable nosuch`、`/plugin uninstall nosuch` 均在「插件 'nosuch' 未加载」后追加「使用 /plugin list 查看当前已加载的插件」 |
| 台账编号 TASK274 | `docs/implemented/task` | 是 | `Verify-TaskNumbering.py` `[OK]`（TASK152+ 唯一） |

## 4. 统一验证

- 真机证据：`.xxx/ux35/logs/help.txt`、`w1.txt`~`w34.txt`（第一批命令）、`w101.txt`~`w128.txt`（第二批）、`w201.txt`~`w220.txt`（第三批）、`w301.txt`~`w322.txt`（多余参数）、`w401.txt`~`w405.txt`（改后复验）。
- 定向测试：`LoginCommandTest|PluginCommandTest|WorkflowsCommandTest` **59/59**；`ChatContextManagerRewindTests` **14/14**。
- 编译：`JoinCode.csproj` 0 警告 0 错误；全仓编译与门禁见 PR CI。

## 5. 残余

1. **`/plugin disable` 实际不生效（P2 功能缺陷）**：`disabledPlugins` 只被 PluginCommand 读写，启动加载链未消费；且 `resources/composition/plugins.yaml` 的 id（如 `mcp-init`、`code-index`）与界面展示名（`McpInit`、`CSharpLanguage`）不同名，需要增加展示名/禁用判定元数据并在 `PlanPluginLoads` 过滤，专项处理。
2. `/worktree create` 在 git 不可用时的前置 `fail:` 日志噪音（前批遗留）。
3. Hub 模式下 `--vendor`/`-m` 是否改硬失败、Auto 模式是否放行 `delete_path` 真删除 — 需产品拍板（前批遗留）。