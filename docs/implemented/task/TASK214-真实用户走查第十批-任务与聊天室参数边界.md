# TASK214 真实用户走查第十批（任务/聊天室/模型状态参数边界）

- 状态：已完成，12 个提交，全量门禁通过，待 PR（2026-12-12）
- 走查面：`/tasks` 的 create/update/detail/complete 参数与回执，`/room` 的 init/new/model 新手主路径与配置错误归因，`/privacy-settings`、`/context`、`/model default` 的空态与文案。
- 起点基线：`180b948ab`（#995 合并后，origin/main = HEAD）。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口、无复现不修、一次一个根因、P0→P3 排序、不删文件、不自动 pull。

## 1. 环境真值

| 项 | 状态 |
|----|------|
| 仓库 / 分支 | `D:\project\w2` / `w2`，起点工作区干净 |
| Debug exe | `D:\project\w2\artifacts\bin\JoinCode\Debug\net10.0\jcc.exe` |
| 任务探针 | `JCC_APP_DATA_FOLDER=.xxx\ux25\jccdata`（全新）与 `.xxx\ux30`（空库），工作目录各自 `work` |
| 聊天室探针 | `.xxx\ux26`（init/坏 JSON）、`.xxx\ux27`（可装配的单成员会议）、`.xxx\ux28`（坏供应商）、`.xxx\ux29`（负预算） |
| 轮盘开关 | 本机未设 `JCC_TEAM_ROUND_ROBIN`；`DEEPSEEK_API_KEY` 存在（仅用于装配与配置校验，不发起对话） |

## 2. 问题台账（按重要性）

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | `/tasks create 体验测试 --priority bogus` 应拒绝非法优先级 | 回执「创建任务成功 / 优先级: bogus」，服务端实际回落 Medium | P1（假成功） | 已修：按 TodoPriority 白名单校验（含 critical） |
| 2 | `/tasks create 缺值测试 --priority` 应报选项缺值 | 选项被拼进标题，创建出「缺值测试 --priority」 | P1（参数吞值） | 已修：缺值立即失败，不再拼标题 |
| 3 | `/tasks create 测试任务 --bogus x` 应拒绝未知选项 | 未知选项被拼进标题，任务照样创建 | P1（参数吞值） | 已修：未知选项报用法 |
| 4 | `/tasks update <id> --status bogus` 应拒绝非法状态 | 回执成功，`/tasks detail` 显示 `状态: bogus` | P1（写入非法状态） | 已修：按 TodoStatus 白名单校验 |
| 5 | `/tasks update <id> --priority`、`--bogus x` 应报错 | 两种输入都回执「更新任务成功」，实际什么都没改 | P1（假成功） | 已修：缺值/未知参数失败，无有效变更不发请求 |
| 6 | `/tasks` 用法应列全合法值 | create 漏 `critical`，update 不列状态候选 | P2（文档误导） | 已修：用法与枚举同源 |
| 7 | `/tasks create ... --assignee 小王` 应确认负责人 | 成功回执不显示负责人 | P2（确认缺口） | 已修：有负责人时回显 |
| 8 | `/tasks update` 成功应说明改了什么 | 只报一句成功 | P2（确认缺口） | 已修：回显标题/状态/优先级 |
| 9 | `/tasks kill/detail/complete/todo <多余参数>` 应拒绝 | 多余参数静默忽略 | P2（参数语义） | 已修：统一报「多余参数」+ 用法 |
| 10 | `/room init` 应交代模板默认 round_robin 的门禁 | 模板写 `round_robin`，下一步不提 `JCC_TEAM_ROUND_ROBIN`，`/room new` 立刻撞门禁 | P1（新手主路径断） | 已修：下一步补门禁与 free_chat 退路 |
| 11 | `/room new .`（目录）应说「这是目录」 | 回执「配置文件不存在」，还提示先 `/room init` | P2（错误归因） | 已修：目录/缺文件分开报，提示只对真缺文件生效 |
| 12 | `/room new .jcc/bad.json` 应给中文、单条 JSON 错误 | System.Text.Json 英文原文打印两遍 | P2（不可读 + 重复） | 已修：中文行列定位；加载错误只走四要素行 |
| 13 | `/room init` 已存在模板时不应教用户删配置 | 提示「请先删掉它」 | P2（安全措辞） | 已修：引导改名备份或直接编辑 |
| 14 | `/room new path extra`、`/room in a b`、`/room out extra` 等应报用法 | 多余参数静默忽略 | P2（参数语义） | 已修：各子命令统一拒绝多余参数 |
| 15 | `/room model alice qwen-max`（成员 provider=deepseek）应能换模型 | 报「未知 provider: deepseek」，已有成员永远换不了模型 | P1（功能不可用） | 已修：只校验显式切换的 provider，已有 provider 直接沿用 |
| 16 | `/room model ... --endpoint not-a-url` 应拒绝非法端点 | 回执成功并保存 `endpoint: not-a-url`，下一回合才炸 | P1（延迟失败） | 已修：保存前校验 http(s) 绝对 URL |
| 17 | `/room new` 配置 `provider: bogus` 应在装配前拦下 | 团队照样装配成功，等下一回合才失败 | P1（配置校验缺口） | 已修：供应商/协议联合白名单，未知值在配置校验阶段报 `members[0].provider` |
| 18 | `/privacy-settings crash-reports` 缺值用法应可执行 | 用法写成 `crashReports on|off`，照抄得到「未知设置」 | P3（文档误导） | 已修：用法用真实命令名 `crash-reports` |
| 19 | `/context` 面板不应以空行开头 | 首行是空行 | P3（视觉） | 已修：去掉命令入口的 `NewLine()` |
| 20 | `/model default`（目录存在但无默认模型）应说清原因 | 统一报「模型目录不可用」，把用户引向装配排查 | P3（错误归因） | 已修：区分目录缺失与「供应商没有默认模型」 |

## 3. 修复落点映射

| # | 落点（文件 / 组件） | 说明 |
|---|---------------------|------|
| 1-9 | `TasksCommand` create/update/detail/各入口 | 选项解析、枚举校验、用法、回执与多余参数统一收敛 |
| 10、13、14 | `RoomCommand.InitAsync` / 各子命令入口 / `RejectExtraArgs` | 新手门禁提示、备份措辞、多余参数拒绝 |
| 11-12 | `MeetingConfigLoader.LoadAsync` + `RoomCommand.NewAsync` | 目录诊断、JSON 中文化、错误行去重、缺文件提示条件 |
| 15-17 | `MeetingControl.SetModelAsync` / `TeamToolHandlers.TeamSetMemberModelAsync` / `ConnectionProfile.IsValidEndpoint` / `RoomCommand.NewAsync` | 已有 provider 沿用、endpoint 校验、供应商/协议联合白名单 |
| 18 | `PrivacySettingsCommand.SetPrivacySettingAsync` | 用法使用可执行命令名 |
| 19 | `ContextCommand.ExecuteAsync` | 去掉首行空行 |
| 20 | `ModelCommand.SwitchToDefaultModelAsync` | 区分目录缺失与无默认模型 |

## 4. 四列验收表（提交顺序）

| 基建实现（提交） | 消费点 | 已实现 | 已验收（真机记录） |
|------------------|--------|--------|--------------------|
| `9e327d514` tasks 选项/枚举校验 | `/tasks create|update|detail|kill|todo` | ✅ | create bogus → `无效优先级: bogus（可选: low, medium, high, critical）`；缺值 → `选项 --priority 缺少取值`；未知选项 → `未知选项: --bogus` + 用法；合法 → 回显 `优先级: high`/`负责人: 小王`；update bogus status → `无效状态: bogus（可选: pending, in_progress, completed, cancelled）`；update 缺值/未知 → 报错且不报成功；合法 update 回显三字段；detail 显示 `优先级: critical`；kill/todo 多余参数 → `多余参数: extra` + 用法。`TasksCommandTest` 11 项通过 |
| `55edb9c77` privacy 用法命令名 | `/privacy-settings` | ✅ | `crash-reports` 缺值 → `用法: /privacy-settings crash-reports on|off`；不再出现 `crashReports`。新增 1 用例通过 |
| `7bc9afc5e` context 首行空行 | `/context` | ✅ | 真机首行 `[上下文窗口]`，无前导空行。`ContextCommandTest` 通过 |
| `ec0a52afa` room 新手提示/多余参数 | `/room init|new|in|out|say|log|who|topup|rejoin|ls` | ✅ | init 输出第 3 步 `JCC_TEAM_ROUND_ROBIN=1` 与 `free_chat` 退路；`init extra`/`new a b`/`out extra` → `多余参数` + 用法；`RoomCommandTest` 12 项通过 |
| `f351a8a2f` meeting.json 错误归因 | `/room new` | ✅ | 目录 → `路径是目录，不是 meeting.json 文件`（不再提示 init）；坏 JSON → `JSON 语法错误（第 4 行第 1 列）…` 单条中文，无 `Expected depth`。`MeetingConfigLoaderTests` 3 项通过 |
| `5d939945e` tasks detail 枚举口径 | `/tasks detail` | ✅ | 真机 `优先级: critical`（与 create/update 同口径）；`TasksCommandTest` 新增 1 用例通过 |
| `493d205da` room init 备份措辞 | `/room init` | ✅ | 已存在模板 → `先把旧文件改名备份（如 meeting.json.bak）`，不再出现「请先删掉」；`RoomCommandTest` 通过 |
| `d9637d589` 已有成员换模型 | `/room model` / `team_set_member_model` | ✅ | `provider=deepseek` 成员 `/room model alice qwen-max` 成功，`/room who` 显示 `qwen-max`；显式 `--provider bogus` 仍报 `未知 provider: bogus`。`MeetingControlTests` 2 项通过 |
| `b4bfaee65` endpoint 保存前校验 | `/room model` / `team_set_member_model` | ✅ | `--endpoint not-a-url` → `endpoint 非法: not-a-url` + 完整 URL 提示，未保存；合法 URL 正常更新。`MeetingControlTests` 3 项通过 |
| `1535f6b82` 供应商/协议联合白名单 | `/room new` / `/room model` | ✅ | 坏供应商配置 → `members[0].provider: … 实际 bogus`，团队未创建；`provider=deepseek` 显式切换仍成功；`RoomCommandTest` 12 项通过 |
| `60c8c44be` model 默认模型归因 | `/model default` | ✅ | 空目录真机输出 `供应商 openai 没有默认模型 — 无法解析默认模型，请显式指定模型 id（/model <id>）`；`ModelCommandTest` 18 项通过 |
| `b7ef98fd7` room provider 文案 | `/room help` / `--provider` 缺值 | ✅ | help 显示 `[--provider 协议/供应商]`；缺值 → `需要一个协议名或供应商标识（如 openai-compatible / deepseek）` |

## 5. 全量门禁

| 门禁 | 结果 |
|------|------|
| `python non_deliverables_tools\scripts\Gen-UserReferenceDocs.py` | 97 命令 / 35 CLI 参数 / 158 环境变量，交叉核对一致 |
| `pwsh non_deliverables_tools\scripts\Build-AllDomains.ps1` | 239 个项目通过，3 分 48 秒，0 警告 0 错误 |
| Host.Tests | 1552 通过，0 失败 |
| Composition.Tests | 1379 通过，0 失败 |
| Guard.Config.Tests | 1528 通过，0 失败 |
| Guard.Hooks.Tests | 659 通过，0 失败 |
| Integration.Tests | 524 通过，1 跳过，0 失败 |
| Agents.Tests | 750 通过，0 失败 |

## 6. 未验证与残余风险

- 会议回合未真实调用外部模型（避免消耗密钥/网络与产生 401）；只验到装配、配置校验、成员画像更新与 `/room who`。
- 绝对 `JCC_APP_DATA_FOLDER` 下 `/memory` 用户/项目记忆同路径、模型目录为空，属测试隔离副作用，本批未改。
- `MeetingAssembler` 的会议名冲突文案仍建议「先删除团队」，这是团队配置而非文件删除；本批未改其措辞。
