# TASK276 真实用户走查第三十六批 — 插件禁用真实生效与状态可见

- 起点：`w2 = afbd93843`（#1049 合并后，= origin/main）；rebase 到 `edbfe547d`（#1050 任务号修正）。
- 编号说明：主干 #1049 新增的迁移台账与已合并的第三十五批台账同占 TASK274；主干 #1050 已将迁移台账顺延为 TASK275（同步标题、`docs/README.md` 与 ADR 0213 §14 引用）。本批随取 TASK276，rebase 后编号唯一，本批未再改动其他台账编号。
- 方式：全新数据目录（`JCC_APP_DATA_FOLDER` 指向空目录 `.xxx/ux36/data1`、`data2`）真机复验第三十五批记下的 P2 残余：`/plugin disable` 写进配置但启动加载链从不消费，重启后插件照常加载。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 问题与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `/plugin disable McpInit` → 新进程 `/plugin list` | 回执「已禁用插件: McpInit（重启后生效）」，重启后仍列 `McpInit (工作流) — 已加载`；全仓检索确认 `plugins.disabledPlugins` 只有 `PluginCommand` 读写，`McpInitModule.PlanPluginLoads` 从未消费；清单只有 id（`mcp-init`），而配置按展示名 `McpInit` 持久化 | P2 功能性缺陷，修 |
| 2 | 禁用后重启再 `/plugin enable McpInit` | 被禁用插件重启后不在 `LoadedWorkflowPluginNames`，原「未加载」守卫会把合法恢复路径拒掉 | P2 与 #1 同根因，修 |
| 3 | `/plugin list` | 禁用后重启插件直接从列表消失，用户无法区分「已禁用」与「配置丢了」 | P3 状态不可见，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 插件清单缺少与运行时 `plugin.Name` 一致的展示名，启动过滤没有可靠匹配键 | `PluginManifest` 支持可选 `name:`（缺省回退 id），`PluginEntry` 增加 `Name`；`resources/composition/plugins.yaml` 与 `test/mock/mock_server.e2e.tests/e2e.plugins.yaml` 为六条插件补 `name:`（Telemetry/AgentRoles/LlmProviders/McpInit/Dream/CSharpLanguage） | 真机跨进程验证（见 §3） |
| `McpInitModule` 启动规划未消费 `plugins.disabledPlugins` | `ConfigureAsync` 读取配置并传入 `PlanPluginLoads`，命中禁用展示名（忽略大小写）跳过加载并写 `[CAPS-PLUGIN] <id>=disabled` 诊断；配置缺失/损坏/读取异常保守按全部启用（fail-open）并 Diag 留痕；新增引擎侧源码生成 `PluginSettingsJsonContext`（AOT 安全） | 真机 `JCC_DEBUGLOG=1` 证据 |
| `/plugin enable|disable` 的已知判定只看已加载集合，禁用后无法恢复 | 抽取 `ReadDisabledPluginsAsync`，已知 = 已加载 ∪ 已禁用；`/plugin enable` 可移除禁用项并提示重启生效，`/plugin disable` 对已禁用未加载项幂等提示「已被禁用」且不重复写配置，移除时忽略大小写 | `PluginCommandTest` 新增 2 条（未加载禁用项 enable/disable） |
| `/plugin list` 只列已加载项 | 读取禁用集合：已加载且待禁用的条目标注「已加载（已禁用，重启后生效）」，已禁用但未加载的条目补列为「(插件) — 已禁用（重启后生效）」 | `PluginCommandTest` 新增 2 条（禁用项展示、已加载待禁用标注） |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `PluginManifest` `name:` 展示名解析与 YAML 清单补齐 | 内嵌/E2E 插件清单 | 是 | 是：六插件展示名与运行时一致；真机 `/plugin list` 仍列原本六项 |
| `McpInitModule.LoadDisabledPluginsAsync` + `PlanPluginLoads` 过滤 | 引擎启动插件加载链 | 是 | 是：`.xxx/ux36/data1` 禁用 McpInit 后新进程 `JCC_DEBUGLOG=1` 输出 `[CAPS-PLUGIN] disabled=McpInit`、`[CAPS-PLUGIN] mcp-init=disabled name=McpInit`，其余插件正常加载；`/plugin list` 不再把 McpInit 列为已加载 |
| `PluginCommand` 禁用项恢复与幂等 | `/plugin enable|disable` | 是 | 是：`.xxx/ux36/data2` 空目录真机序列：`/plugin disable McpInit` → 「已禁用插件: McpInit（重启后生效）」；新进程 `/plugin list` → `McpInit (插件) — 已禁用（重启后生效）`；新进程 `/plugin enable McpInit` → 「已启用插件: McpInit（重启后生效）」；再新进程 `/plugin list` → `McpInit (工作流) — 已加载` |
| `/plugin list` 禁用状态展示 | `/plugin list` | 是 | 是：禁用后 `McpInit (插件) — 已禁用（重启后生效）`；恢复后回到 `McpInit (工作流) — 已加载`；已加载待禁用标注由单测覆盖 |
| 重号修复（TASK274 重复） | `docs/implemented/task`、`docs/README.md`、ADR 0213 §14 | 主干 #1050 已修（本批 rebase 后无编号文件改动） | 是：`Verify-TaskNumbering.py` 通过，本批 TASK276 唯一 |

## 4. 统一验证

- 真机证据：`.xxx/ux36/logs/v1-baseline.txt`、`v2-disable.txt`、`v3-list-after-disable.txt`、`v4-enable.txt`、`v5-list-after-enable.txt`；调试日志 `.xxx/ux36/logs/after-disable-debug.txt`（`data1`）。
- 定向测试：`PluginCommandTest` **27/27** 通过（含新增 4 条）。
- 编译：`JoinCode.csproj` 0 警告 0 错误；全仓编译与其余门禁见 PR CI。

## 5. 残余

1. `/plugin install` 写入的 `plugins.autoLoadExternalPlugins` 同样没有启动消费点，外部插件重启不会自动加载（与本次修复的 workflow 插件禁用链路不同层，需专项处理）。
2. 外部插件 `/plugin disable` 目前只影响重启后的自动加载语义（而自动加载尚未接线），待上条接线时一并消费禁用集合。
3. `/worktree create` 在 git 不可用时的前置 `fail:` 日志噪音；Hub 模式下 `--vendor`/`-m` 是否改硬失败、Auto 模式是否放行 `delete_path` 真删除 — 需产品拍板（前批遗留）。