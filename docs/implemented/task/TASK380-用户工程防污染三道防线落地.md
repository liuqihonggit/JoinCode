# TASK380 — 用户工程防污染三道防线落地

<!-- TASK-STATUS
status: in_progress
evidence: P1 已实现并真机二值验收通过（off -> on）；P2/P3 待实施
updated: 2026-12-28
-->

- 状态：实施中
- 关联：[ADR 0258](../adr/architecture/0258-user-project-footprint-guard.md) · [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md)

## 1. 范围与批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 项目足迹守卫 | 项目本地 `.jcc/` 幂等写入 git common dir 的 `info/exclude`；会话启动、`/init`、`/commit`、worktree 合并四处接入；父子开关 `ProjectFootprintGitExclude` | 真机关→开同一仓库：关态 `?? .jcc/` 且 `git add -A` 会暂存；开态 `info/exclude` 含 `/.jcc/` 且 `git status` 干净 | 已实现，真机二值通过 |
| P2 AI 署名守卫 | `CommitAttributionGuard` 检查器 + `git_commit` 中间件 + `/commit` 拒绝 + PR 标题/正文剥离；子开关 `ProjectFootprintAttributionGuard` | 关态含 `Co-Authored-By: Claude` 的 commit 放行；开态被拒绝并提示重写，PR 正文署名行被剥离 | 待开始 |
| P3 worktree hooksPath 收敛 | `WorktreeConfigMiddleware` 开启开关时不写 `core.hooksPath`；子开关 `ProjectFootprintWorktreeHooks` | 关态写共享 `.git/config`；开态无 git config 写入调用 | 待开始 |

## 2. P1 实现落点

| 编号 | 改动 | 落点 | 已实现 | 已验收 |
|---|---|---|---|---|
| F01 | 开关登记（总开关 `ProjectFootprintGuard` + 子开关 `ProjectFootprintGitExclude`，parent 分级） | `resources/config/feature_flags/flags.yaml` / `JccFeatureFlag.cs` / `JccFeatureFlags.cs` | 是 | 是（`Verify-FeatureFlagCatalog.py`：80 开关 / 多级 58；真机三组环境变量对比） |
| F02 | 项目足迹排除守卫（纯 IFileSystem 解析 `.git`/`gitdir`/`commondir`，幂等追加 `info/exclude`，fail-soft） | `modules/abstractions/abstractions_utils/guard/ProjectGitExcludeGuard.cs` | 是 | 是（`ProjectGitExcludeGuardTests`：通过 6 / 总计 6） |
| F03 | 会话启动接入（CLI + 引擎共用会话入口） | `EngineSessionFactory.cs` / `SessionInitStep.cs` | 是 | 是（真机 `-p` 启动触发 `info/exclude` 写入；启动诊断 `[FOOTPRINT]`） |
| F04 | `/init`、`/commit`、worktree 合并 `git add -A` 前二次守卫 | `InitCommand.cs` / `CommitCommand.cs` / `WorktreeMergeService.cs` | 是 | 是（全仓构建通过；代码路径守卫经 F02 共用单测覆盖） |

## 3. 验收记录

### 3.1 P1 全仓构建与单测

```
[build] 模式=Fast 项目=240 配置=Debug
[build] 通过：240 个项目，用时 00:19.98
已通过! - 失败: 0，通过: 6，已跳过: 0，总计: 6，持续时间: 263 ms - JoinCode.Guard.Security.Tests.dll (net10.0)
```

门禁（P1 相关）：

```
[OK] 开关目录通过：80 开关（多级 58 / 单级存量基线 22）/ 6 阈值 / 1206 参数 / 99 TUI 参数（分域 16 文件）
[OK] 文书三要素门禁通过（236+2 份登记，ADR 目录地图 232 个）
[OK] JCC-A 条例门禁通过
[OK] 参考页与源码一致
```

### 3.2 P1 真机二值（关 → 开，同一输入；证据 `.xxx/footprint-p1/`）

探针：`.xxx/footprint-p1/run_p1_probe.py` 为每个场景新建隔离临时 git 仓库（含 `README.md` 首提交与模拟自动记忆 `.jcc/memory/MEMORY.md`）+ 隔离 `JCC_APP_DATA_FOLDER` + 本地 OpenAI 兼容 mock 服务端（`jcc.exe -p "回复ok" --model gpt-4o-mini`，每场景模型请求 1 次，退出码 0）。

`off`（`JCC_PROJECT_FOOTPRINT_GIT_EXCLUDE=0`）：

```
exclude_text 末尾: # *~
status_after: ?? .jcc/
staged_after_add_all: .jcc/memory/MEMORY.md
```

`on`（`JCC_PROJECT_FOOTPRINT_GIT_EXCLUDE=1`）：

```
exclude_text 末尾: /.jcc/
status_after: （空）
staged_after_add_all: （空）
```

`master-off`（`JCC_PROJECT_FOOTPRINT_GUARD=0` 且子开关=1，验证父级覆盖）：

```
exclude_text 末尾: # *~
status_after: ?? .jcc/
staged_after_add_all: .jcc/memory/MEMORY.md
```

探针结论：`P1_ACCEPTANCE: PASS`。