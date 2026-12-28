# TASK381 通用用户配置中心 TUI/GUI 共享交互流程落地

- 状态：已完成（2026-12-29）
- 日期：2026-12-29

## 背景

供应商人性化改造（TASK377 / ADR 0255）之后，对照「用户必改 / TUI+GUI / 共享模块 / 多步交互 / 可直接改文件」五项条件盘点，发现用户主配置 `~/.jcc/settings.yml` 存在同源分叉：TUI `/config` 与 `config_*` 工具经 `ConfigKeyRegistry` + `ConfigurationService` 读写 `settings.yml`，而 GUI 设置页 `settings/*` 写 `dsh-settings.yml`、其「打开配置文件」也打开 `dsh-settings.yml`。用户无法在 GUI 里编辑 16 个公开键，且两端手改路径互相矛盾。

本次按 ADR 0262 落地：L1 `Guard.Configuration` 共享目录 + TUI `/config guide` 多步交互 + GUI `config/*` RPC 与注入面板 + 两级开关；规范见 [ADR 0262](../../adr/architecture/0262-unified-user-config-center-shared-catalog.md)。

## 实现落点

| 基建实现 | 消费点 | 已实现 | 已验收 |
| --- | --- | --- | --- |
| `UserConfigCatalog`（`Guard.Configuration/core/user_config/`）：消费 `ConfigKeyRegistry.PublicKeys` + `IConfigurationService`，LINQ 链式产出公开键目录，`SetAsync`/`RemoveAsync` 统一校验并继承写后重读自证（ADR 0256），`DescribeLocation` 与 `/config where` 同口径 | TUI `/config guide`、GUI `config/*` | 已实现 | `Guard.Config.Tests --filter UserConfigCatalogTests` 5/5；TUI/GUI 真机同目录写后重读见下 |
| 开关 `UnifiedConfigCenter`（总）+ `UnifiedConfigCenterOpenDocument`（子）登记 `flags.yaml` / `JccFeatureFlag` / `JccFeatureFlags` / `env_catalog.yaml` | TUI `/config guide`、GUI 注入与路由 | 已实现 | `Verify-FeatureFlagCatalog.py`（85 开关）、`Verify-EnvCatalog.py`（187 项）、`ConfigCommandTest` 56/56、三态真机二值对比见下 |
| TUI `/config guide` 多步交互（列键 → 展示说明/选项/当前值/文件字段路径 → 输入或移除 → 共享目录写入 → 落盘回显与手改路径），非交互宿主回退 `/config list` | `ConfigCommand.cs` | 已实现 | ConPTY 真机 `jcc.exe` 关→开二值；`ConfigCommandTest` 56/56 |
| GUI `config/catalog\|set\|remove\|openDocument` RPC + `DshConfigCenterUi` 注入面板（按类型渲染选框/开关/文本、逐项保存/恢复默认、展示 `settings.yml` 绝对路径与打开按钮；加载即创建按钮并避让供应商按钮） | `DshConfigRpcHandlers`、`DshWebHost.Static`、`DshJsonContext` | 已实现 | `DshConfigCenterTests` 6/6；WebHost 三态探针；`jcc-gui.exe --dsh-smoke`；真实桌面窗口点击保存与二态截图 |

## 验收记录

### 1. 编译与单测（真实输出）

- `dotnet build modules/apps/cli/JoinCode.csproj --no-restore -v quiet` → `0 个警告 / 0 个错误`
- `dotnet build native_gui/apps/NativeGui.Host/NativeGui.Host.csproj --no-restore -v quiet` → `0 个警告 / 0 个错误`
- `dotnet build modules/guard/guard_configuration/Guard.Configuration.csproj --no-restore -v quiet` → `0 个警告 / 0 个错误`
- 过滤单测：`UserConfigCatalogTests` 5/5、`ConfigCommandTest` 56/56、`DshConfigCenterTests` 6/6、`jcc-gui.exe --dsh-smoke` → `[dsh-smoke] PASS`（`injection=True`）。
- 全量测试套件（真实输出）：

| 测试工程 | 结果 |
| --- | --- |
| `modules/guard/guard_config_tests/Guard.Config.Tests.csproj` | `失败: 0，通过: 1572，已跳过: 0，总计: 1572` |
| `native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj` | `失败: 0，通过: 454，已跳过: 0，总计: 454` |
| `native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj` | `失败: 0，通过: 74，已跳过: 0，总计: 74` |
| `native_tui/tests/NativeTui.Host.Tests/NativeTui.Host.Tests.csproj` | `失败: 0，通过: 198，已跳过: 0，总计: 198` |
| `native_tui/tests/NativeTui.Tests/NativeTui.Tests.csproj` | `失败: 0，通过: 3509，已跳过: 0，总计: 3509` |
| `modules/composition/composition_tests/Composition.Tests.csproj` | `失败: 1，通过: 1806，已跳过: 0，总计: 1807`（唯一失败见下） |

- 全量测试补齐的两处断言与一处生成物：`HelpFlagCommandTests` 的 `/config` 期望用法更新为含 `guide`（并同步 `/config --help` 的子命令与示例文案）；`SlashCommandSourceTests` 的 TUI 生成目录期望值补 `guide`（7 值）；`ConfigAction` 枚举补 `Guide` 并用 `ConfigActionEnumConstants.Guide` 声明，重新生成 `modules/tools/cli_nodes/groups/slash/help.txt` 与 `docs/reference/slash-commands.md`（`Verify-SlashCommandPolicies.py` 通过：97 命令 / 101 参数）。
- 唯一失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 属**既有环境依赖**，与本次改动无关：该用例经 `HubCredentialProbe` 请求本机 `http://localhost:3457/config/default`，本机正在运行的 `jcchub` 返回 `loggedIn=False` 且 `credentialHint=凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY）…`，覆盖了脚本期望的「由本机 Hub 管理」。本次提交未改动 Status/Hub 相关文件。

### 2. TUI 真机二值验收（ConPTY，120×40）

证据目录：`.xxx/config_center_probe/tui_off/`、`.xxx/config_center_probe/tui_on/`。

**关态** `JCC_UNIFIED_CONFIG_CENTER=false` + `/config guide`（`tui_off/01-off.txt` 原样）：

```text
> /config guide

● 通用配置引导已关闭（开关 JCC_UNIFIED_CONFIG_CENTER=false）；请使用 /config list、/config get、/config set。
```

**开态**（默认）+ `/config guide` → `16` → `2`（`tui_on/03-saved.txt` 原样节选）：

```text
● 通用配置引导（逐项配置，回车取消）
  ...
    16. theme = (未设置)  — UI 颜色主题
    配置文件: D:/project/w1/.xxx/config_center_probe/tui_on/appdata\settings.yml（也可直接编辑）

    theme: UI 颜色主题
    当前值: (未设置)
    文件: D:/project/w1/.xxx/config_center_probe/tui_on/appdata\settings.yml
    字段: current.theme
    可选值: dark / light / auto / dark-daltonized / light-daltonized / dark-ansi / light-ansi
      1. dark
      2. light
      ...
  已设置: theme = light
    手改位置: D:/project/w1/.xxx/config_center_probe/tui_on/appdata\settings.yml 的 current.theme
    继续运行 /config guide 配置下一项
```

落盘核对：`.xxx/config_center_probe/tui_on/appdata/settings.yml` 出现 `theme: light`。边界路径：回车取消（空输入）/非交互宿主 `Prompt is null` 回退 `/config list` 由 `ConfigCommandTest` 覆盖；父关子开仍禁用由 `Execute_Guide_ParentOffChildOn_StillDisabled` 覆盖。

### 3. GUI WebHost 三态真机探针（真实 HTTP）

命令：`artifacts/bin/GuiProbe/Debug/net10.0/NativeGui.Core.Tests.exe <appdata-root> [on|off|childoff]`；关键原样输出：

```text
=== OFF === (JCC_UNIFIED_CONFIG_CENTER=false)
[config-probe] index.html contains config/ui.js: False
[config-probe] GET api/config/ui.js status=404 len=0
[config-probe] POST api/config/catalog → "code":"config/disabled"
[config-probe] settings.yml exists=False themeLine=(none)

=== CHILDOFF === (JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT=false)
[config-probe] index.html contains config/ui.js: True
[config-probe] POST api/config/catalog → "openDocumentEnabled":false（16 项）
[config-probe] POST api/config/set(theme=LIGHT) → "ok":true,"value":"已设置: theme = light"
[config-probe] settings.yml exists=True themeLine=  theme: light
[config-probe] POST api/config/set(theme=ultra) → "code":"config/rejected"
[config-probe] POST api/config/remove(theme) → "ok":true,"value":"已恢复默认: theme"
[config-probe] after remove themeLine=
[config-probe] POST api/config/openDocument → "code":"config/open-disabled"

=== ON === (默认)
[config-probe] index.html contains config/ui.js: True
[config-probe] GET api/config/ui.js status=200 len=8867
[config-probe] POST api/config/catalog → "enabled":true,"openDocumentEnabled":true（16 项）
[config-probe] POST api/config/set(theme=LIGHT) → "ok":true,"value":"已设置: theme = light"
[config-probe] settings.yml exists=True themeLine=  theme: light
[config-probe] POST api/config/set(theme=ultra) → "code":"config/rejected"
[config-probe] POST api/config/remove(theme) → "ok":true,"value":"已恢复默认: theme"
[config-probe] after remove themeLine=
```

### 4. 桌面客户端真实窗口点击验收（截图 `.xxx/config_center_probe/desktop-05..12.png`）

- **总开关开**：右下角「配置」与「供应商 · 1/7 已配置」并排无重叠；点击「配置」弹出「常用配置（settings.yml）」，展示路径 `D:\project\w1\.xxx\config_center_probe\desktop\settings.yml（字段路径与 /config where 一致）` 与「打开配置文件」按钮；下拉选择 `theme=light` 并点「保存」→ 状态栏 `已设置: theme = light`，字段行 `当前: light`，`settings.yml` 第 50 行落盘 `theme: light`（`desktop-06.png` → `desktop-10.png`）。
- **子开关关**（`JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT=false`）：「配置」按钮与面板正常，标题栏只剩「刷新」「关闭」，「打开配置文件」按钮隐藏（`desktop-11.png`）。
- **总开关关**（`JCC_UNIFIED_CONFIG_CENTER=false`）：右下角仅剩供应商按钮，`GET /api/config/ui.js` 返回 404，index.html 中 `config/ui.js` 计数 0（`desktop-12.png`）。

真机验收中实际发现并修复的问题：注入脚本原先只在点击后才 `ensureUi()`，页面加载后不创建「配置」按钮，且 `right:124px` 与供应商按钮重叠；改为加载即 `refresh()` 引导并把按钮移到 `right:190px`，已加单测断言防回归（`DshConfigCenterTests.Injection_Should_BeIdempotentAndBootstrapToggleOnLoad`）。

### 5. 未验证路径及原因

- `config/openDocument` 在总开关开态未于真机点击：会调用系统默认程序打开外部编辑器，属外部副作用；关态与子开关关态的拒绝分支已真机验证，开态成功分支由 `DshConfigRpcHandlers.OpenDocument` 单测与代码路径覆盖。
- 32 项非公开配置键、GUI 既有 `dsh-settings.yml` 设置页、供应商 `vendors.yml`：按 ADR 0262 边界保持不变，不在本次变更范围。

### 6. 门禁复核

`Verify-DocMetadata.py --check-index`、`Verify-AdrNumbering.py`、`Verify-TaskNumbering.py`、`Verify-FeatureFlagCatalog.py`、`Verify-EnvCatalog.py`、`Gen-UserReferenceDocs.py --check`、`Sync-OrgReferenceDocs.py --check`、`Verify-GuiHostConfigIo.py` 均通过；生成物汇总 `97 命令 / 35 CLI 参数 / 187 环境变量`。
