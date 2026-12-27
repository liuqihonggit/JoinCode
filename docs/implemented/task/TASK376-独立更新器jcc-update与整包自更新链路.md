# TASK376 独立更新器 jcc-update 与整包自更新链路

<!-- TASK-STATUS
status: completed
evidence: 新增 jcc-update.exe（AOT 单文件 5.47MB）；更新器真机 4 模式（success/bad-sha/missing-required/locked 回滚）；GUI/CLI pending 启动替换并重启真机通过；GUI 启动更新旁白入队真机日志；Hands.Api.Tests 427 通过/1 跳过；Composition UpgradeCommand 17；NativeGui.Core 相关 5；Host 70；全仓构建 240 项目 0 错；PR #1181
updated: 2026-12-28
-->

- 状态：已完成（2026-12-28）
- 关联：ADR 0254（整包自更新器 jcc-update）· ADR 0226（GitHub Release 与启动更新检查）· ADR 0064（可插拔更新源）

## 1. 根因与目标

- 旧自更新由主进程自己把 `jcc.exe` 换成 `.update/jcc.exe.new`：只覆盖一个 exe；清单只有 `jcc.exe` 的 `sha256/sizeBytes/downloadUrl`，GUI / Hub / 感知进程 / 原生库 / `webui/` 不会更新；GUI 不参与启动检查。
- 斜杠命令在 GUI 与 TUI 共用：GUI 进程执行 `/upgrade apply` 会以 `jcc-gui.exe` 为替换目标，却把清单里的 `jcc.exe` 换进去 —— 把桌面客户端覆盖成 CLI。
- 目标：独立更新器 `jcc-update.exe` 放进整包；主程序（CLI/TUI 与 GUI）检查→下载校验整包→拉起更新器→退出；更新器等主进程与同目录常驻进程退出后替换整目录并重启；`autoUpdate` 下载整包后下次启动自动替换；旧 `ApplyUpdateAsync` 只允许 `jcc.exe`。

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `modules/apps/updater`（`jcc-update.exe`）：参数解析、`--version`、zip SHA256 校验、`--wait-pid`、停同目录常驻进程、防穿越解压 + 必需 exe 校验、备份替换 + 失败回滚、清理、重启 | `SelfUpdateLauncher.Launch`（宿主）与手工 CLI | ✅ | ✅ 真机 4 模式（§4）：success 替换 8 文件并重启 probe；bad-sha 提前 exit 1 不动文件；missing-required 拒绝；locked 目标文件被占 → 回滚后旧内容完整 |
| `UpdateManifestEntry.bundleUrl/bundleSha256/bundleSizeBytes`；`release.yml` 在 zip 生成之后生成 manifest 并校验 bundle 字段 | `UpgradeService.GetUpdateEntryAsync`、`DownloadBundleAsync` | ✅ | ✅ 解析单测（含 BundleFields）；`DownloadBundle_RelativeUrlFromManifest` E2E 通过（相对清单 URL 解析 + SHA）；release.yml YAML 解析通过（workflow 实跑在下次发版） |
| `UpgradeService.DownloadBundleAsync` / `StartUpdaterAsync` + `SelfUpdateLauncher`（复制更新器到 `.update`；旧安装缺失时从 zip 内提取） | `/upgrade download|apply`、`UpdateStartupCheck`、`PendingUpdateBootstrap` | ✅ | ✅ 单测：UpdateStartupCheckTests 9、UpgradeCommandTest 17（apply→Exit、启动失败不退出、旧清单只提示、下载失败不启动）；真机 GUI/CLI pending 走同一 Launch 成功 |
| `ApplyUpdateAsync` 宿主守卫：当前进程不是 `jcc.exe` 一律拒绝并提示 `/upgrade apply` | 遗留单文件替换路径（新流程不再调用） | ✅ | ✅ 单测 `ApplyUpdateAsync_NonCliHost_RefusesSingleExeReplacement` |
| `/upgrade apply/auto`：DownloadBundle → StartUpdater → `ChatCommandResult.Exit()`；GUI `ExitRequested` → `DshWebUiWindow` → `App.RequestExit()` → `Shutdown()`；TUI 沿用 `shell.RequestExit` | TUI / GUI 斜杠命令 | ✅ | ✅ 单测 apply 成功 ShouldContinue=false、失败保持 Continue；GUI 退出接线编译通过；未做 GUI 输入框实敲（见 §4 未验证） |
| `UpdateStartupCheck` autoUpdate：下载整包 + 写 pending 标记（`PendingUpdateState` JSON）；`PendingUpdateBootstrap.TryApplyAsync` 在 CLI 交互入口（`Program.RunMainBodyAsync`）与 GUI `Program.Main` 单实例后调用，拉起更新器返回 true 后宿主 return 0 | CLI / GUI 宿主入口 | ✅ | ✅ 真机：GUI 与 CLI pending 启动场景 first pid exit=0 → updater 替换 → 重启 jcc-gui.exe / jcc.exe（§4 日志） |
| GUI 启动更新检查：`DshWebUiWindow.AttachEngineAsync` 引擎就绪后调 `UpdateStartupCheck.StartBackground`；`DshHostServices.PublishUpdateNoticeAsync` 无会话暂存、首个 `session/follow` 就绪后 `FlushPendingUpdateNoticeAsync` 补发 `session/notice` | 桌面客户端 GUI | ✅ | ✅ 真机：GUI 启动查本地 manifest 9.9.9 → 日志 `update notice queued (no open session)`；单测 `DshUpdateNoticeTests` 2 例（无会话暂存→flush 后 journal 落 `session/notice` source=updater；有会话立即投递） |
| `aot-publish.yml` with_hub 增发 jcc-update 并校验存在与 `--version`=tag；`release.yml` 资产加 `jcc-update.exe`、manifest 校验 `bundleSha256/bundleUrl`；`build/publish.ps1` Step 2d + 缺件检查 | 发布流水线 / 本地发布脚本 | ✅ | ✅ YAML 解析通过；本地 AOT publish jcc-update 成功（5,468,160 字节单文件，`--version` → `JoinCode v1.0.0.0`） |
| README（安装表 jcc-update、更新流程段、zip 不含 manifest 修正）/ docs/manual「更新（/upgrade）」小节 | 用户文档 | ✅ | ✅ 文档门禁通过（§4） |

## 3. 改动文件

```
modules/apps/updater/JccUpdate.csproj / GlobalUsings.cs / Program.cs / UpdaterOptions.cs / UpdateLog.cs / UpdateInstaller.cs   新（jcc-update.exe）
modules/apps/module.slnx                                           登记 updater 项目
modules/apps/cli/JoinCode.csproj                                   ProjectReference(ReferenceOutputAssembly=false) 构建顺序
modules/abstractions/abstractions_primitives_shared/shared/UpdateManifest.cs   bundleUrl/bundleSha256/bundleSizeBytes
modules/abstractions/abstractions_interfaces/interfaces/application/IUpgradeService.cs  DownloadBundleAsync/StartUpdaterAsync
modules/cognition/hands/integration/core/UpgradeService.cs         整包下载/启动更新器/ApplyUpdateAsync 宿主守卫
modules/cognition/hands/update/install/SelfUpdateLauncher.cs       新
modules/cognition/hands/update/install/PendingUpdateBootstrap.cs   新（PendingUpdateState + 启动前应用 + JSON 上下文）
modules/cognition/hands/update/check/UpdateStartupCheck.cs         autoUpdate 走整包下载 + pending 标记
modules/composition/slash/system/system2/UpgradeCommand.cs         download/apply/auto 走整包更新器；apply 成功返回 Exit
modules/apps/cli/core/commands/core/Program.cs                     交互入口 pending 引导
native_gui/apps/NativeGui.Host/core/Program.cs                     单实例后 pending 引导
native_gui/apps/NativeGui.Host/core/App.axaml.cs                   s_desktop + RequestExit
native_gui/apps/NativeGui.Host/web_host/DshWebUiWindow.cs          ExitRequested 接线 + 启动更新检查 + 旁白发布
native_gui/src/NativeGui.Core/web_host/DshHostServices.cs          PublishUpdateNoticeAsync / FlushPendingUpdateNoticeAsync
native_gui/src/NativeGui.Core/web_host/DshWebHost.Stream.cs       session/follow Ready 后补发暂存旁白
native_gui/tests/native_gui.core.tests/web_host_runtime/DshUpdateNoticeTests.cs  新（2 例）
modules/cognition/hands_api_tests/integration/*.cs                 UpdateStartupCheckTests / UpgradeServiceUpdateTests / UpdateFlowE2ETests / UpdateManifestParserTests
modules/composition/composition_tests/commands_wave123/UpgradeCommandTest.cs
.github/workflows/aot-publish.yml / release.yml                    jcc-update 发布/校验、manifest bundle 字段、资产
build/publish.ps1                                                  Step 2d + 缺件检查
README.md / docs/manual.md                                        更新说明
docs/implemented/adr/endpoint_update/0254-bundle-updater-jcc-update.md  新 ADR
resources/jcca/doc_metadata.yaml / docs/README.md                 登记与计数
docs/reference/modules.md                                          重新生成（18 域 / 233 工程）
modules/apps/README.md                                             Update-ModuleReadme 生成 JccUpdate 行
non_deliverables_tools/architecture/baseline.json                  重冻结（apps→abstractions/infrastructure 2 条边，473→475）
```

## 4. 验收记录（原样输出）

**更新器真机（`.xxx/update-test-driver.ps1`，fixture：install 旧内容 OLD-*，newpkg 新内容 NEW-*，probe.exe 记录自己被拉起）**

```
===== success
MODE=success exit=0 elapsedMs=3270 dummyExit=True
[INFO] zip sha256 ok: a0780a06a941ec9cbe3acacf3d98e7fd5512e22fbfa1cc730bc9bb6d9b37969e
[INFO] main process exited: pid=20000
[INFO] extracted files=8
[INFO] replaced files=8 backedUp=7
[INFO] restarted probe.exe pid=65184
jcc.exe = NEW-jcc.exe
extra.dll exists = True
restarted.txt = started 2026-12-27T19:53:54.1487247Z
zip exists = False ; staging exists = False ; backup exists = False
===== bad-sha
MODE=bad-sha exit=1 elapsedMs=245 dummyExit=False
[ERROR] 更新包 SHA256 不匹配: 期望=0000… 实际=b3a5cb46…
jcc.exe = OLD-jcc.exe ; extra.dll exists = False ; zip exists = True
===== missing-required
MODE=missing-required exit=1 elapsedMs=3224
[INFO] extracted files=7
[ERROR] 更新包缺少必需文件: jcchub.exe
jcc.exe = OLD-jcc.exe ; extra.dll exists = False
===== locked
MODE=locked exit=1 elapsedMs=3225
[ERROR] 替换失败，回滚: The process cannot access the file because it is being used by another process.
[ERROR] 替换失败已回滚: The process cannot access the file because it is being used by another process.
jcc.exe = OLD-jcc.exe ; webui/index.html = OLD-webui ; extra.dll exists = False
```

**本地 AOT 发布（jcc-update）**：`dotnet publish modules/apps/updater/JccUpdate.csproj -c Release -r win-x64 -o .xxx/release-audit/updater-aot … -p:TrimMode=full -p:InvariantGlobalization=true` exit=0，产出单文件 `jcc-update.exe` 5,468,160 字节；`.xxx/release-audit/updater-aot/jcc-update.exe --version` → `JoinCode v1.0.0.0`（rc=0）；无参打印用法（rc=2）。

**GUI pending 启动替换（`.xxx/update-e2e-gui.ps1`：Debug GUI 输出目录 + AOT jcc-update.exe + `.update/pending-update.json` + 整包 zip，zip 内含 `update-probe.txt`）**

```
first pid=15960
probe exists=True content=UPDATED-1.0.1
first exited=True exitCode=0
[INFO] start pid=18188 waitPid=15960 target=…\.xxx\update-e2e-gui\install
[INFO] zip sha256 ok: ca7be16d…
[INFO] main process exited: pid=15960
[INFO] extracted files=6
[INFO] replaced files=6 backedUp=2
[INFO] restarted jcc-gui.exe pid=13780
pending exists=False zip exists=False
jcc-gui pids=13780   path=…\.xxx\update-e2e-gui\install\jcc-gui.exe
startup_timing.log：04:14:59.694 [DSH-WEB] window created … 04:15:01.873 [DSH-WEB] engine attached: transcripts ready 04:15:01.887 [DSH-WEB] permission preset applied=auto
```

**CLI pending 启动替换（`.xxx/update-e2e-cli.ps1`：CLI Debug 输出目录同构 fixture）**

```
first pid=32456
probe exists=True content=CLI-UPDATED-1.0.1
first exited=True exitCode=0
[INFO] main process exited: pid=32456
[INFO] replaced files=6 backedUp=4
[INFO] restarted jcc.exe pid=49488
pending exists=False zip exists=False
jcc pids=49488
```

**GUI 启动更新检查（`.xxx/update-e2e-gui-notice.ps1`：本地 manifest `latestVersion=9.9.9`，`JCC_UPDATE_MANIFEST_URL=http://127.0.0.1:8765/manifest.json`）**

```
04:23:10.790 [DSH-WEB] engine attached: transcripts ready
04:23:10.858 [DSH-WEB] update notice queued (no open session): 发现新版本 9.9.9 — 运行 /upgrade 更新
04:23:10.880 [DSH-WEB] stream open endpoint=workspace/follow …
```

**单测**（`dotnet test --no-build -c Debug --filter …`）：

```
Composition.Tests   FullyQualifiedName~UpgradeCommand         → 已通过! 失败:0，通过:17
Hands.Api.Tests     FullyQualifiedName~Update|~Upgrade         → 已通过! 失败:0，通过:69（新增后最终全量见 CI）
Hands.Api.Tests     FullyQualifiedName~UpdateManifestParser    → 已通过! 失败:0，通过:6
Hands.Api.Tests     FullyQualifiedName~DownloadBundle_RelativeUrl → 已通过! 失败:0，通过:1
Hands.Api.Tests     FullyQualifiedName~UpgradeServiceUpdateTests|… → 已通过! 失败:0，通过:23
NativeGui.Core.Tests FullyQualifiedName~DshUpdateNotice|~DshSuspendedNotice → 已通过! 失败:0，通过:5
NativeGui.Host.Tests 全量                                     → 已通过! 失败:0，通过:70
```

**补充**：Composition.Tests 全量 1792 例中 1791 通过、1 例失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`（断言输出含「由本机 Hub 管理」，实际因本机环境变量 DEEPSEEK_API_KEY 存在而报「凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY）」——与本任务改动无关的环境依赖用例）；Build-AllDomains Fast 模式 240 项目通过；`Verify-DocMetadata` / `Verify-TaskNumbering` / `Verify-LineEndings` / `Verify-AdrNumbering` / `Verify-JccaRegulation` / `Verify-ConstClassification` / `Verify-EnvCatalog` / `Verify-FeatureFlagCatalog` / `Verify-NoWarnCentralized` / `Verify-BuildCoverage`(276 工程) / `Verify-PerceptionCatalog` / `Verify-AnalyzerGuidance --strict` / `Verify-Invariants --strict` / `Gen-UserReferenceDocs --check` / `Sync-OrgReferenceDocs --check` / `Sync-CatalogDocs --check` / `ArchitectureGate -Mode Validate` 全部通过。

**未验证路径及原因**

- 未在真实 GUI 输入框里实敲 `/upgrade apply`（需要 WebView2 界面自动化；命令分发/退出用单测 + `ExitRequested` 接线编译覆盖，pending 启动链路真机验证）。
- 未用真实 GitHub Release 的新清单实跑（需等下次发版生成带 bundle 字段的 manifest；本次用本地 HTTP manifest + 整包 zip 验证了同协议）。
- `release.yml` / `aot-publish.yml` 仅本地 YAML 解析与本地等价 AOT publish 验证（workflow 实跑在下次 Release）。

## 5. 发布执行记录

- PR #1181 已合并（main `b49fa5ede`，2026-12-28），全部 CI 检查通过。
- 待下一次 GitHub Release（版本号高于 1.0.0）发布后回填：Release 资产清单中的 `jcc-update.exe`、`manifest.json` 的 `bundleUrl`/`bundleSha256`/`bundleSizeBytes` 实值、以及由真实 Release 清单驱动的升级验证。

<!-- 🤖 Auto Decision: 更新器独立成 modules/apps/updater 进程而不是主进程内替换 / 原因: Windows 运行中 exe 不能覆盖自身且 DLL/子进程文件被占用，只有主进程退出后替换整包才可行；独立 exe 可随 zip 分发 / 替代方案: 版本目录切换（需安装器/启动器改造）/ 验证: 更新器真机 4 模式 + GUI/CLI pending 替换重启 -->
<!-- 🤖 Auto Decision: 清单新增 bundleUrl/bundleSha256/bundleSizeBytes 并保留旧 downloadUrl/sha256/sizeBytes / 原因: v1.0.0 旧客户端仍会解析 downloadUrl=jcc.exe，改语义会把 zip 当 exe 覆盖 / 替代方案: 换清单文件名（旧客户端拿不到更新） / 验证: UpdateManifestParserTests 6 例通过 -->
<!-- 🤖 Auto Decision: autoUpdate 改为下载整包 + pending 标记、下次启动在宿主入口拉起更新器 / 原因: 启动检查异步执行时不能强退用户正在用的界面，旧「下次启动生效」语义保持一致 / 替代方案: 下载后立即退出（打断会话）/ 验证: UpdateStartupCheckTests + GUI/CLI pending 真机 -->
<!-- 🤖 Auto Decision: GUI 更新旁白无打开会话时暂存并在首个 session/follow 就绪后补发 / 原因: 启动检查早于前端建流（真机 04:15:48 早于会话流），直接丢弃用户看不到；session/notice 只投已订阅会话 / 替代方案: 轮询等待（30s 仍无会话）/ 验证: 真机 queued 日志 + DshUpdateNoticeTests 2 例 -->
<!-- 🤖 Auto Decision: ApplyUpdateAsync 拒绝非 jcc.exe 宿主 / 原因: 遗留路径在 GUI 进程会把 jcc-gui.exe 覆盖成 jcc.exe / 替代方案: 删除方法（公开接口破坏 + 旧测试）/ 验证: ApplyUpdateAsync_NonCliHost_RefusesSingleExeReplacement -->
