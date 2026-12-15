# TASK271 真实用户走查第三十四批 — MCP 作用域与配置失败提示收口

- 起点：`w2 = bd9a9d0d0`（#1044 合并后，= origin/main）。
- 方式：全新数据目录（`JCC_APP_DATA_FOLDER` 指向空目录 `.xxx/ux34/data1`、`data2`）默认走 Hub 托管，连续输入管理类斜杠命令的边界参数（缺参、拼错、跨作用域、越界页码、未知参数），看屏幕上是否给出「当前真能做到的下一步」。规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。
- 上一批（#1044）解决的是 Hub 空模型语境下各面板的提示一致性；本批把上批记入残余的「`/config set` 重叠消息」「`/doctor params` 越界静默」一并收掉，并集中修复 MCP 管理命令与 `/advisor`、`/install` 的引导口径。

## 1. 候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `/mcp add demo npx demo-mcp -s user` → `/mcp list` → `/mcp remove demo` | 回执「在 project 配置中未找到 MCP 服务器 'demo'」，不告诉用户该补 `-s user`；但列表里明明有 | P2「列表里有、删不掉」，修 |
| 2 | `/mcp add <name> <cmd> -t bogus` / `-t` 缺值 / 用法行 | 枚举实际支持 stdio/sse/http/websocket，但三处列表各漏一个（用法漏 websocket，缺值提示漏 sse，错误提示漏 sse） | P2 自相矛盾，统一为四项 |
| 3 | `/mcp add srv npx x -s local` | 存储层 `GetConfigPath` 把 local 映射到项目级 `.mcp.json`，回执却写「已添加到 local 配置」 | P2 假作用域，拒绝 local，只接受 user/project |
| 4 | `/config set them dark` / `custom.note dark mode` | 先「注意…写入可能失败…你是不是想用: theme？」再「设置失败…该键不在已知配置项清单」两条重叠；真实服务对未知键恒失败 | P3 上批残余，合并为一条失败消息并携带拼写建议 |
| 5 | `/doctor params abstractions 999` | 静默钳到末页（13/13），未说明请求页码越界 | P3 上批残余，头部补「请求第 999 页超出范围，已按末页显示」 |
| 6 | 空配置 `/advisor bogus` | 「无法校验顾问模型…已保存。运行 /model 查看当前可用的模型 ID」— Hub 空目录下 `/model` 自己指向 `/doctor` | P2 与上批同源，复用 `ModelAvailabilityHint.EmptyCatalogGuide` |
| 7 | `/install` 无参数 | StepFlow 用「请选择要安装的类型: 1. … 2. …」编号菜单，但不能选择，只是静态说明 | P3 措辞误导，改为「按类型确定名称再用 /install <名称>」的要点列表 |
| 8 | `/rename` `/tag` `/export` `/copy` `/session` `/resume` `/permissions` `/trust` `/hooks` `/plugin` `/worktree` `/tasks` `/profile` `/effort` `/sampling` `/vim` `/fast` `/brief` `/statusline` `/plan` `/add-dir` `/memory` `/privacy-settings` `/code-index` `/execute` `/analyze` `/generate`、顶层未知 flag/`-p`/`-h gh` | 缺参给用法、未知参数点名并给可抄示例 | 正常，未改 |
| 9 | `/worktree create` 无 git 时的 `fail: GitCommandRunner` 日志、Hub 模式下 `--vendor`/`-m` 是否硬失败、Auto 模式是否放行 `delete_path` | 历史遗留/需产品拍板 | 未动（记残余） |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `/mcp remove` 只在默认作用域 project 查，未回看其它作用域 | 未找到时调 `GetAllServersAsync` 定位登记作用域，追加「该服务器登记在 {scope} 配置中 — 请改用 /mcp remove {name} -s {scope}」 | `McpCommandTest.Execute_RemoveMissingInDefaultScope_PointsToScopeWhereServerLives` |
| 三处传输列表手写不同步 | 用法、缺值提示、错误提示统一为 `stdio, sse, http, websocket`（错误提示用 `McpTransportTypeEnumConstants` 全量枚举） | `Execute_AddWithInvalidTransport_ShowsSupportedTransports` 补 sse/websocket 断言 |
| 接受通用 `AgentMemoryScope.Local` 但 MCP 无 local 配置文件 | 新增 `IsSupportedScope` 只放行 user/project；add/remove 共用；缺值提示同步为「可选: user, project」 | `Execute_AddWithLocalScope_RejectedInsteadOfAliasingProjectConfig` |
| `/config set` 未知键先预警告再报失败，建议挂在前一条 | 去掉预警告；把 `ConfigKeyRegistry.Suggest` 结果并入唯一失败消息：「该键不在已知配置项清单，未写入；你是不是想用: theme？ 用 /config list 查看可写键」 | `ConfigCommandTest.Execute_SetUnknownKeyWithTypo_SingleFailureMessageCarriesSuggestion`（另断言不含「写入可能失败」） |
| `/doctor params` 页头未体现请求页码越界 | `page > pageCount` 时页头追加「（请求第 {page} 页超出范围，已按末页显示）」 | `DoctorCommandTest.Execute_ParamsPageBeyondLast_NotesClampedToLastPage` |
| `/advisor` 空目录引导写死 `/model` | 复用 `ModelAvailabilityHint.ResolveProvider` + `EmptyCatalogGuide`，Hub 托管指向 `/doctor`，直连无密钥指向 `/status` | `AdvisorCommandTest.Execute_UnknownModel_EmptyCatalog_GuidesToStatusInsteadOfModelList` |
| `/install` 无参用「请选择」编号菜单却没有选择交互 | Step 1 文案改为「按类型确定要装的名称，再用 /install <名称> 开始安装」+ 要点列表 + 示例 | 真机复验（无单测类） |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `McpCommand` 跨作用域定位 + 传输全量列表 + `IsSupportedScope` | `/mcp add`、`/mcp remove` | 是 | 真机（data3）：`/mcp add demo npx demo-mcp -s user` → `/mcp remove demo` 输出「在 project 配置中未找到 MCP 服务器 'demo'」+「该服务器登记在 user 配置中 — 请改用 /mcp remove demo -s user」；随后 `/mcp remove demo -s user` → 「已从 user 配置中移除」；`-s local` → 「不支持的作用域: local，支持: user, project」；`-t bogus` → 「支持: stdio, sse, http, websocket」；`/mcp add` 用法行含 `stdio\|sse\|http\|websocket` |
| `ConfigCommand.SetConfigAsync` 单条失败消息 | `/config set <未知键>` | 是 | 真机：`/config set them dark` → 仅「设置失败: them（该键不在已知配置项清单，未写入；你是不是想用: theme？ 用 /config list 查看可写键）」；`/config set custom.note dark mode` → 仅「设置失败: custom.note（该键不在已知配置项清单，未写入；用 /config list 查看可写键）」 |
| `DoctorCommand.AppendParameterCatalog` 越界说明 | `/doctor params <域> <页码>` | 是 | 真机：`/doctor params abstractions 999` → 「…第 13/13 页（每页 20 项，默认值/覆盖来自 feature_flags.yaml）（请求第 999 页超出范围，已按末页显示）」 |
| `ModelAvailabilityHint` 新消费点 | `/advisor <未校验模型>`（空目录） | 是 | 真机（data3，Hub 空目录）：`/advisor bogus` → 「当前没有可用模型清单，无法校验顾问模型 bogus；已保存。」+「Hub 没有下发可用模型 — 运行 /doctor 查看 Hub 与凭据状态（Hub 模式下 /vendor 不生效）」 |
| `InstallCommand` 无参引导 | `/install` | 是 | 真机：Step 1 输出「按类型确定要装的名称，再用 /install <名称> 开始安装:」+ 四项要点 +「例如: /install nodejs」 |
| 台账编号 TASK271 | `docs/implemented/task` | 是 | `Verify-TaskNumbering.py` `[OK]`（TASK152+ 唯一） |

## 4. 统一验证

- 真机证据：`.xxx/ux34/logs/401.txt`~`413.txt`（改前走查）；`501.txt`~`512.txt`（改后复验：501 添加 user 级 demo、502 list、503 remove 跨作用域提示、504 `-s user` 成功移除、505 local 拒绝、506 `-t bogus` 全量传输、507 add 用法、508 `them` 单条失败含建议、509 `custom.note` 单条失败、510 params 越界说明、511 advisor 空目录 /doctor、512 install 引导）。
- 定向测试：`AdvisorCommandTest|McpCommandTest|ConfigCommandTest|DoctorCommandTest` **111/111**。
- 编译：`JoinCode.csproj` 0 警告 0 错误；全仓编译与门禁见 PR CI。

## 5. 残余

1. `/worktree create` 在 git 不可用时的前置 `fail:` 日志噪音（前批遗留）。
2. Hub 模式下 `--vendor`/`-m` 是否改硬失败、Auto 模式是否放行 `delete_path` 真删除 — 需产品拍板（前批遗留）。