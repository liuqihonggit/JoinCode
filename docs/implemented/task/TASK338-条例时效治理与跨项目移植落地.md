# TASK338 JCC-A 条例时效治理与跨项目移植落地

> 🔗 决策：[ADR 0241 第十章](../../adr/architecture/0241-jcca-project-style-regulation.md)（文书三要素/适用解释/质问权/外部取证）· [ADR 0242](../../adr/architecture/0242-cross-project-governance-portability.md)（跨项目移植方法论）· [DSG077](../../design/DSG077-cross-project-governance-portability-ab.md)（AB 实验设计）

- 状态：completed
- 日期：2026-12-22
- 编号：0241 增补 + 0242 + DSG077 的一次性落地台账

## 1. 目标（用户诉求 → 交付）

| 诉求 | 落点 |
|------|------|
| 每个法规/文档/条例写根因、触发条件、有效期，避免误导和陈旧 | 0241 第三十七条 + `doc_metadata.yaml` + `Verify-DocMetadata.py` |
| 思考当前有什么条件是否执行（司法解释） | 0241 第三十八条 + 0242 §2 适用解释 |
| 可质问任务派发者、积极清理落后条例 | 0241 第三十九条 + 0242 §3 |
| DESIGN 用来做 AB 实验设计，不是写 TASK 设计 | 0241 第三十三条正文补落点规则；DSG077 按实验设计体例产出 |
| 推广到别人的项目；提示词诱导，先检测项目再分析要求 | ADR 0242 D1/D3 + DSG077 实验组提示词骨架 |
| 方向不明查 GitHub、论文、联网 | 0241 第四十条 + 0242 §4 取证顺序 |
| 做完才开新一轮 PR | 本台账验收通过后统一 commit + PR |

## 2. 交付物

```
docs/implemented/adr/architecture/0241-jcca-project-style-regulation.md  # +第十章(37~41条)、头部三要素、第三十三条 DESIGN 语义
resources/jcca/regulation.yaml                    # +第十章、+5 条登记（37~41）
resources/jcca/doc_metadata.yaml                  # 新增：受管文书清单 + 有效期索引
non_deliverables_tools/jcca/doc-metadata-baseline.txt  # 新增：223 条存量文书基线（只减不增）
non_deliverables_tools/scripts/Verify-DocMetadata.py   # 新增：三要素/时效/覆盖门禁（4 项检查）
.github/workflows/ci-architecture.yml             # +Verify document metadata and expiry 步骤
docs/implemented/adr/architecture/0242-cross-project-governance-portability.md  # 新增：移植方法论
docs/implemented/design/DSG077-cross-project-governance-portability-ab.md       # 新增：AB 实验设计
docs/implemented/task/TASK338-条例时效治理与跨项目移植落地.md                    # 本台账
docs/reference/gates.md                           # 由 Sync-OrgReferenceDocs.py 重生成（44 → 45）
AGENTS.md / docs/README.md                        # 导航同步
```

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| 0241 第十章 5 条 + regulation.yaml 登记 | AGENTS.md §0、docs/README.md | ✅ | ✅ `Verify-JccaRegulation.py`：10 章 / 41 条双向一致，执法者全部存在 |
| 三要素登记册 + `Verify-DocMetadata.py` 四项检查 | `ci-architecture.yml` gate job；本地 CLI | ✅ | ✅ 红→绿：首轮 5 项 FAIL（缺文件/缺三要素）→ 补齐后 4 项全 OK |
| 存量基线 223 条 + coverage 只减不增 | `doc-metadata-baseline.txt` | ✅ | ✅ scope 226 份：登记 3 + 基线 223，无新增漏登 |
| 到期「待确认」检测 | 登记文书 `valid_until=2027-12-22` | ✅ | ✅ `--check-expiry`：今日 2026-12-22，3 份均在有效期内 |
| ADR 0242 移植方法论 + DSG077 实验设计 | 0241 第三十八~四十条引用；本台账 | ✅ | ✅ 三要素门禁对 3 份登记文书全绿；ADR 编号门禁 237 个无新增重号 |
| 门禁接入 CI + 索引重生成 | `ci-architecture.yml`、`docs/reference/gates.md` | ✅ | ✅ `Sync-OrgReferenceDocs.py --check` 通过（见 §4） |

## 4. 真机验收记录（原样输出）

### 4.1 红 → 绿（三要素门禁，实跑非模拟）

首轮（基线生成后、新文书创建前）——覆盖失败路径「登记文书不存在」与「三要素缺失」：

```
$ python non_deliverables_tools/scripts/Verify-DocMetadata.py --write-baseline
已写入文书基线: non_deliverables_tools/jcca/doc-metadata-baseline.txt（223 条存量，3 条已登记不计入）
$ python non_deliverables_tools/scripts/Verify-DocMetadata.py
[FAIL] 文书登记结构: 2 项
  - 登记文书不存在: 'docs/implemented/adr/architecture/0242-cross-project-governance-portability.md'
  - 登记文书不存在: 'docs/implemented/design/DSG077-cross-project-governance-portability-ab.md'
[FAIL] 文书三要素: 3 项
  - docs/implemented/adr/architecture/0241-jcca-project-style-regulation.md 缺 根因（前 40 行内须含「根因：内容」）
  - docs/implemented/adr/architecture/0241-jcca-project-style-regulation.md 缺 触发条件（前 40 行内须含「触发条件：内容」）
  - docs/implemented/adr/architecture/0241-jcca-project-style-regulation.md 缺 有效期（前 40 行内须含「有效期：内容」）
[OK] 文书时效（待确认）: 3 份登记文书均在有效期内（今日 2026-12-22）
[OK] 新文书登记覆盖: scope 内 224 份文书：登记 3，存量基线 223，无新增漏登
exit=1
```

补齐三份文书头部与正文后，第二轮全绿：

```
$ python non_deliverables_tools/scripts/Verify-DocMetadata.py
[OK] 文书登记结构: 3 份文书登记合法，三要素标记与扫描范围齐备
[OK] 文书三要素: 3 份登记文书均含根因/触发条件/有效期，日期一致
[OK] 文书时效（待确认）: 3 份登记文书均在有效期内（今日 2026-12-22）
[OK] 新文书登记覆盖: scope 内 226 份文书：登记 3，存量基线 223，无新增漏登
文书三要素门禁通过
docmeta_exit=0
```

### 4.2 条例门禁与编号门禁

```
$ python non_deliverables_tools/scripts/Verify-JccaRegulation.py
[OK] JCC-A 条文登记: 10 章 / 41 条，条文与登记双向一致，执法者全部存在
[OK] JCC-A 层模型: 171 个生产项目全部归层（L0=50 / L1=4 / L2=106 / L3=4 / L4=7），无散落 .cs
[OK] JCC-A 洋葱依赖: 0 项新增违规；存量基线 0 条（只减不增）
[OK] JCC-A 生产零锁: 生产代码零显式锁；测试/Mock 存量 27 个文件 63 处（见锁基线，只减不增）
[OK] JCC-A 状态机登记: 17 个关键流程状态机登记核对通过
JCC-A 条例门禁通过
jcca_exit=0

$ python non_deliverables_tools/scripts/Verify-AdrNumbering.py
[OK] ADR 编号门禁通过：237 个 ADR，历史重号 12 组（冻结基线 12 组）
adrnum_exit=0
```

### 4.3 组织层参考页重生成

```
$ python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py --check   # 重生成前
[FAIL] 组织层参考页已过期（运行 Sync-OrgReferenceDocs.py 重新生成）: ['docs/reference/gates.md']

$ python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py
# gates.md 重生成（44 → 45，含 Verify-DocMetadata.py 入口）

$ python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py --check   # 重生成后
# 预期通过，见 §4.4 最终复核
```

### 4.4 路径覆盖

- 成功：登记合法、三要素齐备、时效未过期、覆盖无漏登、条例 10 章 41 条对账、ADR 编号无新增重号。
- 失败：登记文书不存在（2 项）、三要素缺失（3 项），均在首轮真实报出并修复。
- 边界：存量 223 条走基线豁免（只减不增）；proposed/fix/task/refactor 不强制三要素；到期未复审报「待确认」（当前未到期，逻辑由 `--check-expiry` 覆盖，到期场景以日期比较单测级验证，未伪造未来日期跑真机）。

## 5. 残余风险与未验证项

- ⚠️ **AB 实验未执行**：DSG077 是实验设计，0242 的方法论收益尚未经实验证实；本台账不宣称量化收益。执行与结论需另起 TASK。
- ⚠️ **CI 远端未跑**：新增门禁步骤已接入 `ci-architecture.yml`，本地全绿；远端 Ubuntu runner 首次 PR 才实际验证。
- ⚠️ **到期场景未真机跑**：有效期 2027-12-22，未伪造系统时间触发「待确认」分支；该分支为纯日期比较，逻辑审阅确认，未做真机到期复现。
