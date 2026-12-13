# TASK229 — 仓库大小写体检与新建仓库提示

- 状态：已完成（有一项真机副作用待用户处理，见 §5）
- 日期：2026-12-14
- 关联：ADR 0212

## 1. 目标

按 ADR 0212 落地最小闭环：

1. 新建仓库（`gh repo create --source`）后自动做一次只读大小写体检；
2. `/doctor` 提供 `[仓库大小写]` 诊断节；
3. 只提示，不自动改 Git 配置、不自动全小写；
4. 开关 `JCC_REPO_CASE_AUDIT` 可控，默认启用。

## 2. 改动

**新增**

- `modules/abstractions/abstractions_primitives_utils/src/core/path/CaseSensitivityAudit.cs` — 仅大小写冲突分组与提示文案（纯逻辑）
- `modules/abstractions/infrastructure/io/process/RepositoryCaseProbe.cs` — 只读探测 `core.ignorecase` / `git ls-files -z` / 文件系统敏感性
- `modules/tools/gh_tests/handlers/CaseSensitivityAuditTests.cs` — 纯逻辑测试

**修改**

- `modules/tools/gh/handlers/GitHubToolHandlers.Repo.cs` — `InitSourceRepoAsync` 后追加体检建议
- `modules/composition/slash/guard/config/DoctorCommand.cs` — `[仓库大小写]` 节
- `modules/abstractions/abstractions_primitives_configuration/src/app_data/JccEnvVar.cs` — `JCC_REPO_CASE_AUDIT`
- `modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs` — 默认启用的开关
- `modules/tools/gh_tests/handlers/GitHubToolHandlersTests.cs` — FakeGitCommandRunner 支持按命令返回
- `modules/tools/gh_tests/handlers/GitHubToolHandlersRepoSourceTests.cs` — 建仓体检三条用例
- `modules/apps/cli/entry/startup/core/SessionInitStep.cs` — 启动诊断 `[REPO-CASE] audit=...`
- `modules/tools/gh/GlobalUsings.cs`、`modules/composition/slash/GlobalUsings.cs`、`modules/apps/cli/GlobalUsings.cs` — 全局命名空间登记

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|---|---|---|---|
| `CaseSensitivityAudit.FindCaseOnlyConflicts` 按 OrdinalIgnoreCase 分组，精确重复不误报 | `RepositoryCaseProbe` / gh 建仓提示 / `/doctor` | ✅ | ✅ `dotnet test ... --filter "CaseSensitivityAuditTests\|RepoCreate_WithSource"` → 失败 0，通过 12，跳过 0；全量 `Gh.Tests` 851/851 通过 |
| `RepositoryCaseProbe.ProbeAsync` 只读读取 `core.ignorecase` + `git ls-files -z` + 文件系统探测 | `/doctor` | ✅ | ✅ 正常仓库：`文件系统: 不敏感（Windows/macOS 默认）`、`core.ignorecase: True`、`仅大小写差异: 无` |
| 仅大小写冲突展示 | `/doctor` | ✅ | ✅ 构造 `Foo.cs` / `foo.cs` 索引后：`仅大小写差异: 1 组（Linux/CI 检出会失败）`、`Foo.cs ↔ foo.cs` |
| `gh repo create --source` 后追加体检建议 | `InitSourceRepoAsync` | ✅ | ✅ 真机 `jcc gh repo create myrepo --source .` 返回消息包含体检段与 `git mv` 处置提示（详见 §5 副作用） |
| 开关 `JCC_REPO_CASE_AUDIT` 默认启用、显式假值关闭 | `JccFeatureFlags.RepoCaseAuditEnabled` | ✅ | ✅ `JCC_REPO_CASE_AUDIT=0` 时 `/doctor` 显示 `开关: 已关闭 (JCC_REPO_CASE_AUDIT)`；启动诊断打出 `[REPO-CASE] audit=False` |
| ADR 0212 决策与验收记录 | `docs/implemented/adr/platform_transport/0212-...` | ✅ | 文档评审通过后归档 |

## 4. 未验证路径

- `gh repo create` 的 MockServer 隔离测试未跑通：`jcc gh repo create` 使用了宿主真实 GitHub 凭据，未读取 `JCC_GITHUB_API_URL`（详见 §5），因此只能以真实 API 路径做一次真机验证。
- 未在 macOS 真机验证（当前环境 Windows）。

## 5. 已知副作用（必须处理）

真机执行 `jcc gh repo create myrepo --source .` 时，命令实际命中真实 GitHub API，在账号 `liuqihonggit` 下创建了私有空仓库 `liuqihonggit/myrepo`（2026-12-13T21:08:14Z，size 0）。

当前 gh token scopes 为 `gist, repo, workflow`，缺少 `delete_repo`，`jcc gh repo delete liuqihonggit/myrepo --yes` 返回 `Must have admin rights to Repository.`，无法由 Agent 删除。

处理方式（需用户执行）：

```bash
gh auth refresh -s delete_repo
gh repo delete liuqihonggit/myrepo --yes
```

在删除前不要再次执行任何真实 `gh repo create`。