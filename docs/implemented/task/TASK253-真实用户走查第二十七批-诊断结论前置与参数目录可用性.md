# TASK253 真实用户走查第二十七批 — 诊断面板结论前置与参数目录可用性

- 起点：`w2 = d55c1b15c`（#1027「可调参数全量进 YAML 并分页展示」合并后，`w2 == origin/main`）。
- 方式：以真实用户身份用 `jcc -p '/doctor'`、`jcc -p '/doctor params …'` 逐条执行，先扫 #1027 新面（`/doctor` 参数节分页、`/doctor params [域] [页码]`），再回头验上一批遗留的「结论不前置」。共 9 条候选，全部带真机输出。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)、[ADR 0194](../adr/engineering_ci_test/0194-test-only-key-points-policy.md)。

## 1. 本轮候选与判定

| # | 输入/路径 | 现象 | 判定 |
|---|-----------|------|------|
| 1 | `/doctor`（本机） | 面板 130 行，真正要动手的两项（凭据被上游拒绝、工作目录未信任）埋在中段第 5 屏 | P1 结论不前置，修 |
| 2 | `/doctor` 参数节 | 表头只说「默认值/覆盖来自 feature_flags.yaml」，没说怎么改；env 名只在 verbose 下露出 | P2 看得见改不动，修 |
| 3 | `/doctor` 参数节 | 同一份 YAML 里另有 10 开关 / 6 阈值，面板只报「248 项」，用户按 YAML 条目数对不上 | P3 计数口径不透明，修 |
| 4 | `/doctor params` | 参数视图里也印「（见上方两节）」，可那里根本没有上两节 | P3 空指，修 |
| 5 | `/doctor params` 明细 | 描述自带句号，接值后成「…（性能保护）。: 5000」 | P3 双标点，修 |
| 6 | `/doctor params bogus` | 只说「未知参数域」，不给可用域；用户得回主面板翻页脚 | P2 报错不闭环，修 |
| 7 | `/doctor params cognition abc` | 报「无法识别的参数: abc」，看不出是页码写错还是域写错 | P2 归因含糊，修 |
| 8 | `/doctor params cognition 99` / `0` | 越界钳到末页 / 第 1 页，钳制本身正确 | 设计如此，未改 |
| 9 | `/help doctor`、`/doctor dr` | 用法 `/doctor [params [域] [页码]]`、别名 `dr` 均在 | 正常 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| 诊断各节只往缓冲里写，没人汇总问题 | `ExecuteAsync` 建 `issues` 列表，由执行工具 / 安全开关 / 磁盘 / API / 权限五节随手登记；全部节写完 `sb.Insert(0, BuildConclusion(issues))` | `Execute_UntrustedCwd_ConclusionListsIssueFirst`（断言 `[结论]` 出现在 `[应用版本]` 之前） |
| 结论可能为空却不说「没事」 | 无问题时输出「[结论] 未发现需要处理的问题（下面为环境明细）」 | 同上用例覆盖有问题的分支；无问题分支由既有全节用例覆盖 |
| 参数节只给来源不给改法 | 表头加「改法: 编辑 resources/config/feature_flags.yaml，或设对应环境变量（`JCC_DOCTOR_VERBOSE=1` 可看 env 名）」 | 真机 `/doctor params` |
| 计数口径对不上 YAML | 长面板参数节补「另有 10 个安全开关、6 项删除阈值（见上方两节）」；`mentionSiblings` 控制只在长面板出现 | 真机 `/doctor` 与 `/doctor params` 分别核对 |
| 描述尾部标点叠值 | `TrimDescriptionTail` 去掉尾部 `。 . ； ; — - ： :` | 真机 `（性能保护）: 5000` |
| 未知域不闭环 | 报错追加 `可用域:` 全量域名串（`DescribeParameterGroups`） | `Execute_ParamsUnknownGroup_ListsAvailableGroups` |
| 页码写错归因含糊 | 第二个非数字参数改报「页码需为数字（收到: X），例如 /doctor params cognition 2」 | `Execute_ParamsNonNumericPage_PointsAtPageArgument` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `issues` 汇总 + `BuildConclusion` | `/doctor` 面板顶部 | 是 | 真机 `v3-doctor`：`[结论] 2 项需要处理` + 凭据被拒 / 工作目录未信任两条，排在各节之前 |
| 执行工具 / 删除确认 / 磁盘 / API / 权限 五处登记 | 同上 | 是 | 真机输出含 `工作目录未信任：/trust add 添加后重试`；其余分支由 `Composition.Tests` Doctor 10 例覆盖 |
| 参数节「改法」+ 兄弟节计数 | `[可调参数]` 表头 | 是 | 真机 `/doctor`：两行提示齐全；`/doctor params`：无「见上方两节」空指 |
| 描述尾部标点清理 | 参数明细渲染 | 是 | 真机 `超过此行数的文件跳过相似度计算（性能保护）: 5000` |
| 未知域报错列可用域 / 页码报错点名 | `ParseParameterView` | 是 | 真机 `未知参数域: bogus。可用域: abstractions / …`、`页码需为数字（收到: abc）` |

## 4. 统一验证

- 分域编译：`JoinCode.csproj`、`Composition.Tests.csproj` 均 0 警告 0 错误。
- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Mode Fast`（结果见 PR 描述）。
- 定向测试：`Composition.Tests` Doctor 10 例全绿（含新增 3 例）。
- 真机证据：`.xxx/ux27/logs/`（`doctor-default`、`v2-doctor`、`v3-doctor`、`_doctor_params*`）。

## 5. 残余

1. **Auto 模式是否放行 `delete_path` 真删除**（上批遗留）：仍属安全边界决策，未动。
2. **参数逐项行为回归**：#1027 迁移 189 文件、254 处常量，本轮只确认面板与默认值展示，未逐个验证行为；高风险项（删除阈值、搜索权重）依赖 CI 全量测试。
3. **`/doctor params 0` 静默回到第 1 页**：可加一句「页码从 1 开始」，但会再占一行，暂不做。