# TASK310 — GitHub Release 发布与启动后台更新检查

- 状态：implemented（2026-12-19）
- 上游：[ADR 0226](../adr/endpoint_update/0226-github-release-and-startup-update-check.md)、[ADR 0064](../adr/endpoint_update/0064-pluggable-update-source-auto-update.md)、[ADR 0063](../adr/endpoint_update/0063-unified-external-endpoints.md)

## 1. 范围

| 做 | 不做 | 理由 |
|---|---|---|
| `.github/workflows/aot-publish.yml`（reusable，AOT 构建+验证唯一实现）+ `daily-aot-publish.yml` / `release.yml` 共用：release = preflight → build（needs）→ publish，tag 提交须为 main 祖先 | 扩展 UpdateServer 为公网服务；复用旧 run 的 artifact | GitHub Release 资产已能承载静态清单 + 下载；tag 重编自包含可重跑；daily artifact 只留 7 天且跨 run 查找脆弱 |
| 默认清单地址 → GitHub latest release 的 `manifest.json` | 保留 `update.jcc.dev` 默认值 | 该域名无服务，404 |
| `UpdateSourceConfigResolver`：env > settings.update > 默认 | 重写 0064 更新源实现 | 复用既有 `IUpdateSource` 六种源 |
| `UpdateStartupCheck`：启动后台检查，24h 间隔（0=每次打开），状态落盘 | 启动路径同步等待网络 | ADR 0186 启动预算 |
| `update.autoUpdate=true` 自动下载+SHA256+替换；false 只提示 | 自动重启/独立 updater | 沿用 0064 语义，下次启动生效 |
| 总开关 `UpdateCheck` / `JCC_UPDATE_CHECK` + `checkOnStartup` | 默认强开自动替换 | 安全默认：autoUpdate=false |
| 启动时清理上次残留的 `jcc.exe.old`（运行中删不掉） | 删运行中文件 | Windows 运行映像无法删除 |
| TUI SystemNotice / 非交互 stderr 提示；`/upgrade` 手动路径打通 | SDK 协议新增事件 | 现有通道足够 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `.github/workflows/aot-publish.yml`（workflow_call：publish + verify + artifact）被 `daily-aot-publish.yml`（矩阵 jcc-aot/jccgui-aot/jcc-rtr）与 `release.yml` 共用 | GitHub Actions | 是 | 是：YAML 解析通过（reusable inputs 9 项；两调用方 `with` 键全部命中且 required 齐全；矩阵+reusable 与调用 job 允许关键字名称均核对）；未在 GitHub 真实触发（本地无法） |
| `release.yml` 三段 job：preflight（version + tag 必须 main 祖先）→ build（needs preflight，调 reusable）→ publish（needs 两者，下载 artifact → manifest → gh release） | GitHub Actions | 是 | 是：YAML 解析 3 jobs；preflight 的版本正则本地验证（仅 `vX.Y.Z` 纯数字通过，main/v1.2/带后缀拒绝）；`git merge-base --is-ancestor` 语义用本仓 HEAD~1 vs origin/main 实测 exit=0（当前 w2 HEAD 未合入 main → 预期拒绝）；manifest 生成脚本本地实测 JSON 合法且 releases 为数组 |
| **单一版本源 `version.props`**：根 `Directory.Build.props` 与 `native_tui/Directory.Build.props` 都 `<Import>` 仓库根 `version.props` 的 `VersionPrefix`（+ `VersionSuffix` 条件） | 全仓所有工程（jcc / NativeTui.Host / native_tui / native_gui） | 是 | 是：`dotnet msbuild <4 个工程> -getProperty:Version/VersionPrefix/VersionSuffix` 全部求值 `1.0.0 / 1.0.0 / ""`；`-p:Version=9.9.9` 覆盖生效；`CI_BUILD=true BUILD_NUMBER=42` 时 `Version=1.0.0-ci-42`、`VersionSuffix=ci-42` 仍生效；`Build-AllDomains` 239 项目通过；`jcc.exe --version` = `JoinCode v1.0.0.0` |
| **版本吻合闸门 + 自动 tag**：preflight 读 `version.props` 求值；`workflow_dispatch` 的 tag 可选（留空=由 VersionPrefix 自动生成 `vX.Y.Z`），push tag/显式输入必须等于 VersionPrefix；aot-publish `verify=release` 再精确比对 `jcc --version`（允许 4 段 `.0`）；`gh release create --target $GITHUB_SHA` | release preflight / aot-publish verify / publish | 是 | 是：本地原样抽 preflight 两段脚本跑 6 例——read-version `1.0.0` OK；dispatch 空 tag → 输出 `tag=v1.0.0 version=1.0.0` OK；dispatch `v1.0.0` OK；dispatch `v2.0.0` → exit 1「版本错位：tag=2.0.0 ≠ jcc 版本（version.props VersionPrefix）=1.0.0」；push tag `v1.0.0` OK；push tag `v1.0.1` → exit 1「版本错位」 |
| `JccEndpointsResolver.UpdateManifestUrl` → latest release manifest | 默认 `UpdateSourceConfig` / `/upgrade` / 启动检查 | 是 | 是：`JccEndpointsTest.UpdateManifestUrl_Default_...` 通过 |
| `UpdateSourceConfigResolver`（env > settings > 默认） | `UpgradeService` / `UpdateStartupCheck` | 是 | 是：`UpdateSourceConfigTests` 新增 3 条（settings 生效/环境变量覆盖/默认值）通过 |
| `UpgradeService` 懒加载更新源（settings 接线） | DI `/upgrade`、手动更新 | 是 | 是：真机 `slash_call /upgrade check`（settings 配 local 源）输出 `最新版本: 99.0.0` / `有新版本可用!`；`download` 下载完成 + SHA256 校验通过；`apply` 安装成功且副本 exe sha 与清单一致 |
| `JccFeatureFlag.UpdateCheck`（`JCC_UPDATE_CHECK`） | `UpdateStartupCheck.RunAsync` 总闸 | 是 | 是：`FeatureFlagCatalogParametersTests` 17 开关；`JccFeatureFlagsTests` 默认启用/`0` 关闭；真机 `JCC_UPDATE_CHECK=0` 不检查不写状态 |
| `UpdateStartupCheck`：间隔/状态文件/提示/自动替换 | CLI 主入口后台任务 | 是 | 是：真机 appA 首次 `-p hi` → stderr `ℹ 发现新版本 99.0.0 — 运行 /upgrade 更新`，写 `update-check.json`；appB 二次运行 `noticeInLog=False stateUnchanged=True mtimeUnchanged=True` |
| TUI 提示（SystemNotice）+ 非交互提示（ErrorConsole.Info） | 真实用户启动路径 | 是 | 是：非交互见上；TUI `JCC_FORCE_TTY=1 --force-interactive --await 8` 屏幕出现 `发现新版本 99.0.0 — 运行 /upgrade 更新`（state 落盘；stdin EOF 后 exit=210） |
| `autoUpdate=true` 后台下载 + 替换 exe（settings + `checkIntervalHours: 0`） | 高版本清单发现更新 | 是 | 是：真机 appC → stderr `ℹ 已自动更新到 v99.0.0，重启 jcc 后生效`，副本 `jcc.exe` sha == feed 负载 sha，state 落盘 |
| 启动时清理 `jcc.exe.old` 残留 | `Program.StartBackgroundUpdateCheck` | 是 | 是：appcopy2 放 `jcc.exe.old` + `JCC_UPDATE_CHECK=0` 运行 → `oldBefore=True oldAfter=False notice=False stateExists=False` |
| E2E 隔离：`JCC_UPDATE_CHECK=0` | `JccEnvBuilder` 默认环境 | 是 | 是：全仓编译 + E2E 环境构造编译通过 |

## 3. 改动文件

```
version.props（新增, 单一版本源）
Directory.Build.props
native_tui/Directory.Build.props
.github/workflows/aot-publish.yml（新增, reusable）
.github/workflows/daily-aot-publish.yml
.github/workflows/release.yml
README.md
resources/config/feature_flags/flags.yaml
resources/config/feature_flags/params-cognition.yaml
modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs
modules/abstractions/abstractions_primitives_shared/shared/JccEndpoints.cs
modules/abstractions/abstractions_utils/constants/jcc_mcp/JccEndpointsResolver.cs
modules/guard/guard_configuration/core/mapping/UpdateSourceConfig.cs
modules/guard/guard_configuration/core/mapping/UpdateSourceConfigResolver.cs（新增）
modules/cognition/hands/integration/core/UpgradeService.cs
modules/cognition/hands/update/check/UpdateStartupCheck.cs（新增）
modules/apps/cli/core/commands/core/Program.cs
modules/apps/cli/core/commands/core/Program.UpdateCheck.cs（新增）
modules/apps/native_tui_host/Program.cs
test/unit/testing.common/process/JccEnvBuilder.cs
modules/cognition/hands_api_tests/integration/UpdateStartupCheckTests.cs（新增）
modules/cognition/hands_api_tests/integration/UpgradeServiceTests.cs
modules/cognition/hands_api_tests/integration/UpgradeServiceUpdateTests.cs
modules/cognition/hands_api_tests/integration/UpdateSourceConfigTests.cs
test/unit/abs.core.tests/constants/JccEndpointsTest.cs
test/unit/abs.core.tests/feature_flags/FeatureFlagCatalogParametersTests.cs
test/unit/abs.core.tests/feature_flags/JccFeatureFlagsTests.cs
docs/README.md
docs/reference/params.md / env-vars.md / modules.md（重新生成）
```

## 4. 验收记录

**编译**：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Full` → `通过：239 个项目，用时 02:10.12`。

**测试**：

| 项目 | 过滤 | 结果 |
|---|---|---|
| `Hands.Api.Tests` | `FullyQualifiedName~Upgrade|FullyQualifiedName~Update` | 68 通过 |
| `Abs.Core.Tests` | `FeatureFlag|JccEndpoints` | 38 通过 |
| `Composition.Tests` | `Upgrade` | 15 通过 |

**门禁**：`Verify-FeatureFlagCatalog.py` OK（17 开关 / 6 阈值 / 1134 参数）；`Verify-EnvCatalog.py` OK（156 项）；`Verify-AdrNumbering.py` OK（220 个 ADR）；`Sync-OrgReferenceDocs.py --check` OK；`Gen-UserReferenceDocs.py --check` OK（重新生成 env-vars.md 后）；`Verify-NoLockPrimitives.py` OK；`Verify-NoBareTaskCompletionSource.py` OK；`Verify-ExplicitOrder.py` OK；`Verify-PartCatalog.py` / `Verify-Capabilities.py` / `Verify-NodeConsistency.py` / `Verify-BuildCoverage.py` / `Verify-ConstClassification.py` OK（`Verify-ServiceClassification.py` 提示 typed=1060 高于基线 1059 — 非本次改动引入，退出码 0）。

**单一版本源与发布闸门（本地复查）**：

- `dotnet msbuild <JoinCode / NativeTui.Host / NativeTui.Core / NativeGui.Host> -getProperty:Version -getProperty:VersionPrefix -getProperty:VersionSuffix` → 四个工程均 `1.0.0 / 1.0.0 / ""`（证明 native_tui 已共用根 `version.props`）。
- `-p:Version=9.9.9 -p:VersionPrefix=9.9.9` 覆盖仍生效；`CI_BUILD=true BUILD_NUMBER=42` → `Version=1.0.0-ci-42, VersionSuffix=ci-42`。
- preflight 两段脚本原样抽出实跑：read-version → `[OK] jcc 版本（version.props）= 1.0.0`；dispatch 空 tag → `tag=v1.0.0 version=1.0.0`；dispatch `v1.0.0` OK；dispatch `v2.0.0` → exit 1「版本错位：tag=2.0.0 ≠ jcc 版本（version.props VersionPrefix）=1.0.0」；push tag `v1.0.0` OK；push tag `v1.0.1` → exit 1「版本错位」。
- `Build-AllDomains.ps1` 全仓（含 native_tui / native_gui）239 项目通过；`jcc.exe --version` 输出 `JoinCode v1.0.0.0`（exit 0）。

**真机**（Debug 构建 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`；隔离 `JCC_APP_DATA_FOLDER=.xxx/update-acceptance/app*`）：

1. 首次启动提示（local 源、manifest 99.0.0，默认 autoUpdate=false）：`jcc -p hi` → exit=10，stderr 末行 `ℹ 发现新版本 99.0.0 — 运行 /upgrade 更新`；`.xxx/update-acceptance/appA/update-check.json` = `{"lastCheckedAt":"2026-12-18T17:34:04.8297166+00:00"}`。
2. 24h 间隔门控：同一 app 目录立即再跑 → `exit=10 noticeInLog=False stateUnchanged=True mtimeUnchanged=True`。
3. settings + `checkIntervalHours: 0` + `autoUpdate: true`（appC / 副本 `appcopy`）：stderr `ℹ 已自动更新到 v99.0.0，重启 jcc 后生效`；副本 `jcc.exe` sha == feed 负载 sha；`update-check.json` 落盘。
4. 旧备份清理（appcopy2 + `JCC_UPDATE_CHECK=0`）：`oldBefore=True oldAfter=False notice=False stateExists=False`。
5. 手动路径（`slash_call /upgrade`，appE settings 配 local 源）：`check` → `当前版本: 1.0.0.0 / 最新版本: 99.0.0 / 有新版本可用!`；`download` → `下载完成 ... SHA256 校验通过`；`apply` → `更新安装成功! 请重启 jcc 生效`（副本 exe sha 与 feed 一致）。
6. TUI：`JCC_FORCE_TTY=1 --force-interactive --await 8` 重定向驱动 → 屏幕输出 `发现新版本 99.0.0 — 运行 /upgrade 更新`，state 落盘。

**未验证路径（如实披露）**：

- `.github/workflows/release.yml` / `aot-publish.yml` / `daily-aot-publish.yml` 未在 GitHub 真实触发（需 push tag `v*` 或 workflow_dispatch / 等定时）；仅本地校验 YAML 结构（输入键、required、表达式配对）、版本正则、`version.props` 求值、preflight 脚本模拟（6 例）、`git merge-base --is-ancestor` 语义、reusable 调用约束与 manifest 生成脚本。
- “workflow_dispatch 留空 tag 自动生成 vX.Y.Z + `gh release create --target $GITHUB_SHA`” 未在 GitHub 实跑（逻辑已在 preflight 脚本模拟验证；gh 的 target 参数沿用 gh CLI 既有能力）。
- 默认 GitHub 清单地址的真实网络拉取未在本机打通（本机无公网 Release 资产）；以 `UpdateManifestUrl_Default_...` 单测 + local 源真机覆盖。
- TUI 真机通过重定向 + `JCC_FORCE_TTY=1` 驱动，末态 exit=210 为 stdin EOF 退出（非提示路径失败）。

**清理**：验收临时目录 `.xxx/update-acceptance/`（日志 + feed + 小型隔离状态目录，约 258KB）位于 gitignore 的 `.xxx/` 下；两份 210MB 产物副本已移入 `$BOX_AGENT_SCRATCH_DIR/update-acceptance-copies/` 交运行时回收；构建产物目录无 `.update/` 或 `jcc.exe.old` 残留。
