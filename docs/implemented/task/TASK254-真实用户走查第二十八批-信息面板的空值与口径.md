# TASK254 真实用户走查第二十八批 — 信息面板的空值与口径

- 起点：`w2 = 55d8d2e62`（#1029 合并后，`w2 == origin/main`）。
- 方式：以全新用户身份（独立 `JCC_APP_DATA_FOLDER`，无历史、无模型配置）逐条跑 `/status`、`/context`、`/cost`、`/model`，重点看**空值状态**与**字段口径**——上一批修的是「有问题时说不说清」，这批看「没问题时是否误导」。共 6 条候选。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 本轮候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `/status`（全新配置） | `MCP工具: 401 个`——401 既像报错又像 HTTP 401，而且它统计的是注册表全部工具（内置 + MCP），本机并没有 401 个 MCP 服务 | P1 标签误导，修 |
| 2 | `/status` | `当前模型:   -`，不说「没设」也不说怎么设 | P2 空值无引导，修 |
| 3 | `/status`（凭据被上游拒绝） | `API密钥` 一栏塞进 100+ 字符处理步骤，终端折行把面板对齐冲散 | P2 面板字段塞长句，修 |
| 4 | `/context` | `模型: -` + `已用 Token: 0 / 128,000`，128k 是兜底值却看着像真实模型上限 | P2 兜底值未标注，修 |
| 5 | `/context`（精简启动形态，无 FastModeService） | `模型: unknown`——英文占位符，不说原因 | P3 占位符，修 |
| 6 | `/cost --help` | 报「未知统计范围: --help」，把「想看图怎么用」当成写错参数 | P3 帮助入口缺失，修 |
| 7 | `/model`（hub 无可用模型） | 「（该供应商没有可用模型）」+ 指向 /status 与 /vendor | 已可读，未改 |
| 8 | `/model list` | 与 `/model` 同效 | 正常 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 标签写的是 MCP，统计的却是全部工具 | `/status` 标签改「可用工具」，值补口径「N 个（内置 + MCP）」；未注册/0 个分支不变 | `Execute_FullOverview_RendersCoreSections`（断言标签）、`Execute_WithToolRegistry_ShowsMcpToolCount`（断言口径） |
| 模型空值只印 `-` | `DescribeModel`：空 / `-` / `unknown` → 「未设置（用 /model <model-id> 选择）」 | 新增 `Execute_WithoutModel_ShowsSelectionHint` |
| Hub 告警长句直接进面板 | `ShortenHubIssue`：按 `——` 截断结论，追加「→ 处理步骤见 /doctor」 | 真机 `/status` |
| 128k 兜底值无说明 | 未选模型时 `模型:` 行写明「窗口按默认 128k 估算」；服务缺失时写明「当前形态未加载模型服务」（不再印 `unknown`） | `Execute_WithoutFastModeService_FallsBackToUnknownModel`（断言改为说明原因）、真机 `/context` |
| `/cost` 把 `--help` 当范围 | `-h/--help/help` 直接打印用法（默认 session） | 真机 `/cost --help` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `DescribeModel` | `/status` 概览 | 是 | 真机：`当前模型:   未设置（用 /model <model-id> 选择）` |
| 工具计数口径 | `/status` 概览 | 是 | 真机：`可用工具:   401 个（内置 + MCP）` |
| `ShortenHubIssue` | `/status` API 密钥行 | 是 | 真机：`凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY） → 处理步骤见 /doctor`（单行） |
| `modelLabel` 三态 | `/context` 面板 | 是 | 真机：`模型: 未设置（用 /model <model-id> 选择；窗口按默认 128k 估算）` |
| `/cost` help 分支 | CostCommand 入口 | 是 | 真机：`用法: /cost [today|session|total]（默认 session）` |

## 4. 统一验证

- 分域编译：`JoinCode.csproj`、`Composition.Tests.csproj` 0 警告 0 错误。
- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Mode Fast`（结果见 PR）。
- 定向测试：`Composition.Tests` 的 Status/Context/Cost 22 例全绿。
- 环境注意：`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 在本机 `jcchub` 运行时必假失败（Hub 返回真实 401）；结束 `jcchub` 后通过，与代码无关。
- 真机证据：`.xxx/ux28/logs/`（`_status`、`_cost`、`_context`、`_model`、`_model_list`、`_cost___help`）。

## 5. 残余

1. **Auto 模式是否放行 `delete_path` 真删除**（第二十六批遗留）：安全边界决策，未动。
2. **`/status` 的 `401 个` 本身值得产品确认**：全新配置下注册表已有 401 个工具，数字合理与否取决于工具注册策略，本轮只保证口径不误导。
3. **`/model` 列表依赖 Hub 返回**：本机 Hub 凭据被拒时无法列出模型，属于上游状态而非客户端文案问题。