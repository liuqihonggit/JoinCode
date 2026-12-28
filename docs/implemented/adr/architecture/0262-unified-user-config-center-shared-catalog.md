# 0262. 通用用户配置中心（TUI/GUI 共享目录与交互引导）

> 根因：用户主配置 `~/.jcc/settings.yml` 的公开键只有 TUI `/config` 与 `config_*` 工具经 `ConfigKeyRegistry` 读写；GUI 设置页走 `DshSettingsStore` 写 `~/.jcc/dsh-settings.yml`，其「打开配置文件」也打开 `dsh-settings.yml`，与 `/config where` 指向的 `settings.yml` 分叉。同一个「用户配置」概念在两端指到不同文件，用户按 GUI 提示改完重启仍是旧值；且两端各自维护校验、选项与手改路径文案，规则易漂移。
> 触发条件：涉及 `~/.jcc/settings.yml` 中 `ConfigKeyRegistry.PublicKeys` 的读、写、移除、路径提示与 GUI 展示/编辑；TUI `/config`、GUI `config/*` 与注入式配置中心面板适用。GUI 自有 `dsh-settings.yml` 前端命名空间、`llm-deepseek` 供应商扩展命名空间、自定义供应商 `vendors.yml` 与凭据 `auth.yml` 不因本决策改变（分别见 ADR 0143、ADR 0197、ADR 0255）。
> 有效期：2027-12-29（到期复审；条件变化即重估）

- 状态：accepted（2026-12-29）
- 关联：[ADR 0176](../state_machine_serialization/0176-guard-config-yaml-migration.md) · [ADR 0241](0241-jcca-project-style-regulation.md) · [ADR 0255](0255-custom-vendor-profile-and-shared-store.md) · [ADR 0256](0256-config-write-readback-self-proof.md) · [DSG070](../../design/DSG070-用户配置收敛清单-配置面总表与合并建议.md) · [TASK381](../../task/TASK381-通用用户配置中心TUI与GUI共享交互流程落地.md)

## 1. 决策

### D1 共享 L1 目录：元数据唯一真相 + 写入口唯一真相

新增 `UserConfigCatalog`（`modules/guard/guard_configuration/core/user_config/UserConfigCatalog.cs`，L1 `Guard.Configuration`），把两端配置读写收敛到一处：

| 职责 | 来源 | 说明 |
|---|---|---|
| 元数据（键、类型、描述、选项、文件内路径） | L0 `ConfigKeyRegistry.PublicKeys` | 唯一清单；不另写一份 GUI 键表 |
| 读写与校验 | `IConfigurationService`（`ConfigurationService`） | 统一写 `settings.yml` 并自带写后重读自证（ADR 0256）；布尔/选项校验集中实现 |
| 手改位置 | `AppDataPaths.SettingsFilePath` + `ConfigKeyRegistry.PathOf` | `/config where` 与 GUI「配置文件位置」同口径，`{profile}` 按当前供应商展开 |

`DescribeAsync` 以 LINQ 链式产出 `UserConfigEntry`（`key / type / description / options / currentValue / filePath / fieldPath`），仅公开档；`SetAsync` / `RemoveAsync` 返回面向用户的失败说明，调用方不拼二次报错。

### D2 TUI 多步交互：`/config guide`

`/config guide` 使用 `ChatCommandContext.Prompt` 逐项引导：展示公开键清单 → 选中键后打印说明、可选值、当前值、真实文件与字段路径 → 输入新值（或移除指令）→ 调共享目录写入 → 输出落盘结果与手改位置；空输入或取消即退出，不写盘。非交互宿主（无 `Prompt`）回退为 `/config list` 提示，不阻塞脚本调用。

### D3 GUI 配置中心：RPC + 注入面板

新增 `config/catalog`、`config/set`、`config/remove`、`config/openDocument` 四个 RPC（错误码 `config/disabled` / `config/rejected` / `config/not-found` / `config/open-disabled`），全部委托 `UserConfigCatalog`；`DshConfigCenterUi` 以独立脚本注入 DSH `index.html`（沿用 `DshLoginGuideUi` 注入模式，不改第三方前端构建产物），按类型渲染下拉选框/布尔开关/文本输入，逐项保存或恢复默认，展示 `settings.yml` 绝对路径与「打开配置文件」按钮。

### D4 开关与二值验收

| key | env | 默认 | 父开关 | 行为 |
|---|---|---|---|---|
| `UnifiedConfigCenter` | `JCC_UNIFIED_CONFIG_CENTER` | true | — | 总开关。关闭：TUI `/config guide` 输出关闭说明并回退原 `/config` 用法；GUI 不注入 `config/ui.js`，`GET /api/config/ui.js` 返回 404，四个 `config/*` 返回 `config/disabled` |
| `UnifiedConfigCenterOpenDocument` | `JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT` | true | `UnifiedConfigCenter` | 子开关。关闭：catalog 返回 `openDocumentEnabled=false`，GUI 隐藏「打开配置文件」按钮，`config/openDocument` 返回 `config/open-disabled`；其余读写不受影响 |

父关时子开关不得生效；验收按 ADR 0243 D2 对 TUI 与 GUI 各做「关 → 开」同输入真机对比，子开关单独做二值对比。

### D5 与既有 GUI 设置页的边界

`dsh-settings.yml` 仍是 DSH 前端命名空间存档，`settings/mutate` 的 `llm-deepseek` 分支仍写 `providers_llm/<vendor>/config.yml`；本决策不删除它们，只新增专管 `settings.yml` 公开键的 `config/*` 面，使用户从 GUI 也能直达主配置、并看到与 `/config where` 一致的真实手改路径。

## 2. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 让 GUI `settings/describe\|mutate` 直接改 `settings.yml` | 前端 `settings/*` 契约基于命名空间 + `expectedRevision` 乐观并发，且 `dsh-settings.yml` 存前端确认状态；混写会破坏现有 revision 语义与第三方前端假设 |
| 在 GUI Core 再写一份公开键清单与校验 | 与 `ConfigKeyRegistry` 漂移（DSG070 已因此修过一次双存储源）；共享 L1 目录后 TUI/GUI/工具只维护一套规则 |
| 把 `dsh-settings.yml` 删掉、全部迁到 `settings.yml` | 涉及第三方 DSH 前端命名空间与既有用户存档迁移，超出本批范围；先用共享目录暴露真实主配置路径止血 |
| 只补文档说明「GUI 打开的是 dsh-settings.yml」 | 用户仍无法在 GUI 里编辑 16 个公开键，且「打开配置文件」与 `/config where` 分叉依旧 |

## 3. 后果

- 正面：TUI `/config guide`、`/config` 与 GUI `config/*` 共用 `ConfigKeyRegistry` + `ConfigurationService`，选项/校验/手改路径/写后重读一次实现；GUI 首次具备直达 `settings.yml` 多步编辑与打开真实主配置文件的入口；两级开关可回退。
- 负面：GUI 设置中心与既有 `settings/*` 页面并存一段时间，需文案指明各自管理的文件；每次写入多一次文件重读（低频、KB 级）。
- 中性：`dsh-settings.yml`、`providers_llm/` 与 `vendors.yml` 的格式和优先级不变；`/config set`、`config_*` 工具原有行为不变。
