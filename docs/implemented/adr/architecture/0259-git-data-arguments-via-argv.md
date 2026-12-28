# 0259. Git 数据参数经参数列表传递（argv 模式）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：git 不可信数据参数（提交信息、路径等）此前被拼进命令行字符串并交给 `ProcessStartInfo.Arguments`，既会被 `CommandArgumentValidator` 的 shell 元字符黑名单误拦换行与尖括号（`Co-Authored-By: ... <...>` 多行提交直接失败），手工引号转义在引号、结尾反斜杠等场景也会损坏提交信息。
> 触发条件：仓库内任何调用 git 子进程并携带用户或模型提供的数据参数的生产代码与 CLI 节点工具均适用；仅含代码固定字面量参数的只读探测命令不强制迁移。
> 有效期：2027-12-28（复审前有效；到期按第四十一条复审续期，不得凭记忆沿用）

- 状态：accepted（2026-12-28）
- 日期：2026-12-28
- 决策者：项目负责人
- 效力：约束所有 git 命令执行入口与新增 git 工具实现。
- 关联：[FIX020](../../fix/FIX020-git提交信息经命令行字符串传递被危险字符校验拒绝.md) · [ADR 0241](0241-jcca-project-style-regulation.md)（第十九条纵深防御）· [ADR 0180](../component_strategy/0180-service-manifest-yaml-single-truth.md)

## 决策

1. `IGitCommandRunner` 提供 `ExecuteArgvAsync(IReadOnlyList<string> arguments, string? workingDirectory, CancellationToken)`：参数经 `ProcessOptions.ArgumentList` 逐项进入 `ProcessStartInfo.ArgumentList`，不发生命令行字符串拼接，也不经过 shell。
2. `GitCommandRunner.ExecuteArgvAsync` 设置 `SkipArgumentValidation=true`。其安全性依据是 `UseShellExecute=false` 且使用 `ArgumentList` 时操作系统直接接收 argv，不存在 shell 元字符解析；换行、引号、尖括号、结尾反斜杠均为普通数据字符。
3. 选项位必须由代码固定为字面量，不可信值只能放在值位（如 `commit -m <message>` 的 `-m` 后）或 `--` 分隔符之后；新增调用不得把不可信值放入选项位。
4. 携带数据参数的 git 调用一律走 `ExecuteArgvAsync`：`GitToolHandlers.GitCommitAsync`、`CommitCommand`、`jcc-tool-git.exe`（`GitCommandCatalog` / `GitRunner`）已迁移。原有 `ExecuteAsync(string arguments)` 仅保留给代码固定命令或尚未迁移的存量只读调用，新增提交类调用不得再拼命令行字符串。
5. `CommandArgumentValidator` 的 shell 元字符黑名单不因本决策放宽；字符串入口的校验继续保留，纵深防御层次不变。

## 替代方案（不采纳）

- 放宽黑名单，删除 `\n`、`<`、`>`：削弱字符串入口的注入防线，且手动引号转义仍会在引号与结尾反斜杠场景损坏参数。
- 仅给 `git_commit` 调用点设置 `SkipArgumentValidation=true`：仍是字符串拼接，Windows 命令行解析会把引号/结尾反斜杠重新解释，且其他工具路径继续踩坑。
- 把提交信息写入临时文件再用 `git commit -F`：可行但引入临时文件生命周期与清理复杂度，无法统一解决其他数据参数（路径、分支名）的同类问题。

## 验证

- 单测：`GitCommandRunnerTests`（`ArgumentList` 捕获 + 临时仓库多行/引号/尖括号/结尾反斜杠逐字节一致）、`GitToolHandlers_GitCommit_MultilineSpecialChars_PassesArgvList`、`CommitCommandTests`（JSON 解包与多行特殊字符 argv 断言）。
- 真机：`jcc` 经 mock 模型调用 `git_commit` 提交多行 `Co-Authored-By: Claude <noreply@anthropic.com>`，署名守卫关态提交成功且正文逐字节一致，开态被拒绝；证据见 FIX020。