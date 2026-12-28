# 0258. 用户工程防污染：项目足迹守卫与 AI 署名守卫

> 根因：jcc 把项目级配置、记忆、worktree 等状态写在 `{cwd}/.jcc/`，但从不把它加入用户仓库的本地 git 排除，实测 `.jcc/memory/MEMORY.md` 会被 `/commit` 与 worktree 合并的 `git add -A` 直接暂存；worktree 配置中间件还会把 `core.hooksPath` 写进用户仓库共享 `.git/config`；同时按 Claude Code 范式复刻时，模型可能把 `Co-Authored-By: Claude...`、`Generated with Claude Code`、`Claude-Session:` 等 AI 署名或元指令约束回显写进 commit 消息或 PR 正文。
> 触发条件：在用户 git 仓库内使用 jcc 项目本地状态目录 `.jcc/`、创建或合并 agent worktree、经 `git_commit`/`/commit`/`gh_pr_create`/`gh_pr_edit` 写入提交或 PR 文本时适用；非 git 目录与只读操作不适用。
> 有效期：2027-12-28（到期复审；条件变化即重估）

- 状态：accepted（2026-12-28）
- 关联：[ADR 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [ADR 0185](../engineering_ci_test/0185-defense-in-depth-acceptance-method.md) · [ADR 0260](0260-tool-execution-middleware-wiring-gate.md) · [FIX021](../../fix/FIX021-工具执行中间件未接线与冗余日志中间件清理.md) · [TASK380](../../task/TASK380-用户工程防污染三道防线落地.md)

## 1. 决策

### D1 项目本地状态目录就地本地排除，不改用户已跟踪文件

- 项目级目录固定为 `{cwd}/.jcc/`（`AppDataPaths.ProjectJccDirectory`）。在会话创建、CLI 启动、`/init` 写入前、`/commit` 与 worktree 合并的 `git add -A` 前，定位工作目录最近的 git 仓库（`.git` 目录，或 linked worktree 的 `gitdir:` 指针加 `commondir`），向 git common dir 的 `info/exclude` 幂等追加 `/{相对仓库根前缀}.jcc/`。
- 只写本地 `.git/info/exclude`：不修改 `.gitignore`（不新增已跟踪变更）、不安装 git hook、不写 git 配置；非 git 目录或写入失败静默跳过（fail-soft），不得阻断会话。

### D2 worktree 不再改写用户仓库共享 git 配置

- `WorktreeConfigMiddleware` 不再执行 `git config core.hooksPath ...`——该命令写入共享 `.git/config`，会改变用户主仓库及其全部 worktree 的 hooks 行为。`.husky` / `.git/hooks` 仅做探测，不落盘；git 默认 hooks 路径与用户已有配置自然生效。

### D3 commit 与 PR 不携带 AI 署名或约束回显

- 统一检查器 `CommitAttributionGuard` 识别 AI 署名行：`Co-Authored-By:` 后含 Claude/Anthropic/Doubao/OpenAI/Codex/Copilot/Gemini/Cursor/Aider/Windsurf、`Claude-Session:`、`Generated with/ by Claude (Code)`、`🤖 Generated with`。
- `git_commit` 工具中间件与 `/commit` 命中即拒绝并提示重写；`gh_pr_create` / `gh_pr_edit` 在发送前从标题与正文剥离命中行。工具自身不生成任何署名或 footer。
- `git_commit` 约束回显拦截中间件（`GitCommitConstraintHidingMiddleware`）接入数据驱动工具执行管道（节点 `tool-execution-pipeline:git-commit-constraint-hiding-mw`，priority 815，位于署名守卫之后），开启时拒绝把元指令/规则约束写进 commit 消息并提示重写；`/commit` 保留同一检查器 `CommitConstraintEchoChecker` 的既有校验。
- `git_commit` 署名与约束回显两个中间件均在 `resources/composition/services/mcp.yaml` 注册服务，并在 `resources/composition/nodes/web.yaml` 与 `resources/profiles/base/web.yaml` 登记节点；中间件接线完整性由 ADR 0260 门禁强制。

### D4 开关分级与默认值

- 总开关 `ProjectFootprintGuard`（`JCC_PROJECT_FOOTPRINT_GUARD`，默认启用）挂四个子开关：`ProjectFootprintGitExclude`（`JCC_PROJECT_FOOTPRINT_GIT_EXCLUDE`）、`ProjectFootprintAttributionGuard`（`JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD`）、`ProjectFootprintWorktreeHooks`（`JCC_PROJECT_FOOTPRINT_WORKTREE_HOOKS`）、`ProjectFootprintCommitConstraintHiding`（`JCC_PROJECT_FOOTPRINT_COMMIT_CONSTRAINT_HIDING`），均默认启用、fail_safe=true；子开关随父开关关闭。
- 关闭对应子开关恢复旧行为（不写 exclude / 放行 AI 署名 / 照旧写 hooksPath / 放行约束回显 commit 消息），供真机二值验收；`SessionInitStep` 启动诊断输出 `[FOOTPRINT]` 行（含 `constraintHiding` 状态）。

## 2. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 向用户 `.gitignore` 追加 `.jcc/` | 修改用户已跟踪文件，产生新的工作区变更与合并冲突 |
| 安装 `prepare-commit-msg` hook 清洗署名 | 往用户 `.git/hooks` 注入文件本身就是污染，且可被 `--no-verify` 绕过 |
| 只靠提示词要求模型不加署名 | 模型语料含 Claude Code 署名习惯，提示词是软约束，工具入参仍可被直接构造 |
| 把项目级 `.jcc` 全部搬到用户目录 | 破坏「项目隔离、随项目走」的既有记忆/权限路径兼容；本地排除已消除 git 污染 |
| hooksPath 改用 worktree 局部配置 | 需先写共享配置开启 `extensions.worktreeConfig`，且只对未自配 `.husky` 的仓库有收益；默认 hooks 已可用 |

## 3. 后果

- 正面：用户仓库 `git status` 不再出现 `.jcc/`，`git add -A` 不会把工具状态带进用户提交；用户仓库共享 git 配置不再被改写；commit/PR 不出现 AI 署名。
- 负面：每个会话启动多一次 `.git/info/exclude` 探测与读取（KB 级、幂等无写入）；若用户在 `.jcc/` 里刻意放了需要提交的文件，会被本地排除（符合 `.jcc` 仅作工具状态的约定）。
- 中性：`/init` 与项目级 `.mcp.json` 仍是用户显式动作；非 git 目录下无任何 `info/exclude` 写入。