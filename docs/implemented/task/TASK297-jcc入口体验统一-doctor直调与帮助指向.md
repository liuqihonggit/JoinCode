# TASK297 jcc 入口体验统一 — doctor 直调、帮助指向与包装脚本分支可见性

- 起点：`w2 = 8b0370d52`。
- 依据：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（输入—预期—实际—修复—复验闭环，P0/P1 先行）。
- 范围：PATH 包装脚本、CLI 启动参数路由、`-h` 帮助、`jcc gh --help` 文案。不触碰 TUI/GUI 渲染与模型链路。

## 1. 真实走查证据（修复前）

| # | 输入 | 实际输出（关键行） | 退出码 | 判定 |
|---|------|-------------------|--------|------|
| 1 | `JCC_BRANCH=bogus jcc --version` | `找不到 jcc.exe(已查找 ...{$JCC_BRANCH,dev,main,*/}/jcc.exe)`，不说试了哪个值、有哪些分支 | 127 | P1 错误下一步不可用 |
| 2 | `jcc doctor` | `未识别的参数: doctor（...斜杠命令（如 /doctor）需在 jcc 交互界面内输入...）` | 3 | P1：ADR 0069 承诺的入口不可用，且提示与事实相反（`jcc slash_call doctor '{}'` 实测退出 0） |
| 3 | `jcc -h doctor` | `在 jcc 交互界面输入 /doctor；查看参数: jcc slash_schema /doctor` | 0 | P2：没告诉用户已有非交互入口 |
| 4 | `jcc gh --help` | `用 jcc mcp_schema <tool> 查看该工具的完整参数`；而 `jcc mcp_schema gh_pr_view` 回答「不在 MCP 注册表，查参数: jcc gh pr checks --help」 | 0 / 1 | P1：帮助指向需要二次跳转的入口 |

## 2. 修复

| 项 | 根因 | 改动 |
|----|------|------|
| 包装脚本分支可见性 | 错误信息使用字面量 `{$JCC_BRANCH,...}`，既不回显实际取值也不枚举已有分支 | 新增 `jcc which` / `jcc branches` 诊断命令；无效 `JCC_BRANCH` 回显取值、期望路径与已发现分支；拒绝含路径分隔符的分支名；保持 `dev > main > 子目录` 优先级与 `exec` 透传语义 |
| `doctor` 入口 | `CliSubCommand` 注释写过 doctor，但枚举与节点里没有该成员；`Program.RouteBeforeCommandAsync` 落到裸位置参数错误分支 | 启动路由把首个位置参数为 `doctor` / `/doctor` 的调用转成 `slash_call doctor`，复用既有斜杠命令直调链；未知位置参数文案改为指向可用的 `jcc slash_call <cmd>` |
| 帮助与 gh 文案 | `-h` 只讲交互入口；gh 总帮助沿用过时的 `mcp_schema` 指向 | `ApplicationBuilder.TryShowSlashCommandHelp` 增加 `jcc doctor` 直接入口；`GhCommandResolver` 总帮助改为 `jcc gh <分组> <action> --help` |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 包装脚本 `which` / `branches` / 失败回显 | `C:/Users/54076/bin/jcc`（仓库外，备份 `jcc.bak.20261218-0537`） | 是 | 是：`jcc which` → `分支：dev / 入口：...dev/jcc.exe / 来源：自动选择`；`JCC_BRANCH=bogus jcc --version` exit 127 且回显取值、期望路径、已发现分支；`JCC_BRANCH=../evil` 被拒 |
| `doctor` → `slash_call doctor` 路由 | `Program.RewriteDoctorAlias` / `RouteBeforeCommandAsync` | 是 | 是：`JCC_BRANCH=task297 jcc doctor` exit 0 输出「环境诊断 / [结论] 1 项需要处理」；`jcc doctor params 1` 正常分页；新增 6 条路由测试，全套 `CliEntryRoutingTests` 33/33 |
| 未知位置参数下一步文案 | `Program.ValidateParsedOptions` | 是 | 是：`jcc bogus` exit 3，输出「斜杠命令用 jcc slash_call <命令> 直调，如 jcc slash_call doctor」 |
| `-h doctor` 入口文案 | `ApplicationBuilder.TryShowSlashCommandHelp` | 是 | 是：`jcc -h doctor` exit 0，输出「非交互直接运行: jcc doctor；在 jcc 交互界面输入 /doctor」 |
| `jcc gh --help` schema 指向 | `GhCommandResolver.Usage` | 是 | 是：`JCC_BRANCH=task297 jcc gh --help` 输出「用 jcc gh <分组> <action> --help 查看该工具参数（如 jcc gh pr checks --help）」；`jcc gh pr checks --help` 正常列参数 |
| 编译与回归 | `JoinCode.csproj` / `Host.Tests.csproj` | 是 | 是：完整 Debug 编译 0 警告 0 错误（未关闭分析器）；`CliEntryRoutingTests` 33/33 |

## 4. 未验证路径与限制（如实披露）

- GUI（NativeGui.Host）入口未走查；本批只覆盖 CLI 与 PATH 包装。
- 带前置全局选项的 doctor 写法（如 `jcc --trust doctor`）未纳入别名匹配，仍走原报错路径，由改进后的下一步文案承接。
- 默认 `dev` 目录未能刷新：部署时另一个 `jcc gh pr checks 1081 --watch`（非本会话启动）锁住 `Abstractions.Configuration.dll`。本批新构建部署到 `jcc.d/task297`，验收通过 `JCC_BRANCH=task297` 完成；`dev` 仍是旧产物。待该 watch 进程退出后重跑 `Deploy-JccDev.ps1 -SkipBuild` 即可让默认入口生效。
- `jcc slash_call doctor '{}'` 在当前源码下报「未知参数: {}」，是 DoctorCommand 参数解析的既有行为；本批改动未触碰它，正确的无参写法 `jcc slash_call doctor` 与 `jcc doctor` 均已验证。
