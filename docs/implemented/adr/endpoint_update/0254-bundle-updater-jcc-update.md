# 0254. 整包自更新器 jcc-update：主程序检查→拉起→退出，更新器替换→重启

> 根因：0226 的启动检查与 /upgrade 由主进程自己把 `jcc.exe` 单文件换掉 —— 只覆盖 CLI 宿主，zip 里的 `jcc-gui.exe` / `jcchub.exe` / `jccperception.exe` / 原生库不会更新；GUI 也不参与检查；在 GUI 进程执行 `/upgrade apply` 会用清单里的 `jcc.exe` 覆盖 `jcc-gui.exe`。
> 触发条件：涉及「自更新 / jcc-update / manifest bundle 字段 / Release 载荷」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-28（到期复审；条件变化即重估）

- 状态：accepted（2026-12-28 实现，TASK376）
- 日期：2026-12-28
- 上游：[ADR 0064](0064-pluggable-update-source-auto-update.md)（可插拔更新源）、[ADR 0226](0226-github-release-and-startup-update-check.md)（GitHub Release 发布与启动后台更新检查）
- 影响面：`modules/apps/updater`（`jcc-update.exe`）、`UpdateManifestEntry`、`IUpgradeService`/`UpgradeService`、`UpdateStartupCheck`、`PendingUpdateBootstrap`、`UpgradeCommand`、GUI 启动检查与退出接线、`.github/workflows/release.yml` / `aot-publish.yml`、`build/publish.ps1`

## 1. 背景

0226 落地的自动更新是「主进程内换单个 exe」：`UpgradeService.ApplyUpdateAsync` 把当前进程 exe 改名为 `.old`，把下载的 `jcc.exe.new` 移成当前 exe 名，下次启动生效。三个缺口：

1. 清单 `downloadUrl/sha256/sizeBytes` 只描述 `jcc.exe`，GUI / Hub / 感知进程 / 原生库与 `webui/` 不在更新范围内；
2. 启动检查只在 CLI 主入口调用，GUI 完全不检查；
3. 斜杠命令链路 CLI/TUI/GUI 共用：GUI 进程里 `/upgrade apply` 的替换目标是 `jcc-gui.exe`，换进去的却是清单里的 `jcc.exe` —— 会把桌面客户端覆盖成 CLI。

## 2. 决策

### D1. 独立更新器 `jcc-update.exe`（`modules/apps/updater`，随整包分发）

- 主程序只检查、下载、校验、拉起更新器，然后**退出自己**；替换与重启交给独立进程。
- 协议：`jcc-update.exe --wait-pid <pid> --zip <zipPath> --sha256 <hex> --target <exeDir> --restart <exeName> [--wait-seconds <n>] [--log <path>]`，`--version` 供发布校验。
- 行为：校验 zip SHA256 → 等主进程退出（超时 120s）→ 停掉仍从安装目录运行的同目录常驻进程（`jcchub.exe` / `jccperception.exe` 等）→ 解压到 `.update/staging`（拒绝绝对路径与 `..`，必须含 5 个宿主 exe）→ 逐文件把旧文件移入 `.update/backup` 再移入新文件 → 任意失败按逆序删除新文件并恢复备份 → 成功后清理 staging/backup/zip/pending 标记 → 以目标目录为工作目录重启 `<restartExeName>`。
- 更新器自身运行在 `.update` 的副本里（`SelfUpdateLauncher` 负责复制），不锁住安装目录里即将被替换的 `jcc-update.exe`。安装目录没有 `jcc-update.exe`（v1.0.0 旧安装）时从整包 zip 内提取。

### D2. 清单扩展（向后兼容）

`UpdateManifestEntry` 新增可选字段 `bundleUrl` / `bundleSha256` / `bundleSizeBytes`；保留 `downloadUrl` / `sha256` / `sizeBytes`（仍指向 `jcc.exe`）供 v1.0.0 旧客户端解析。`release.yml` 在生成整包 zip **之后**生成 `manifest.json` 并填写三个 bundle 字段（`bundleUrl` 为相对清单地址的 zip 文件名）。

### D3. 主程序流程

- `/upgrade apply` / `/upgrade auto`：`DownloadBundleAsync`（整包下载 + SHA256 校验）→ `StartUpdaterAsync`（`SelfUpdateLauncher.Launch`）→ 命令返回 `ChatCommandResult.Exit()`；TUI 响应退出回调结束进程，GUI 的 `ExitRequested` 事件由 `DshWebUiWindow` 订阅后经 `App.RequestExit()` 正常 `Shutdown()`。
- `update.autoUpdate: true` 的启动检查：下载整包并写 `.update/pending-update.json`（`version/zipPath/sha256`），提示「下次启动自动完成更新」；**下次启动**在宿主入口（CLI 交互路径 `Program.RunMainBodyAsync`、GUI `Program.Main` 抢到单实例后）调用 `PendingUpdateBootstrap.TryApplyAsync`，校验 zip 存在与 SHA256 后拉起更新器并立刻返回 0。
- 旧清单没有 `bundleUrl` 时只提示运行 `/upgrade`，不回退到单文件替换。
- GUI 启动检查在 `DshWebUiWindow.AttachEngineAsync` 引擎就绪后调用 `UpdateStartupCheck.StartBackground`；提示经 `DshHostServices.PublishUpdateNoticeAsync` 以 `session/notice` 旁白广播，无打开会话时暂存，首个 `session/follow` 流就绪后补发。

### D4. 安全边界

- `UpgradeService.ApplyUpdateAsync` 只允许当前进程 exe 为 `jcc.exe`；其它宿主（`jcc-gui.exe`）直接失败并提示走整包更新器。新流程不再调用它。
- 更新器替换失败必须回滚已移动文件；zip 校验不通过、缺必需 exe 时不得触碰安装目录。
- 重启宿主使用 `UseShellExecute=true`，保证 TUI（控制台子系统）在新窗口打开；GUI（WinExe）正常出窗口。

### D5. 发布链路

- `aot-publish.yml` 的 `with_hub=true` 额外发布 `modules/apps/updater/JccUpdate.csproj` 并校验 `jcc-update.exe` 存在与 `--version` 与 tag 吻合。
- `release.yml` 资产新增 `jcc-update.exe`；整包 zip 的 `publish/win-x64` 合并目录天然包含它；`build/publish.ps1` 新增 Step 2d 发布并做缺件检查。

## 3. 替代方案

| 方案 | 不选原因 |
|---|---|
| 继续主进程内单文件替换，只给 GUI 挡住 `/upgrade` | 其它文件永远不更新；zip 与资产版本漂移 |
| 更新器常驻安装目录、就地自替换 | 运行中的更新器锁住自己的文件，无法被 zip 覆盖 |
| 每次更新下载后解压到版本目录并切换指针 | 需要安装器/启动器改造，超出当前单目录绿色包形态；文件级回滚已足够 |

## 4. 验收

见 [TASK376](../../task/TASK376-独立更新器jcc-update与整包自更新链路.md) 的四列验收表与真机记录（更新器成功/坏 SHA/缺件/文件被占用回滚、GUI 与 CLI 的 pending 启动替换重启、GUI 启动更新旁白入队）。
