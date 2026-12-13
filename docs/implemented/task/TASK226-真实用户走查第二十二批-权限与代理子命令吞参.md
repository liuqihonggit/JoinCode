# TASK226 真实用户走查第二十二批 — 权限、代理与登录状态

- 起点：`w2 = 6ccfc9b7d`（已合并 MockServer 与治理两批 PR，工作区干净）。
- 方式：用户删除全部编译产物后重新编译，再一次性扫 17 项，集中修 18 条参数/入口分支并补测试。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 本轮扫到的 17 个候选

| # | 输入 | 现象 | 判定 |
|---|------|------|------|
| 1 | `/permissions list extra` | 忽略 `extra`，直接渲染规则/工作区 | P2 静默吞参，修 |
| 2 | `/permissions ls extra` | 同上 | P2 静默吞参，修 |
| 3 | `/permissions clear extra` | 忽略 `extra`；交互模式下进入确认后仍会清空规则 | P1 破坏性吞参，修 |
| 4 | `/permissions workspace list extra` | 忽略 `extra`，渲染工作区 | P2 静默吞参，修 |
| 5 | `/permissions workspace show extra` | 同上 | P2 静默吞参，修 |
| 6 | `/permissions workspace clear extra` | 忽略 `extra`，仍清空额外工作目录 | P1 破坏性吞参，修 |
| 7 | `/permissions pending list extra` | 忽略 `extra`，仍列待确认票据 | P2 静默吞参，修 |
| 8 | `/permissions pending approve-all extra` | 忽略 `extra`，仍批量批准 | P1 破坏性吞参，修 |
| 9 | `/permissions pending deny-all extra` | 忽略 `extra`，仍批量拒绝 | P1 破坏性吞参，修 |
| 10 | `/permissions pending approve <id> extra` | 忽略多写的 token，仍结算该票据 | P2 参数边界，修 |
| 11 | `/permissions pending deny <id> extra` | 同上 | P2 参数边界，修 |
| 12 | `/agents list extra` | 忽略 `extra`，仍输出完整代理列表 | P2 静默吞参，修 |
| 13 | `/agents info <name> extra` | 只取第一段名字，忽略多写 token | P2 参数边界，修 |
| 14 | `/theme auto extra` | 提示「多余参数已忽略」后仍应用第一个主题 | 既有容错契约（测试明确断言），未改 |
| 15 | `/simple extra` | 提示未知参数后仍打印当前精简模式状态 | 既有「警告 + 保留状态上下文」模式，未改 |
| 16 | `/login status` | 没有登录状态查询入口，`status` 被当作供应商名 | P2 自然写法缺失，修 |
| 17 | `/privacy-settings show extra` | 报「未知设置: show extra」，没有识别 `show` 子命令后的多余参数 | P3 子命令吞参，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 顶层 `list/ls` 不校验剩余 token | `RejectExtraArgs(args, 1, "/permissions list")`，命中即返回 | `Execute_ListWithExtraArgs_RejectsWithoutReadingRules` |
| 顶层 `clear` 先确认后清空，不校验 token | 在确认/清空前拦截 | `Execute_ClearWithExtraArgs_RejectsBeforeConfirmation` |
| `workspace list/show` 不校验路径后的 token | `workspace list` 守卫；`add/remove` 保留空格路径 | `Execute_WorkspaceListWithExtraArgs_RejectsWithoutRendering` |
| `workspace clear` 不校验 token | 清空前拦截 | `Execute_WorkspaceClearWithExtraArgs_RejectsBeforeClearing` |
| `pending list` 不校验 token | 读取列表前拦截 | `Execute_PendingListWithExtraArgs_RejectsWithoutListing` |
| `pending approve-all/deny-all` 不校验 token | 批量结算前拦截 | `Execute_PendingApproveAllWithExtraArgs_RejectsWithoutResolving` |
| `pending approve/deny` 只取 `args[2]` | 允许恰好一个 ID，额外 token 报用法 | 代码守卫；已有 approve/deny 路由测试保持通过 |
| `/agents list` 不校验 token | list/ls 后有多余 token 即返回用法 | `Execute_ListWithExtraArgs_RejectsWithoutListing` |
| `/agents info` 只取 `args[1]` | info 只允许一个 name | `Execute_InfoWithExtraArgs_RejectsWithoutResolving` |
| `/privacy-settings show` 只做整串匹配 | `show` 后有多余 token 时先报用法，不读取配置 | `Execute_ShowWithExtraArgs_ShowsUsageWithoutReadingConfig` |
| `/login` 只解析 provider | 增加只读 `status`：展示当前供应商、凭据来源、模型，不回显 Key；`status extra` 拒绝 | `Execute_Status_ShowsCurrentProviderAndCredentialState`、`Execute_StatusWithExtraArgs_ShowsUsageWithoutReadingCredential` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `PermissionsCommand` 增加统一 `RejectExtraArgs` 与顶层/工作区/待确认三层守卫 | `/permissions` 所有子命令、help | 是 | 真机 `/permissions list extra`、`clear extra`、`workspace list extra`、`workspace clear extra`、`pending list extra`、`pending approve-all extra` 均返回「未知参数 + 用法」，不再执行原动作 |
| `AgentsCommand` 增加 list/info 守卫 | `/agents list`、`/agents info` | 是 | 真机 `/agents list extra` → `用法: /agents list`；`/agents info code extra` → `用法: /agents info <name>`；不带 extra 时列表与 info 正常 |
| `PrivacySettingsCommand` 识别 `show` 后多余 token | `/privacy-settings show` | 是 | 真机 `/privacy-settings show extra` → `用法: /privacy-settings show`；`/privacy-settings show` 正常显示三项 |
| `LoginCommand` 增加 `status` 分支 | `/login status`、help | 是 | 真机 `/login status` → `供应商: hub` / `凭据: 由本机 Hub 管理（客户端不可见）`；`/login status extra` → `用法: /login status` |

## 4. 统一验证

- 重新还原依赖（用户删除了编译产物）：
  - `dotnet build modules/apps/cli/JoinCode.csproj -m:1 -v:q --nologo` → **0 警告 0 错误**。
  - `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter "PermissionsCommandTest|AgentsCommandTest"` → **48/48 通过**。
  - `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --filter "LoginCommandTest|PrivacySettingsCommandTest"` → **32/32 通过**。
  - `dotnet test test/unit/host.tests/Host.Tests.csproj --filter "FullyQualifiedName~AgentsCommandTests"` → **16/16 通过**。
  - 开关命令回归：`BriefCommandTest|SimpleCommandTest|FastCommandTest|AssistantCommandTest|VimCommandTest|VoiceCommandTest|ProactiveCommandTest` → **92/92 通过**（本批不改变既有「警告 + 状态」契约）。
- 真机复验（隔离 appdata，逐条 `jcc -p`）：

```text
/permissions list extra              → 未知参数: extra / 用法: /permissions list
/permissions clear extra             → 未知参数: extra / 用法: /permissions clear
/permissions workspace list extra    → 未知参数: extra / 用法: /permissions workspace list
/permissions workspace clear extra   → 未知参数: extra / 用法: /permissions workspace clear
/permissions pending list extra      → 未知参数: extra / 用法: /permissions pending list
/permissions pending approve-all extra → 未知参数: extra / 用法: /permissions pending [...]
/agents list extra                   → 未知参数: extra / 用法: /agents list
/agents info code extra              → 未知参数: extra / 用法: /agents info <name>
/permissions list                    → 正常渲染规则与工作区
/agents list                         → 正常渲染代理列表
/login status                        → 登录状态 / 供应商: hub / 凭据: 由本机 Hub 管理（客户端不可见）
/login status extra                  → 用法: /login status
/privacy-settings show extra         → 用法: /privacy-settings show
/privacy-settings show               → 正常显示遥测/分析/崩溃报告
```

- 本批不在本地跑全量，PR CI 跑全量。

## 5. 残余

- `/theme auto extra`、`/simple extra` 的「警告后继续」是既有契约，测试已固定；若产品决定统一改为 fail-fast，应作为独立行为变更处理。
- `/workflows run|status` 会把多段名称作为一个整体查询；工作流名称是否允许空格需产品定义，本批不猜。
