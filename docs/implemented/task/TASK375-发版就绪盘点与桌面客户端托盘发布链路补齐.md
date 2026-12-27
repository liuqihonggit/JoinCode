# TASK375 发版就绪盘点与桌面客户端托盘/发布链路补齐

<!-- TASK-STATUS
status: completed
evidence: 全仓构建 0 错；NativeGui.Host.Tests 70/70（含新增 GuiSingleInstanceTests 2 例）；本地 AOT publish jcc-gui 成功并跑通 --version / --dsh-smoke；真机 6 张对照截图（窗口/托盘/菜单/单实例/隐藏唤起/干净环境自动拉起 Hub）；GUI 退出菜单 rc=0；GitHub Release v1.0.0 已发布（run 52128929370 success），下载包内 jcc.exe / jcc-gui.exe --version 与 --dsh-smoke PASS
updated: 2026-12-28
-->

- 状态：已完成（2026-12-27）
- 关联：ADR 0226（GitHub Release 与更新清单）· ADR 0138 / 0143 / 0145（GUI）· ADR 0149（TUI 宿主）· ADR 0201（真实用户体验）

## 1. 发版指标盘点（发布前逐项核验）

| # | 指标 | 改前现状 | 判定 | 处理 |
|---|---|---|---|---|
| 1 | GitHub Release 流水线（版本闸门 + main 祖先 + build + manifest） | `release.yml` 三段式（TASK310） | ✅ 已有 | 沿用；新增 `build_gui` job |
| 2 | 版本单一源 | `version.props`=1.0.0，`jcc --version`=1.0.0.0 | ✅ 已有 | 发 v1.0.0 |
| 3 | TUI 双击直达桌面 | 裸 `jcc.exe` 无参数=全屏 TUI；新控制台窗口模拟双击启动并键入 `hello-doubleclick` 成功 | ✅ 已满足 | 不改代码（真机见 §4） |
| 4 | Release 资产覆盖全部入口 | 只发 jcc/jcchub/jccperception/manifest，**没有 GUI** | ❌ 缺口 | `release.yml` 新增 `build_gui`（AOT）+ 下载合并 + 上传 `jcc-gui.exe` |
| 5 | Release 资产自包含 | 单发 exe；AOT 产物旁的原生库（tree-sitter-*、onnxruntime、pdfium、Skia/HarfBuzz 等）未随包 | ❌ 缺口 | 发布整套 `JoinCode-<version>-win-x64.zip`（目录全量） |
| 6 | GUI 干净机可用 | GUI 不拉起 Hub → `LoadConfig` 报「Hub 服务不可达」→ engine attach failed，聊天不可用 | ❌ 缺口 | `HubLaunchCoordinator` 从 CLI 项目迁到 engine 共享；GUI `CreateAsync` 先 EnsureHub（B3） |
| 7 | GUI 右下角托盘图标 | 无 TrayIcon；点关闭窗口进程直接退出 | ❌ 缺口 | `GuiTrayController`：托盘图标 + 关闭到托盘 + 菜单「显示主窗口 / 退出 JoinCode」+ 单击唤起 |
| 8 | GUI 应用图标（exe/窗口/托盘） | 默认空白图标 | ❌ 缺口 | `Assets/jcc.ico` + `Assets/jcc-256.png`；`ApplicationIcon` + `Window.Icon` + `TrayIcon.Icon` |
| 9 | GUI 窗口初始位置/最小尺寸 | 左上角，无最小尺寸 | ❌ 缺口 | `WindowStartupLocation.CenterScreen`、`MinWidth/MinHeight` 960×600 |
| 10 | GUI 单实例 | 重复双击开多个窗口/多个宿主 | ❌ 缺口 | `GuiSingleInstance`（命名事件首建权；二启唤起前台后退出 0） |
| 11 | 发布物命名可辨识 + 版本可查 | 文件名 `NativeGui.Host.exe`、无 `--version` | ❌ 缺口 | `AssemblyName=jcc-gui`；`--version` 与 `jcc --version` 同口径 |
| 12 | 本地发布脚本 | `build/publish.ps1` 无 GUI | ❌ 缺口 | Step 2c 发布 jcc-gui + 缺件检查 |
| 13 | 下载即用说明 | README / manual 只有 build-from-source 与 TUI | ❌ 缺口 | README「Install from a GitHub Release」+ manual「桌面客户端（GUI，可选）」 |
| 14 | 发布校验闸门 | `verify=release` 只认 `jcc.exe` | ❌ 缺口 | `aot-publish.yml` 新增 `verify_exe` 输入，GUI 同闸门验 `--version` 与 tag 吻合 |
| 15 | 发布前 GUI 冒烟 | 发布 job 无 GUI 校验 | ❌ 缺口 | publish job 对下载后的 `jcc-gui.exe` 跑 `--dsh-smoke`，PASS 才上传 |

低优先（不阻塞本轮）：`.github/CHANGELOG.md` 仍停在 2025-08-29；Release 说明由 workflow 内嵌文本生成。

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `GuiSingleInstance`（core/GuiSingleInstance.cs）：命名事件 `*.Instance` 首建权判唯一、`*.Activate` 唤起信号、`Listen` 线程池等待 | `Program.Main` 正常启动路径（`--dsh-smoke` / `--webui-smoke` / `--version` 不占实例）→ `App.SingleInstance` → `Dispatcher.UIThread.Post(ShowMainWindow)` | ✅ | ✅ 单测 2 例；真机：二启 rc=0（0.1s）且隐藏窗口恢复可见（§4） |
| `GuiTrayController`（hosting/）：TrayIcon + NativeMenu（显示主窗口 / 退出 JoinCode）+ `Closing` 隐藏到托盘 + `ShutdownMode.OnExplicitShutdown` | `App.OnFrameworkInitializationCompleted` 的 DSH 默认路径 | ✅ | ✅ 真机：托盘图标出现、关闭窗口进程常驻且窗口不可见、右键菜单两项、点「退出 JoinCode」rc=0 且日志 `[tray] disposed` |
| `GuiAppIcon`（theming/）+ `Assets/jcc.ico`（6 尺寸）/ `Assets/jcc-256.png`（AvaloniaResource）+ `ApplicationIcon` | `DshWebUiWindow.Icon`、`WebUiWindow.Icon`、`TrayIcon.Icon`、exe 资源图标 | ✅ | ✅ 截图：标题栏/托盘为蓝底白色 `>_`；`ExtractAssociatedIcon(jcc-gui.exe)` 32×32 为同一图标 |
| 窗口初始居中 + `MinWidth/MinHeight` 960×600 | `DshWebUiWindow` 构造 | ✅ | ✅ 真机窗口矩形 (232,50)-(1688,989) 居中于 1920×1080 |
| `AssemblyName=jcc-gui` + `Program.ShowVersion()`（`--version`） | 发布资产命名、`aot-publish.yml verify=release`、README/manual | ✅ | ✅ `jcc-gui.exe --version` → `JoinCode v1.0.0.0` / `运行时: .NET 10.0.9` |
| `HubLaunchCoordinator` 迁入 `modules/apps/engine/app/builder/`（engine 加 `InternalsVisibleTo jcc-gui` 与允许清单） | CLI `Program`（原调用点不变）、GUI `JccChatSession.CreateAsync`（先 EnsureHub 再 CreateGuiSessionAsync） | ✅ | ✅ 真机干净数据目录：GUI 自动拉起 `jcchub.exe`（pid 12604）→ `engine attached: transcripts ready`（用时 1464ms） |
| `build/publish.ps1` Step 2c + `jcc-gui` 缺件检查 | 本地发布脚本 | ✅ | ✅ 脚本语法解析通过（`[scriptblock]::Create`） |
| `.github/workflows/aot-publish.yml` 新增 `verify_exe` 输入（默认 `jcc.exe`） | `release.yml build_gui` 传 `jcc-gui.exe` | ✅ | ✅ 本地 `--version` 输出匹配既有版本正则；YAML 解析通过 |
| `.github/workflows/release.yml`：`build_gui` job → 下载两 artifact 合并到 `publish/win-x64` → `jcc-gui --dsh-smoke` → `JoinCode-<v>-win-x64.zip` → 上传 `jcc-gui.exe` 与 zip | GitHub Release 发布流程 | ✅ | ✅ YAML 解析通过；真机 `--dsh-smoke` PASS（Debug 与本地 AOT 产物均 PASS）；实际 workflow 运行见 §5 |
| README「Install from a GitHub Release」/ manual「桌面客户端（GUI，可选）」 | 下载安装者 | ✅ | ✅ 文档门禁通过 |

## 3. 改动文件

```
native_gui/apps/NativeGui.Host/NativeGui.Host.csproj        AssemblyName=jcc-gui、ApplicationIcon、AvaloniaResource
native_gui/apps/NativeGui.Host/Assets/jcc.ico               新（16/32/48/64/128/256）
native_gui/apps/NativeGui.Host/Assets/jcc-256.png            新（窗口/托盘图标）
native_gui/apps/NativeGui.Host/core/GuiSingleInstance.cs    新
native_gui/apps/NativeGui.Host/core/Program.cs               单实例 + --version
native_gui/apps/NativeGui.Host/core/App.axaml.cs             ShutdownMode + 托盘挂接 + 唤起监听
native_gui/apps/NativeGui.Host/hosting/GuiTrayController.cs  新
native_gui/apps/NativeGui.Host/hosting/JccChatSession.cs     GUI 先 EnsureHub
native_gui/apps/NativeGui.Host/theming/GuiAppIcon.cs         新
native_gui/apps/NativeGui.Host/web_host/DshWebUiWindow.cs    图标 + 居中 + 最小尺寸
native_gui/apps/NativeGui.Host/webview/WebUiWindow.cs        图标 + 居中
native_gui/src/NativeGui.Core/properties/AssemblyInfo.cs     IVT 目标改名 jcc-gui
native_gui/tests/native_gui.host.tests/core/GuiSingleInstanceTests.cs  新（2 例）
modules/apps/engine/JoinCode.Engine.csproj                   InternalsVisibleTo jcc-gui
modules/apps/engine/app/builder/HubLaunchCoordinator.cs      从 CLI 迁入（原文件归档 .xxx/*.del）
modules/apps/cli/core/commands/core/HubLaunchCoordinator.cs  移出（归档）
.github/workflows/aot-publish.yml                            verify_exe 输入
.github/workflows/release.yml                                build_gui + 合并下载 + GUI 冒烟 + zip + 上传
build/publish.ps1                                            Step 2c + 缺件检查
README.md / docs/manual.md                                   下载即用 + GUI 说明
docs/README.md                                               计数同步（231 → 232）
non_deliverables_tools/architecture/baseline.json           重冻结（main #1176 新增跨域引用 472 → 473）
```

## 4. 验收记录（原样输出）

**构建 / 单测**

```
dotnet build native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj -c Debug --nologo -m
    0 个错误
已通过! - 失败: 0，通过: 70，已跳过: 0，总计: 70 - NativeGui.Host.Tests.dll (net10.0)（含 GuiSingleInstanceTests 2 例）
```

**本地 AOT 发布（GUI）**：`dotnet publish native_gui/apps/NativeGui.Host/NativeGui.Host.csproj -c Release -r win-x64 … -p:TrimMode=full -p:InvariantGlobalization=true` exit=0，产出 `jcc-gui.exe`（137MB）+ `WebView2Loader.dll` / `libSkiaSharp.dll` / `onnxruntime.dll` / `pdfium.dll` / `tree-sitter-*.dll` 等原生库 + `webui/`（证明「只发单个 exe 不自包含」，release 必须打包 zip）。**本地 AOT 发布（CLI）**：exit=0，输出 `Removed 34 native DLLs from publish dir (embedded in exe)`，`jcc.exe` 144MB 仍带 `onnxruntime.dll` / `onnxruntime_providers_shared.dll` / `libonigwrap.dll`（同样需要同目录文件，zip 整包一并覆盖）。AOT 产物真机：

```
jcc-gui.exe --version   → JoinCode v1.0.0.0 / 运行时: .NET 10.0.9   (exit=0)
jcc-gui.exe --dsh-smoke → [dsh-smoke] PASS                          (exit=0)
```

**TUI 双击直达（新控制台窗口，`tui_driver.py launch` 模拟资源管理器双击）**：截图 `.xxx/release-audit/tui-doubleclick-before.png` 显示 `▐▛███▜▌ jcc v1.0.0 / 当前模型未设置 / D:\project\w2` + 输入框；`tui_driver.py type "hello-doubleclick"` 后截图 `tui-doubleclick-typed.png` 输入框出现该文本（按键真实送达）。

**GUI 改前基线**（`gui-before-window.png`）：窗口 (0,0) 左上角、标题栏默认空白图标、托盘区无 JoinCode 图标、关闭窗口即退出。

**GUI 改后**：
- 启动：`gui-after-window.png`，窗口矩形 (232,50)-(1688,989)（居中）、标题栏蓝底 `>_` 图标、托盘区新增同款图标（`tray-3states.png` 中段）。
- 关闭到托盘：`PostMessage WM_CLOSE` → `visible=False`、进程存活；日志 `22:22:51.255 [tray] window hidden to tray`。
- 单实例唤起：再启动 `jcc-gui.exe` → 第二实例 rc=0（0.1s）；`visible=True`；日志 `22:22:53.114 [Main] duplicate instance → activate existing window`。
- 托盘菜单：右键托盘图标 → 截图 `gui-tray-rightclick-crop.png` 显示「显示主窗口 / 退出 JoinCode」；点「退出 JoinCode」→ 进程 rc=0，日志 `22:23:26.150 [tray] disposed` → `22:23:26.152 [Main] exit`。
- 干净环境（无 Hub）：仅 GUI 输出目录 + `jcchub.exe` 同目录（模拟 Release zip）→ 启动后自动拉起 `jcchub.exe`（tasklist 可见）→ 日志 `[JccChatSession] EngineSessionFactory.CreateGuiSessionAsync: 1464ms` → `[DSH-WEB] engine attached: transcripts ready` → `permission preset applied=auto`；截图 `gui-sim2-screen.png`。

**未验证路径及原因**：

- 真实干净机 + 真实 API Key 的完整对话（无可用凭据；本轮验证到 engine attach + Hub 自启）。
- Windows「首次托盘图标是否在可见区」由系统决定（本机截图可见；被收入 `^` 溢出区时用户可拖出，manual 已写明）。
- `release.yml` 已实际运行，结果见 §5。

## 5. 发布执行记录

- 合入：PR #1179 squash → main `927408f4e`（2026-12-27 23:17 +08）；w2 与 main 对齐后 `gh workflow run release.yml --ref main`（workflow_dispatch，tag 留空 → v1.0.0）。
- Workflow run [52128929370](https://github.com/liuqihonggit/JoinCode/actions/runs/52128929370)：conclusion=success（15:17:54Z → 15:34:38Z）。4 个 job 全 success：Preflight（tag=v1.0.0 与 version.props 吻合、tag commit 是 main 祖先）15:18:02Z→15:18:22Z；Build jcc/jcchub/jccperception（jcc-aot）15:18:24Z→15:33:43Z；Build jcc-gui（jccgui-aot）15:18:24Z→15:27:01Z；Publish GitHub Release 15:33:46Z→15:34:37Z（合并两路 payload → manifest.json → `jcc-gui.exe --dsh-smoke` PASS → zip → 创建 Release）。
- Release：<https://github.com/liuqihonggit/JoinCode/releases/tag/v1.0.0>（name `JoinCode 1.0.0`，draft=false，prerelease=false，published 2026-12-27T15:34:33Z，`releases/latest` 指向 v1.0.0，target `927408f4e`）。

| 资产 | 字节 | sha256（资产 digest） |
|---|---:|---|
| `jcc.exe` | 144346624 | `0b81ecbd26352627a033bd919caf14e9f4b8c8281bb90e7ea8f66decadab4b17` |
| `jcc-gui.exe` | 137830912 | `58c1bec526c1c6ab49e4697e651b0487698259b87880e0f8092e5aa1920ffb14` |
| `jcchub.exe` | 11481600 | `75142140444185d54280bf587025c44d148be2ac2b686eb86b94db424a590358` |
| `jccperception.exe` | 6954496 | `c3b4b98225ad693629f3192b6be78683d09ac131630659ecaa89b3de6e6abd96` |
| `manifest.json` | 422 | `0807714e0bf806fc7d647d5b0f896888cc920f1fc1c9d249cf224b7bc7d480de` |
| `JoinCode-1.0.0-win-x64.zip` | 142724681 | `dfa1c2bf28561762b284dd43542d12981654a246036780f640826fe1a533a84e` |

- 发布后独立回读（下载正式资产）：zip 实算 sha256 = `dfa1c2bf28561762b284dd43542d12981654a246036780f640826fe1a533a84e`（与 digest 一致）；60 个条目含 4 个 exe、`webui/`、`runtime/` 与 WebView2 / Skia / HarfBuzz / onnxruntime / pdfium / tree-sitter 原生库；解压后 `jcc.exe --version` 与 `jcc-gui.exe --version` 均输出 `JoinCode v1.0.0.0` / `运行时: .NET 10.0.16`（rc=0），`jcc-gui.exe --dsh-smoke` 输出 `[dsh-smoke] PASS`（rc=0）。
- `manifest.json` 回读：latestVersion=1.0.0、channel=stable、sha256=`0b81ecbd26352627a033bd919caf14e9f4b8c8281bb90e7ea8f66decadab4b17`（= jcc.exe 资产 digest）、sizeBytes=144346624（= jcc.exe 字节数）。

<!-- 🤖 Auto Decision: GUI 单实例用命名事件首建权而不是锁文件/Mutex / 原因: JCC4008 禁 Mutex、JCC9006 禁 FileShare.None，命名事件句柄随进程退出自动销毁无残留 / 替代方案: 文件锁（被分析器禁止）；验证: GuiSingleInstanceTests 2 例 + 二启真机 0.1s 唤起已隐藏窗口 -->
<!-- 🤖 Auto Decision: HubLaunchCoordinator 从 CLI 项目迁入 engine 而不是在 GUI 复制一份 / 原因: 查找 jcchub、稳定副本物化、健康探测约 400 行，复制会双源漂移 / 替代方案: GUI 新进程跑 CLI exe 拉 Hub（错误处理另写且多一层进程）；验证: 干净数据目录真机自动拉起 jcchub + engine attached -->
<!-- 🤖 Auto Decision: AssemblyName 由 NativeGui.Host 改 jcc-gui / 原因: 发布资产与双入口命名一致（jcc / jcc-gui）且 --version 同口径 / 替代方案: 发布时改名拷贝（exe 内部名与日志仍是 NativeGui.Host）；验证: 全仓构建 240 项目、Host.Tests 70/70、Core.Tests 438、AOT publish --version -->
<!-- 🤖 Auto Decision: Release 另发整套 JoinCode-<version>-win-x64.zip / 原因: AOT 产物仍带 onnxruntime、Skia、tree-sitter 等原生库，单发 exe 在干净机不自包含 / 替代方案: 逐个资产全上传（文件多且漏一个就残）；验证: 本地 AOT publish 目录实查（GUI 137MB exe + 原生库） -->
<!-- 🤖 Auto Decision: 重冻结 architecture/baseline.json 而不是手改 JSON 或加 allowlist / 原因: main 上 #1176 的 NativeTui.Host → NativeTui.Highlighting 引用合法且已合入，PR 门禁 JCC12002 472→473 变红；按 README 用 -Mode Baseline 重冻结，域对无新增，仅 apiProjects 多 NativeTui.Highlighting 与计数 +1 / 替代方案: 手改 JSON（README 禁止）；allowlist 只作临时例外 / 验证: ArchitectureGate -Mode Validate PASS，快照差异仅 1 条 apiProject 与计数 +1；另将本任务 TASK374→TASK375，避开 main #1178 已占用的 TASK374 编号 -->

