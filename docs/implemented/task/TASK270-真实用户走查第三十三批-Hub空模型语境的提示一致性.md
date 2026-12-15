# TASK270 真实用户走查第三十三批 — Hub 空模型语境的提示一致性

- 起点：`w2 = 6d4f8e3ab`（#1042 合并后）；rebase 到 `ad45888ce`（#1043）后继续。
- 编号说明：开工时 `Verify-TaskNumbering.py` 报 TASK267 重号（#1041 的第三十二批与 #1042 的台账收口撞号），本批曾把 #1042 台账改名 TASK268、本批取 TASK269；rebase 到 `ad45888ce` 后主干 #1043 已自行完成 TASK268 改名并占用 TASK269（编译期默认参数阈值迁移第二批）→ 本批台账改为 TASK270，TASK268 改名与 README 行采用主干版。
- 方式：全新数据目录（`JCC_APP_DATA_FOLDER` 指向空目录）默认走 Hub 托管，依次输入 `/model`、`/model gpt-4o`、`/model default`、`/status`、`/context`、`/vendor`、`/vendor openai`、`/reset-config settings` 等，观察屏幕上给出的「下一步」在当前语境下是否真的做得到。规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。
- 上一批（#1041）解决的是终端日志堆栈与 `/worktree` 空态；本批聚焦「Hub 没有下发模型时，各面板还在叫用户去选一个不存在的模型」。

## 1. 候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | 空配置 `/model` | 前一行刚说「Hub 没有下发可用模型 — 运行 /doctor…」，尾部又印「提示: 用 /model <model-id> 选择模型，或 /model default 恢复默认」 | P2 自相矛盾，修 |
| 2 | 空配置 `/model gpt-4o` | 「未知模型: gpt-4o（输入 /model 查看 hub 可用模型）」— 去看还是空列表 | P2 指向空列表，修 |
| 3 | 空配置 `/model default` | 「供应商 hub 没有默认模型 — 无法解析默认模型，请显式指定模型 id（/model <id>）」— 没有任何 id 可选 | P2 指向死路，修 |
| 4 | 空配置 `/status` | 「当前模型: 未设置（用 /model <model-id> 选择）」 | P2 与 #1 同源，修 |
| 5 | 空配置 `/context` | 「模型: 未设置（用 /model <model-id> 选择；窗口按默认 128k 估算）」；另 provider 回退用 `??`，空串 vendor 不会落到环境变量/默认 openai | P2 与 #1 同源，修；provider 回退对齐 /status、/model |
| 6 | 空配置 `/vendor` | 列出 9 个供应商，整页没有任何「← 当前」标记（默认供应商是 hub，不在 VendorKind 枚举里） | P2 看不出当前是谁，补一行「当前供应商: hub — Hub 托管」 |
| 7 | 空配置 `/vendor openai`（无 OPENAI_API_KEY） | 已切到 openai 并打印「已切换供应商: hub → openai」，随后却提示「下一轮请求会因认证失败报错；请先配置再切换」 | P2 顺序说反，改为「已切换，但…请配置后重试，或切回有凭据的供应商」 |
| 8 | `/reset-config settings`（非交互） | 取消提示「非交互场景需显式确认: /reset-config all --yes」— 照抄会把 settings 重置变成全量重置 | P2 示例范围写死 all，改为按实际 scope |
| 9 | `jcc -p "/help"` 长用法行 | 独占一行并截断为 `…`，描述另起缩进行 | 既有设计（`contentLimit` 按终端宽），保留 |
| 10 | `/config set nosuch 1` | 先「注意…写入可能失败」再「设置失败: nosuch（该键不在已知配置项清单…）」 | P3 两条重复但后者已含原因，未动（记残余） |
| 11 | `/doctor params abstractions 999` | 超范围页码静默回退到末页（13/13） | P3 未动（记残余） |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 各命令各自拼「未设置/空目录」提示，且不知道当前供应商是否 Hub 托管 | 新增 `ModelAvailabilityHint`（`IsHubManaged` / `ResolveProvider` / `EmptyCatalogGuide` / `UnsetModelSuffix`）：空目录且 Hub 托管时统一指向 `/doctor`；`modelCount == null`（目录未装配）保守保留原选择提示 | 见下方各消费点 |
| `/model` 非交互列表无条件下印「用 /model <model-id> 选择」 | `!hasCurrentModel && models.Length > 0` 才印 | `ModelCommandTest.Execute_NoArgs_HubModeEmptyModels_PointsToDoctorNotVendor` 增断言 |
| `/model default` 空目录仍叫用户「显式指定模型 id」 | 目录为 0 条时原因改「没有可用模型」并输出空目录引导，不再提 `/model <id>` | `Execute_Default_HubModeEmptyModels_PointsToDoctorNotModelId` |
| `/model <未知 id>` 空目录仍叫用户「输入 /model 查看」 | 抽 `WriteUnknownModelHint`：空目录时「当前没有可用模型」+ 空目录引导（同时满足 if 嵌套 ≤2 层 JCC1009） | `Execute_UnknownModel_HubModeEmptyModels_PointsToDoctorNotModelList` |
| `/status` 未设置提示写死「用 /model <model-id> 选择」 | `DescribeModel(model, provider, modelCount)` 走 `UnsetModelSuffix`；`modelCount` 只把明确空数组当 0 | `StatusCommandTest.Execute_WithoutModel_HubEmptyCatalog_PointsToDoctor`；原有用例补非空目录桩 |
| `/context` 同源 + provider 空串回退缺陷 | provider 改 `ModelAvailabilityHint.ResolveProvider`（空串/空白继续回落环境变量/默认 openai），modelLabel 走 `UnsetModelSuffix` | `ContextCommandTest.Execute_WithoutModel_HubEmptyCatalog_PointsToDoctor` |
| `/vendor` 列表在 hub/未设置时无当前标记 | 遍历时记录是否已标记；没有任何「← 当前」时补一行「当前供应商: {x} — Hub 托管（…）/ 未设置」 | `VendorCommandTest.Execute_NoArgs_HubManaged_ShowsCurrentProviderLine` |
| 切换已写回却提示「请先配置再切换」 | `ApplyApiKey` 两条 note 改「已切换，但下一轮请求会因认证失败报错 — 请配置…后重试，或切回有凭据的供应商」 | `ProviderSwitchServiceTests.SwitchTo_WhenTargetApiKeyMissing_Should_NoteItInsteadOfReusingOldKey` 增断言 |
| `/reset-config` 取消提示示例硬编码 `all --yes` | 改为 `/reset-config {scope} --yes` | `ResetConfigCommandTest.Execute_NoConfirmChannel_SuggestsSameScopeWithYes` |
| TASK267 撞号 | 主干 #1043 已把 #1042 台账改名 `TASK268-…` 并同步标题、`docs/README.md`、ADR 0213 §11；本批 rebase 时采用主干版，本批台账改 TASK270 | `Verify-TaskNumbering.py` `[OK]` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `ModelAvailabilityHint` | `/model`、`/model default`、`/model <id>`、`/status`、`/context` | 是 | 真机（data3，Hub 空目录）：`/model` 尾部不再出现选择提示；`/model gpt-4o` → 「未知模型: gpt-4o（hub 当前没有可用模型）」+ `/doctor`；`/model default` → 「供应商 hub 没有可用模型 — 无法解析默认模型」+ `/doctor`；`/status` → 「未设置（Hub 没有下发可用模型，运行 /doctor 查看）」；`/context` → 同口径 |
| `/vendor` 列表当前行 | `/vendor`（`list`/`ls`） | 是 | 真机：末尾出现「当前供应商: hub — Hub 托管（供应商与模型由 Hub 下发；/vendor <名称> 会脱离托管改为直连）」 |
| 切换无 Key 文案 | `/vendor <供应商>` | 是 | 真机（data4）：「未找到供应商 openai 的 API Key（环境变量 OPENAI_API_KEY 为空）：已切换，但下一轮请求会因认证失败报错 — 请配置该环境变量后重试，或切回有凭据的供应商。」 |
| `/reset-config` 确认示例 | `/reset-config <scope>` 非交互 | 是 | 真机：「…需显式确认: /reset-config settings --yes」 |
| 台账编号 TASK270（主干已含 TASK268 / TASK269） | `docs/implemented/task` | 是 | `Verify-TaskNumbering.py` `[OK]`（TASK152+ 唯一） |

## 4. 统一验证

- 真机证据：`.xxx/ux33/logs/`（改前 `model.txt`、`model_gpt-4o.txt`、`b_context.txt`、`status.txt`、`vendor.txt`、`vendor_openai.txt`、`d_reset-config_settings.txt`；改后 `after_model.txt`、`after_model_gpt-4o.txt`、`after_model_default.txt`、`after_status.txt`、`after_context.txt`、`after_vendor.txt`、`after_vendor_openai.txt`、`after_reset-config_settings.txt`）。
- 定向测试：`ModelCommandTest|StatusCommandTest|ContextCommandTest|VendorCommandTest|ResetConfigCommandTest` **85/85**；`ProviderSwitchServiceTests` **22/22**。
- 分域编译：`JoinCode.csproj`、`Composition.Tests.csproj` 0 警告 0 错误；全仓编译与门禁见 PR CI。

## 5. 残余

1. `/config set <未知键>` 先提示「写入可能失败」再报「设置失败」，两条语义重叠（P3）。
2. `/doctor params <域> <页码>` 超出页码时静默回退末页，未说明请求值（P3）。
3. `/worktree create` 在 git 不可用时的前置 `fail:` 日志噪音（上批遗留）。
4. Hub 模式下 `--vendor`/`-m` 是否改硬失败、Auto 模式是否放行 `delete_path` 真删除 — 需产品拍板（前批遗留）。