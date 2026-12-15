# TASK236 真实用户走查第三十批 — `/tools` 从「点名」到「分类概览」

- 起点：`w2 = 68b171d64`（#1034 合并后，`w2 == origin/main`）。
- 方式：接着 TASK235 的结论往下问一步——「401 个工具只列 20 个名字，我仍然不知道自己有什么」。先把 401 个名字全量抓出来（临时放开上限跑一次真机，不入库），按名字前缀统计，再决定用什么粒度做概览。规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。
- 上一批（#1034）把 2439 行压到 13 行，但代价是「只看得见 20 个名字 + 另有 381 个未列出」——用户仍然无法判断自己在哪一类工具里找。

## 1. 候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `/tools`（401 个，上一批实现） | 20 个名字 + 「另有 381 个未列出」，名字按字母序排，看不出结构 | P1 有量无结构，改为分类概览 |
| 2 | 401 个名字的前缀分布 | 131 个前缀组：search 29 / mcp 26 / team 21 / agent 14 / memory 13；54 个组 ≥2 个工具，77 个组只有 1 个 | 数据本身是可分组 的，见 §2 决策 |
| 3 | `/tools search`（上一批实现） | 命中 42 个，混着 `edit` / `glob` / `grep`（它们的**描述**里提到 search），名字名单被无关工具稀释 | P1 名称命中应优先，描述命中降级为一句话 |
| 4 | 20~40 个命中的名单 | 上一批上限 20，第 21 个起就被藏了；而 40 个名字只有 14 行，完全放得下 | P2 上限调到 40 |
| 5 | `/tools delete_path` | 单工具详情仍完整（描述 + 4 个参数 + 必需标记） | 保留 |
| 6 | 工具表很小（≤12 个，例如插件自定义注册） | 需要确认不会被概览挡住详情 | 保留详情直出（阈值内不概览） |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 名字名单是「扁平列表」，没有结构信息 | 无关键词且工具数 > 12 时输出**分组概览**：按名字第一个 `-`/`_` 之前的前缀分组，只列 ≥2 个工具的组，3 列排布、括号内为数量，单工具组只报总数；尾部给「看某组 / 看单个工具参数」两条下一步 | `Execute_ManyToolsWithoutFilter_ShowsGroupOverviewInsteadOfDumpingAll`、`Execute_GroupOverview_ListsBigGroupsAndCountsSingletons` |
| 关键词同时匹配名称与描述，弱命中把强命中挤掉 | 名称命中优先；名称为空才退回描述命中；名称命中存在时，把「只在描述里提到」的工具数单独一行交代，不混进名单 | `Execute_NameMissButDescriptionHit_KeepsNameListClean` |
| 命中上限 20 太低 | 上限调至 40，并按是否被截断给不同尾部提示（截断 → 加关键词收窄；未截断 → 看参数） | `Execute_ManyMatches_ShowsNameListAndPointsToParameters`、`Execute_TruncatedNameList_AsksToNarrow` |
| 小规模工具表会被概览挡住 | 工具数 ≤ 12 时不走概览，直接详情 | `Execute_WithTools_RendersToolNamesAndDescriptions`、`Execute_ToolWithParameters_MarksRequiredAndOptional`、`Execute_ToolWithoutParameters_OmitsParameterSection` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 前缀分组 + 3 列概览（`GroupOverviewMinSize`/`GroupColumns`/`GroupCellWidth`） | `/tools` 无关键词 | 是 | 真机：401 个工具 → **25 行**，54 组（search\*29 / mcp\*26 / team\*21 …）+ 「另有 77 个工具各自成组」 |
| 名称命中优先、描述命中降级 | `/tools <关键词>` | 是 | 真机 `/tools search`：42 → **37** 个名称命中（`edit`/`glob`/`grep` 不再混入），另注明「5 个只在描述里提到」 |
| 名单上限 40 + 截断提示 | 同上 | 是 | 真机 `/tools search` 19 行列出全部 37 个；`/tools delete_path` 仍为详情 10 行 |
| 工具数 ≤ 12 直出详情 | 小注册表 | 是 | 单测 3 例（2 工具/1 工具/无参数工具） |
| 常量归类台账（`internal`/`local`） | ADR 0213 门禁 | 是 | `Verify-ConstClassification.py` `[OK] 517 项在册` |

## 4. 统一验证

- 分域编译：`JoinCode.csproj` 0 警告 0 错误；`Composition.Tests.csproj` 0 警告。
- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Mode Fast`（239 工程）。
- 定向测试：`ToolsCommandTest` **12/12** 通过（上一批 9 例 → 本批 12 例，新增/改写了 5 例）。
- 门禁：`Verify-ConstClassification.py`、`Verify-FeatureFlagCatalog.py`、`Gen-UserReferenceDocs.py --check` 全绿。
  - 新增 4 个显示/排版常量已登记（`FilteredNameLimit`/`GroupOverviewMinSize`/`GroupColumns`/`GroupCellWidth`），上一批的 `SummaryNameLimit` 随上限调整更名。
- 真机证据：`.xxx/ux29/logs/`（`v3_allnames.txt` 全量名字快照、`v4_tools_group.txt` 分组概览、`v4_tools_search2.txt` 过滤名单）。

## 5. 残余

1. **分组粒度是「名字前缀」而非「业务域」**：`search*` 29 个里有代码检索、语义检索、网页搜索混在一起。真要做域维度，需要在注册时带上 category（`ToolInfo.Category` 现有字段几乎没人填），属于注册侧改造，先记录不铺开。
2. **401 个工具本身是否都该暴露给用户**：这是工具注册策略问题（含 26 个 `mcp_*` 管理工具、21 个 `team_*`、10 个 `lsp_*`），未在本批处理。
3. **77 个单工具前缀被折叠成一行**：它们仍可被 `/tools <关键词>` 搜到，但不看数量就无法发现；若后续要「全部可见」，需要分页而不是概览。
4. **Auto 模式是否放行 `delete_path` 真删除**（第二十六批遗留，需产品拍板）：未动。