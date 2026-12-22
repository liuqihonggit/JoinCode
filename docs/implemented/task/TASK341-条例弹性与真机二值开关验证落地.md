# TASK341 条例弹性与真机二值开关验证落地

- 状态：completed
- 日期：2026-12-22

> 关联：[ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md) · [JCC-A 条例 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（第十一、十三、二十五条）· [ADR 0242](../adr/architecture/0242-cross-project-governance-portability.md) · [DSG077](../design/DSG077-cross-project-governance-portability-ab.md)

## 1. 目标（用户诉求 → 交付）

| 诉求 | 落点 |
|------|------|
| 提示词不要一次很长；箭头式；可捕获关键词注入；可多轮注入 | 产品关键词触发短提示 `governance_portability` / `binary_switch_acceptance`（`resources/prompts/sections/rules/*.yml` + C# Section + `sections.yaml` 登记）；ADR 0243 D4 |
| 规则严格，冲突有弹性 | 0241 第十一章（42~43 条）；ADR 0243 D1 位阶/有限原则/部分无效 |
| 开关二值验证落实到 AGENTS.md | `AGENTS.md` 顶部硬性 callout「开关二值验证（硬性 · 不可跳过）」+ §0/§3.2-5/§3.2-10；0241 第十三条/第二十五条 |
| 负责人修复过程中发现的不舒服 | CI 纯文档 PR 绕过文书门禁修复；`Verify-DocMetadata.py` 新增 design 语义、基线只减不增上限、docs/README 计数对账；修复 docs/README 断表与陈旧计数；ci-architecture 注释缩进 |

## 2. 分批实施（0241 第四十四条）

| 批次 | 改动面 | 退出判据 | 结果 |
|------|--------|----------|------|
| B1 条例与登记 | 0241 第十一章、13/25/38 条细化；`regulation.yaml` 42~43 条；`doc_metadata.yaml` 登记 0243 + 基线上限 223 | `Verify-JccaRegulation.py` 11 章 43 条双向一致；`Verify-DocMetadata.py` 登记/三要素/时效通过 | ✅ |
| B2 门禁与 CI 修复 | `Verify-DocMetadata.py`（design 语义/基线上限/索引计数）；`ci.yml` 与 `ci-daily-main-verify.yml` 将 `docs/implemented/(adr\|design)/**` 纳入 architecture 触发；`ci-architecture.yml` 注释缩进 | 纯 .md 新增 ADR 也命中 architecture-docs；`Verify-DocMetadata.py --check-index` 通过；`Sync-OrgReferenceDocs.py --check` 通过 | ✅ |
| B3 AGENTS 铁律 | AGENTS.md 顶部二值验证 callout；§0 短提示与拆层规则；§3.2 验收/开关条款；§6 导航 | `git grep` 命中 AGENTS.md 硬性条款；导航计数与实际一致 | ✅ |
| B4 提示词产品化与验证 | 两个关键词 yml + C# Section + `sections.yaml`；单测；快照；`Sync-CatalogDocs.py` | `Verify-PromptYamlConsistency.py` OK；`Brain.Prompts.Tests` 全绿（含新增关键词/映射测试与快照）；`Sync-CatalogDocs.py --check` 通过 | ✅ |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| 0241 第十一章 42~43 条 + 第十三条多级开关 + 第二十五条二值真机验收 | `AGENTS.md`、`resources/jcca/regulation.yaml`、`Verify-JccaRegulation.py` | ✅ | ✅ `Verify-JccaRegulation.py`：11 章 / 43 条双向一致、执法者全部存在 |
| 文书门禁硬化：design 语义、baseline_limit 223、docs/README 计数对账 | `Verify-DocMetadata.py`、`ci-architecture.yml`、`resources/jcca/doc_metadata.yaml` | ✅ | ✅ 实跑 5 项检查全 OK（见 §4）；登记 5 份、基线 223/223 |
| 纯文档 PR 门禁绕过修复 | `.github/workflows/ci.yml`、`ci-daily-main-verify.yml` | ✅ | ✅ 三条 workflow YAML 解析通过；`docs/implemented/(adr\|design)/**` 样例行匹配 True（见 §4） |
| 提示词短段落 `governance_portability` / `binary_switch_acceptance` | `KeywordInjectionMiddleware`、`UserPromptKeywordAnalyzer`、`KeywordSectionMapper` | ✅ | ✅ `Verify-PromptYamlConsistency.py` 101 个 yml 通过；`Brain.Prompts.Tests` 243/243 通过；快照更新 |
| `AGENTS.md` 开关二值硬性条款 | 每个任务开工必读 | ✅ | ✅ `git grep` 命中顶部 callout 与 §3.2；`Sync-CatalogDocs.py --check` 通过 |

## 4. 真机验收记录（原样输出）

### 4.1 条例门禁

```
$ python non_deliverables_tools/scripts/Verify-JccaRegulation.py
[OK] JCC-A 条文登记: 11 章 / 43 条，条文与登记双向一致，执法者全部存在
[OK] JCC-A 层模型: 171 个生产项目全部归层（L0=50 / L1=4 / L2=106 / L3=4 / L4=7），无散落 .cs
[OK] JCC-A 洋葱依赖: 0 项新增违规；存量基线 0 条（只减不增）
[OK] JCC-A 生产零锁: 生产代码零显式锁；测试/Mock 存量 27 个文件 63 处（见锁基线，只减不增）
[OK] JCC-A 状态机登记: 18 个关键流程状态机登记核对通过
JCC-A 条例门禁通过
```

### 4.2 文书门禁

```
$ python non_deliverables_tools/scripts/Verify-DocMetadata.py
[OK] 文书登记结构: 5 份文书登记合法，三要素标记与扫描范围齐备
[OK] 文书三要素: 5 份登记文书均含根因/触发条件/有效期，日期一致，design 语义合规
[OK] 文书时效（待确认）: 5 份登记文书均在有效期内（今日 2026-12-22）
[OK] 新文书登记覆盖: scope 内 228 份文书：登记 5，存量基线 223/223，无新增漏登
[OK] 索引计数: docs/README.md 四状态计数与 ADR 目录地图（217 个 ADR）全部对账通过
文书三要素门禁通过
```

### 4.3 提示词门禁与单测

```
$ dotnet build modules/cognition/prompts/Prompts.csproj -c Debug --nologo -m
已成功生成。0 个警告 0 个错误

$ dotnet test modules/cognition/brain_prompts_tests/Brain.Prompts.Tests.csproj -c Debug --nologo --no-build
已通过! - 失败: 0，通过: 243，已跳过: 0，总计: 243

$ python non_deliverables_tools/scripts/Verify-PromptYamlConsistency.py
[PROMPT-GATE] OK 101 个 yml 全部通过（yml 为唯一来源）
```

### 4.4 索引、参考页与门禁负向自检

```
$ python non_deliverables_tools/scripts/Sync-CatalogDocs.py --check
[CATALOG] OK 清单与 yml 一致

$ python non_deliverables_tools/scripts/Sync-OrgReferenceDocs.py --check
[OK] 组织层参考页最新：params.md / errors.md / gates.md / pipelines.md / modules.md

$ python non_deliverables_tools/scripts/Verify-LineEndings.py
[OK] 索引中的文本文件全部为 LF

$ python non_deliverables_tools/scripts/Verify-AdrNumbering.py
[OK] ADR 编号门禁通过：238 个 ADR，历史重号 12 组（冻结基线 12 组）

$ python non_deliverables_tools/scripts/Verify-FeatureFlagCatalog.py
[OK] 开关目录通过：30 开关 / 6 阈值 / 1172 参数 / 97 TUI 参数（分域 16 文件）
```

`docs-only` 绕过修复的样例行匹配（`ci.yml` 的 ARCH_DOCS 正则）：

```
docs/implemented/adr/architecture/0243-governance-elasticity-and-binary-verification.md -> True
docs/implemented/adr/architecture/0241-jcca-project-style-regulation.md -> True
docs/implemented/design/DSG077-cross-project-governance-portability-ab.md -> True
docs/README.md -> False
```

`Verify-DocMetadata.py` 新增检查的负向探针（临时目录内存调用，不污染仓库）：

```
design_semantic: experiment= True candidate= True task_plan= False
[FAIL] 新文书登记覆盖: 1 项
  - 存量基线 2 条超过 baseline_limit 1（只减不增，禁止靠扩基线绕过登记）
baseline_limit_negative_failures= 1
[FAIL] 索引计数: 4 项
  - docs/README.md implemented/adr 计数=99，实际=2
  - docs/README.md 未找到 archived 状态计数行
  - docs/README.md 未找到 proposed 状态计数行
  - docs/README.md 未找到 ADR 目录地图标题
index_count_negative_failures= 4
```

## 5. 残余风险与未验证项

- 关键词触发的提示词注入效果（新 section 是否真的提升 AI 行为）尚未做 AB 对比，沿用 DSG077 实验设计待执行。
- `Verify-DocMetadata.py` 的 design 语义检查为关键词/结构启发式，可能对纯候选方案表述过窄；条件变化时按 0241 第三十九条清理。
- 存量 223 份 ADR/design 仍无三要素（baseline 只减不增），以及 `docs/implemented/design` 中历史非实验类 design 文书的迁移清理尚未执行；后续按批次清理，不在本任务一次性大改。
- 存量 223 份文书基线计数对账已由门禁约束，但历史 `docs/proposed/design` 中 TASK 式设计未分类。
