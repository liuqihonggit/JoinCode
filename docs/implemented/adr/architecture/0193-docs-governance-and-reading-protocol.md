# 0193. 文档治理：AGENTS.md 瘦身、ADR 状态归位与阅读协议

> 根因：ADR 体系运行到 2026-12-08 已积累 206 个文件、约 2.4 万行，暴露出四类结构性问题。
> 触发条件：涉及「文档治理：AGENTS.md 瘦身、ADR 状态归位与阅读协议」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-08 落地，验收见 TASK184）
- 日期：2026-12-08
- 决策者：项目负责人
- 关联：[0080](../engineering_ci_test/0080-manual-exe-testing-guide.md)（验收方式）、[0137](../data_core_selection/0137-colocation-module-isolation.md)（就近隔离）、[0194](../engineering_ci_test/0194-test-only-key-points-policy.md)、[0195](../interaction/0195-jcc-first-system-tool-fallback.md)
- 影响面：`AGENTS.md`、`docs/README.md`、`docs/{implemented,proposed,archived}/adr/**`

## 1. 背景

ADR 体系运行到 2026-12-08 已积累 206 个文件、约 2.4 万行，暴露出四类结构性问题：

1. **AGENTS.md 与实现漂移**：`[Register]` 已于 ADR 0180 清零，AGENTS.md 仍在教 AI 写 `[Register]`；ADR 0089 与 AGENTS.md 的 gh/rg 措辞互相矛盾；"测试只守关键点"已取代双层 TDD（0006）但无 ADR 载体。
2. **状态与目录错位**：42 个 `accepted` 躺在 `proposed/adr`（含 0180/0181/0192 等已落地决策）；`implemented/adr` 中残留 superseded（0143-engine）；`implemented/task/0009`、`0013` 实为 ADR。
3. **任务型文档占用 ADR**：组件提取记录（0131）、一次性 API 集成（0140）、bug 修复报告（0092）、缺口补齐（0057/0058）、阶段化迁移计划（0176）等一次性记录写成 ADR，稀释了"ADR=全局规范"的语义。
4. **阅读无协议**：AI 打开 `docs/README.md` 只看到四状态表，没有"有多少 ADR、在哪些目录、何时读哪个"的导航；只能靠 AGENTS.md 内嵌的 30 余个编号引用碰运气。

## 2. 决策

### D1 AGENTS.md 只保留"铁律 + 导航 + 速查"，目标约 250 行

- 保留：环境占位符、安全类绝对禁止（禁删文件、禁 pull、并行子代理禁提交等）、交互规则（一问一答、无人值守期望）、渐进式开发闭环、Git 提交规范、问题解决优先级链、交付优先级、开关优先、关键约束（AOT/GlobalUsings/TreatWarningsAsErrors 等"不注意就会错"的事实）。
- 迁出：CI 拓扑 9 条、平台环境细则、dotnet 输出禁令、测试项目地图、组件策略细则、gh 参数对照表等已有 ADR 承载的内容，AGENTS.md 只留一行导航。
- 项目风格：AGENTS.md 保留少量"金标准片段"（GlobalUsings、commit 格式、jcc 验收路径），其余通过 ADR/源码阅读获得。

### D2 `docs/README.md` 是唯一阅读入口，阅读协议固定为四步

1. 读 `docs/README.md`（四状态 + 目录地图 + 落点规则）；
2. `ls docs/implemented/adr/` 看 15 个主题目录与各自数量；
3. `ls docs/implemented/adr/<主题>/` 看全部文件名（文件名即摘要，含 ADR 编号与 slug）；
4. 只读命中 ADR，且先读状态行与"决策"节，"替代方案"按需读。

任何 AI 不得跳过第 2、3 步凭编号猜测目录；AGENTS.md 首部必须写明该协议。

### D3 文档落点规则（写入 docs/README.md）

| 类型 | 落点 | 判据 |
|------|------|------|
| 全局规范/跨模块架构决策 | `adr/<主题>/` | 有替代方案取舍、长期约束 |
| 方案设计 | `design/` | 描述设计，可有多个候选 |
| 一次性执行 | `task/` | 有完成态 |
| 修复记录 | `fix/` | 复现→根因→修复→验收 |
| 重构记录 | `refactor/` | 结构调整、行为不变 |

判定口诀：**"是否有人将来会违反它？"** 会——ADR；只是"做过这件事"——TASK/FIX/REFACTOR。

### D4 状态治理

- 每个 ADR 必须有 `状态` 行（accepted/proposed/superseded/deprecated）。
- `accepted` 必须位于 `implemented/`；`superseded`/`deprecated` 必须位于 `archived/`；`proposed` 留在 `proposed/`。
- 被取代只改状态字段并注明 `superseded by NNNN`，正文不改（沿用现有 ADR 不可变约束）。
- 本次归位清单与计数见 TASK184 §6。

### D5 编号策略：历史编号保持不动，0193 起单一序列

- 历史 16 组重号（0138×3、0146×3、0155×3 等）**不重排**：外部引用多（单个编号被引 5~16 处），重排收益低于风险。冲突登记表写入 docs/README.md，导航以"目录 + 文件名"为准，不以编号为准。
- 新 ADR 从 0193 起单一递增；新增前查登记表与 `ls` 最高号，禁止复用重号。
- 历史重号文件在登记表中标注区分词（如 `0138(web-search)`、`0146(steer-mailbox)`）。

### D6 过时判定与取代链

| 旧 ADR | 处理 | 原因 |
|--------|------|------|
| 0046 [Register] DI 模式 | superseded by 0180 | 源码 [Register] 已 0 处，YAML 装配唯一真相 |
| 0006 双层 TDD | superseded by 0194 | "测试只守关键点"已取代 TDD 铁律 |
| 0089 禁止系统 gh/rg | superseded by 0195 | 现实需要 jcc 不可用时回退，绝对禁止导致卡死 |
| 0143-engine-library | superseded by 0149（已标） | 移入 archived |
| 0107 文件邮箱锁 | 补状态 superseded by 0128 | archived 中无状态头 |

## 3. 替代方案

| 方案 | 放弃原因 |
|------|----------|
| A. 全量重编号（0001~0192 单一序列） | 206 文件、外部引用数百处，改动面远超收益；历史编号不影响导航（以文件名为准） |
| B. 保留现状只改 AGENTS.md | 状态错位与任务型 ADR 仍在，阅读成本不变 |
| C. 每目录加独立 README 索引 | 索引需随每次 ADR 增删同步，维护义务翻倍；`ls` 已能列出全部文件名，目录地图登记数量即可 |
| D. 删除历史 ADR/任务记录 | 违反 ADR 0008 与归档冻结原则 |

## 4. 后果

- 正面：AGENTS.md 从 672 行压到约 250 行；任何 AI 可在两次 `ls` 内定位规则；ADR 语义回归"全局规范"；过时规则有明确取代链。
- 负面：历史重号保留，登记表需人工维护；本 ADR 落地当次搬迁 50+ 文件，需一次性提交保证可回溯。

## 5. 验收

| 验收项 | 方式 |
|--------|------|
| AGENTS.md 行数与内容 | `wc -l` ≤ 300；逐条比对旧规则落点映射表（TASK184 §6） |
| 状态头齐全 | 脚本扫描全部 ADR，`状态` 行缺失 = 0 |
| 状态与目录一致 | accepted→implemented、superseded→archived 不符 = 0（历史重号除外） |
| 导航计数一致 | docs/README.md 目录地图数量与 `find` 实测一致 |
| 链接可解析 | docs/README.md、AGENTS.md 中全部本地链接存在性检查 = 0 缺失 |
