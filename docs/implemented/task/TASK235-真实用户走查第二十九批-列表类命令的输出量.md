# TASK235 真实用户走查第二十九批 — 列表类命令的输出量

- 起点：`w2 = 9f36592fa`（#1032 合并后，`w2 == origin/main`）。
- 方式：以全新用户身份（独立 `JCC_APP_DATA_FOLDER`）逐条跑列表类命令——`/tools`、`/env`、`/mcp list`、`/permissions list|pending`、`/agents list`、`/tasks list`、`/skills list`、`/hooks list`、`/plugin list`、`/workflows list`、`/tag list`、`/session list`——先用行数量出「哪条会把终端冲掉」，再看空状态是否给下一步。共 5 条候选。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 本轮候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `/tools`（无关键词，本机 401 个工具） | 每个工具打「名称 + 描述 + 全部参数」，共 **2439 行**，终端被彻底冲掉，翻回去也找不到目标 | P1 输出量失控，修 |
| 2 | `/tools file` | 命中 42 个，仍是 **302 行**全展开，同样读不了 | P1 同源，修 |
| 3 | `/tools delete_path` | 单工具详情 10 行，参数与必填标记齐全 | 正常，保留原行为 |
| 4 | `/env`（92 个变量） | 96 行，尾部有「共 92 个（5 个敏感值已脱敏）」，但没有「怎么缩小范围」的提示 | P3 缺过滤指引，修 |
| 5 | `/mcp list`、`/permissions list`、`/agents list`、`/tasks list`、`/skills list`、`/hooks list`、`/plugin list`、`/workflows list`、`/tag list`、`/session list` | 6~23 行，空状态都带下一步（`/mcp add`、`/permissions add`、`/tasks create`、技能目录位置等） | 已可读，未改 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `/tools` 把「有哪些工具」和「工具怎么用」塞进同一次输出 | 命中数 > 12 时只列名称（每行 3 个，最多 20 个 + 「另有 N 个未列出」），并给两条下一步：按关键词过滤、用完整工具名看参数；命中 ≤ 12 保持原详情渲染 | `Execute_ManyToolsWithoutFilter_SummarizesNamesInsteadOfDumpingAll`、`Execute_ManyMatches_ShowsNameListAndNarrowsHint`、`Execute_FewMatches_StillShowsParameters` |
| 名称列表无排序，第二次看顺序还会变 | 名称与详情统一按 Name 序号排序 | 同上（断言固定文案） |
| `/env` 只报总数，不给缩小范围的办法 | 无过滤时尾行补「用 /env <关键词> 按名称过滤（如 /env JCC）」；过滤分支不重复提示 | 真机 `/env` 与 `/env JCC` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `DetailLimit=12` / `SummaryNameLimit=20` | `/tools` 输出策略 | 是 | 真机：`/tools` 2439 → **13 行**；`/tools file` 302 → **13 行** |
| 名称列表分三列 + 截断计数 | 同上 | 是 | 真机：`… 另有 381 个未列出`、`… 另有 22 个未列出` |
| 单工具详情不变 | 同上 | 是 | 真机 `/tools delete_path`：10 行，含 path(必需)/recursive/reason/dry_run |
| 空命中提示不变 | 同上 | 是 | 真机 `/tools nosuchword`：2 行 + 「共 401 个工具」 |
| `/env` 过滤指引 | `/env` 尾行 | 是 | 真机：`用 /env <关键词> 按名称过滤（如 /env JCC）`；`/env JCC` 命中 2 条且不重复提示 |

## 4. 统一验证

- 分域编译：`JoinCode.csproj`、`Composition.Tests.csproj` 0 警告 0 错误。
- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Mode Fast`（239 工程通过）。
- 定向测试：`Composition.Tests` 的 `ToolsCommandTest` 9 例全绿（新增 3 例；原 2 工具/1 工具用例仍在详情分支，行为未变）。
- 门禁：`Verify-ConstClassification.py`、`Verify-FeatureFlagCatalog.py`、`Gen-UserReferenceDocs.py --check`、`Verify-ExplicitOrder.py`、`Verify-NodeConsistency.py`、`Verify-ProfileFragments.py`、`Verify-PartCatalog.py` 全绿。
  - 首轮 CI 正是栽在 `Verify-ConstClassification`（ADR 0213 阶段三）：新增的 `DetailLimit`/`SummaryNameLimit`/`perLine` 未登记 → 已在 `const-classification-ledger.json` 归类（两个显示阈值 `internal`、每行个数 `local`），并说明是排版参数而非运行期可调项。
- 真机证据：`.xxx/ux29/logs/`（`_tools`、`_tools_file`、`_tools_nosuchword`、`v2_tools*`、`_env`、`_mcp_list`、`_permissions_list`、`_agents_list`、`_tasks_list`、`_skills_list`、`_hooks_list`、`_plugin_list`、`_workflows_list`、`_tag_list`、`_session_list`）。

## 5. 残余

1. **Auto 模式是否放行 `delete_path` 真删除**（第二十六批遗留）：安全边界决策，未动。
2. **`/tools` 未做真分页**：当前是「多则点名 + 引导过滤」，没有 `/tools params 2` 那样的页码；401 个工具按域分组是否值得做，取决于用户是否真的会翻完整列表，先观察。
3. **`/debuglog` 等长输出命令**本轮未逐一量行数，属诊断类命令，用户主动触发，暂不设限。