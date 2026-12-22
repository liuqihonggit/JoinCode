# 0226. GitHub Release 发布与启动后台更新检查

> 根因：0064 已交付可插拔更新源、UpgradeCommand（/upgrade）与 UpgradeService（检查→下载→SHA256→替换 exe），但缺三件事。
> 触发条件：涉及「GitHub Release 发布与启动后台更新检查」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-19 实现，TASK310）
- 日期：2026-12-19
- 上游：[ADR 0064](0064-pluggable-update-source-auto-update.md)（可插拔更新源）、[ADR 0063](0063-unified-external-endpoints.md)（统一端点）、[ADR 0186](../engineering_ci_test/0186-dev-loop-startup-budget.md)（启动预算）
- 影响面：`.github/workflows/aot-publish.yml`（reusable）、`daily-aot-publish.yml`、`release.yml`、`UpdateStartupCheck`、`UpgradeService`、`UpdateSourceConfigResolver`、`JccFeatureFlags.UpdateCheck`、`JccEndpointsResolver.UpdateManifestUrl`

## 1. 背景

0064 已交付可插拔更新源、`UpgradeCommand`（`/upgrade`）与 `UpgradeService`（检查→下载→SHA256→替换 exe），但缺三件事：

1. **没有发布流水线**：仓库没有生成 GitHub Release 资产与 `manifest.json` 的 workflow，客户端默认清单地址 `https://update.jcc.dev/manifest.json` 无服务托管；
2. **只有手动命令**：`/upgrade` 需用户主动输入；没有任何启动检查逻辑；
3. **settings 的 `update` 节点未接线**：`UpdateSourceConfig` 的 `sourceType`/`manifestUrl`/`autoUpdate`/`checkOnStartup`/`checkIntervalHours` 只被加载与单测覆盖，`UpgradeService` 只读环境变量。

结果：用户使用中不会「每天/每次打开 get 一次」，也谈不上自动更新。

## 2. 决策

### D1. GitHub Release workflow（`.github/workflows/release.yml` + 共用 `aot-publish.yml`）

- **单一版本源**：仓库根 `version.props` 的 `VersionPrefix`（`Directory.Build.props` 与 `native_tui/Directory.Build.props` 都 `<Import>` 它）是唯一版本变量；MSBuild 求值即 jcc 版本（`Version` / `VersionPrefix`），`jcc --version`、manifest、tag 全部从它派生。改版本只改这一处。
- 触发：push tag `v*`（必须等于 `VersionPrefix`），或 `workflow_dispatch`（`tag` 可选：留空 = 按 `VersionPrefix` 自动生成 `vX.Y.Z`；填写则必须等于它）；tag 只接受 `vX.Y.Z`（纯数字三段，不接受后缀）。
- 三段 job：**preflight**（`dotnet msbuild modules/apps/cli/JoinCode.csproj -getProperty:Version -getProperty:VersionPrefix -getProperty:VersionSuffix` 读 `version.props` 求值 → 要求 `VersionSuffix` 为空且 `Version == VersionPrefix` → 解析/派生 tag（dispatch 留空自动 `v$VersionPrefix`）→ 版本吻合闸门 `tag 去 v == VersionPrefix`，不吻合 preflight 失败、build/publish 不运行；`git merge-base --is-ancestor <tag> origin/main` 要求 tag 提交在 main 祖先链上）→ **build**（调用 reusable workflow `.github/workflows/aot-publish.yml`，`with_hub=true`、`verify=release`、`version=<VersionPrefix>`；verify=release 精确比对 `jcc --version` 输出与 tag，允许 4 段 `.0`）→ **publish**（`needs: [preflight, build]`；下载 artifact、生成 manifest、`gh release create/upload`，`--target $GITHUB_SHA` 把自动生成的 tag 钉在被测提交）。build 失败不会进入 publish，不产生半成品 Release。
- 共用：`aot-publish.yml`（`workflow_call`）是 AOT 构建 + 验证的唯一实现——`daily-aot-publish.yml` 的 `jcc-aot` / `jccgui-aot` / `jcc-rtr` 矩阵与 `release.yml` 都调它（`mode=aot|rtr`、`verify=full|release|none`、`measure_startup`、`retention_days` 参数化），不再维护两份 `dotnet publish` 参数。
- 构建：NativeAOT `win-x64` 的 `jcc.exe` 与 `jcchub.exe`（`-p:Version=<version.props 的 VersionPrefix>`，全部程序集版本随之更新），去掉 pdb/xml。
- 生成 `manifest.json`（`UpdateManifest` 格式：`latestVersion` / `channel` / `releases[{version, downloadUrl, sha256, sizeBytes, releaseNotes, publishedAt}]`），`downloadUrl` 用相对名 `jcc.exe`（相对清单所在 Release 资产路径解析）。
- 同一 Release 上传 `jcc.exe`、`jcchub.exe`、`manifest.json`；已存在则 `gh release upload --clobber`（幂等重跑）。

### D2. 默认清单地址指向 GitHub「latest release」资产

`JccEndpointsResolver.UpdateManifestUrl` 未设 `JCC_UPDATE_MANIFEST_URL` 时，由 `ReleasesPageUrl` 派生：

```
https://github.com/{RepoOwner}/{RepoName}/releases/latest/download/manifest.json
```

owner/repo 仍走 `JCC_REPO_OWNER` / `JCC_REPO_NAME` 覆盖（ADR 0063）。旧常量 `update.jcc.dev` 不再作为默认值。

### D3. 配置解析优先级：环境变量 > `settings.yml` 的 `update` > 默认值

新增 `UpdateSourceConfigResolver`（`Core.Configuration`）：

- `Resolve(SettingsJson?)` / `ResolveAsync(IFileSystem)`；
- `sourceType` 默认 `static`，`manifestUrl` 空则回退 `JccEndpointsResolver.UpdateManifestUrl`，`channel` 默认 `stable`；
- `checkOnStartup` 默认 `true`，`checkIntervalHours` 默认 `24`（**0 = 每次打开都检查**），`autoUpdate` 默认 `false`（只提示，不自动替换）。

`UpgradeService` 不再只在构造时看环境变量：未显式注入 `IUpdateSource`/`UpdateSourceConfig` 时，按上述解析器懒加载更新源。`/upgrade`（手动更新）因此自动吃到 settings 配置与 GitHub 默认清单。

### D4. 启动后台更新检查（`UpdateStartupCheck` + 功能开关）

- 位置：`modules/cognition/hands/update/UpdateStartupCheck.cs`；由 CLI 主入口在非子命令路径启动一次（`Task.Run`，不阻塞首帧/非交互回合）。
- 开关（两层，均默认开/可关）：
  - 功能开关 `UpdateCheck`（`JCC_UPDATE_CHECK`，默认 `true`）— 总闸；
  - `update.checkOnStartup`（默认 `true`）— 用户级开关。
- 检查间隔：状态文件 `~/.jcc/update-check.json` 记录 `lastCheckedAt`；距上次 ≥ `checkIntervalHours` 小时才发起网络检查；`checkIntervalHours <= 0` 表示每次打开都检查。检查一旦结束（无论有无更新/失败）都写入时间戳，避免离线时每次启动都重试。
- 发现新版本：
  - `autoUpdate=true` → 后台下载（SHA256 校验）并 `ApplyUpdateAsync` 替换 exe，下次启动生效，输出「已自动更新到 vX，重启 jcc 后生效」；
  - `autoUpdate=false` → 只提示「发现新版本 vX — 运行 /upgrade 更新」，不下载。
- 提示通道：TUI 用 `BridgeEvent.SystemNotice`（引擎加载后读取后台任务结果）；非交互 `-p` 若检查已先完成，用 `App.ErrorConsole.Info` 写 stderr；结构化输出模式同样只写 stderr。
- 超时预算（`params-cognition.yaml` 参数 + `FeatureFlagCatalog.GetTimeSpan`）：检查 15s、下载 600s、非交互提示等待 500ms。
- 测试隔离：`JccEnvBuilder` 默认注入 `JCC_UPDATE_CHECK=0`，E2E 不触碰公网。

### D5. 明确不做

- 不做独立 updater 进程 / zip 差分包 / 重启拉起（沿用 0064「进程内替换 exe + 重启生效」）；
- 不在启动路径同步等待网络（启动预算 ADR 0186）；
- 不自动修改 `settings.yml` 的 `autoUpdate`（默认保持手工确认）。

## 3. 替代方案

- **启动时同步检查更新**：一次公网往返拖慢每次启动，违背 0186 启动预算；未采用。
- **默认自动替换（autoUpdate 默认 true）**：未经用户同意改二进制，风险高；保留显式开关；未采用。
- **只靠 `/upgrade` 手动检查**：不满足「每天/每次打开 get 一次」诉求；未采用。
- **自建更新服务器（0064 的 UpdateServer 独立部署）**：额外运维成本；GitHub Release 资产已满足静态清单 + 下载；未采用。

## 4. 后果

- 正面：打一个 `v*` tag 即产出可下载的 Release 与更新清单；客户端开箱即可按 24h（或每次打开）后台检查更新，支持手动 `/upgrade` 与 `autoUpdate` 自动替换。
- 负面：默认清单依赖 GitHub 可达性；检查失败静默（仅 `Diag` 日志），离线环境可 `JCC_UPDATE_CHECK=0` 或 `checkOnStartup: false` 关闭。
- 中性：`UpgradeService` 惰性解析更新源，首次检查会读一次 `settings.yml`；`UpdateManifest` 契约不变。
