# TASK382 — 审查闭环收敛护栏落地

<!-- TASK-STATUS
status: completed
evidence: P1–P6 已实现并入主分支（合并提交 39e474c5f）；全仓编译 240 项目 0 错，审核/闸门/提示词/命令测试通过；真机 prompt 段二值验收关→开留存 .xxx/logs/review-verify
updated: 2026-12-29
-->

> 状态：completed（P1–P6 已实现并合并入主分支）
> 日期：2026-12-29
> 关联：[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)（项目条例）、[ADR 0164](../adr/architecture/0164-round-gate-state-machine.md)（轮次闸门）、[ADR 0054](../adr/context_prompt/0054-llm-output-loop-detection-intervention.md)（输出循环检测）、[ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md)（二值验收）
> 外部依据：① Anthropic《How the Claude Code team does code review》（claude.dev，2026-10-15）—— 一个 CLI PR 一夜 50+ 轮 review+fix、59% 的反复标记是第一轮审查前就存在的老代码；四条收敛规则与前后指标。② Google《Elephant-Goldfish Model》（EGM）开源插件（2026-10-22，Apache-2.0）—— 大象（带上下文的起草者）/ 金鱼（零上下文只读复审子代理）分离；review-loop 的 settled / fixed、clean round、cap 5、churn 判定。③ 用户要求（2026-12-28）：EGM 命令太多，开发者只应有**一个入口**——对主代理说「审核这个 PR」或只敲 `/review`，其余步骤由主代理按一个工作流自动跑完；并能过模块装配让主代理**必然调用**关键工具。④ 用户补充（2026-12-28）：审核端改为**一个审核鱼群**——每条金鱼并行审不同维度，主代理汇总；并明确要**多轮验收**；再补充：**成本档位由用户手动选**——3 条金鱼（默认，快而全）还是 1 条金鱼（省成本）。

**这份路径从哪到哪：** 从「轮次闸门 3 自验 → 8 返工循环没有真正生效的轮数上限」走到「**一句话或 `/review` 一条命令 → 主代理按你选的成本档位（3 条金鱼并行 或 1 条金鱼）审 → 汇总入账 → 按类修复 → 新一轮同档位复审（只看增量）→ 连续 2 个 clean round 收敛或到达上限停下，主机逐轮硬验收**」。你现在只要看三处：**§3.10 单入口工作流与必然调用、§3.11 鱼群 / 金鱼规模与多轮验收、§6 拍板点**。

## 1. 外部依据：Anthropic 那次 50 轮与 Google EGM 的补丁

- 一个 CLI PR 一夜跑了 50 多轮 review + 修复，最后作者手动叫停；用 `git blame` 回查，**约 59% 被反复标出的内容在第一轮审查前就存在**（很少是新 bug，只是每轮多挖出几个旧问题）。
- 根因是成本不对称：人几秒忽略一个 nit，**agent 会去修** → 多一个 commit → 多一轮 review → 又能"捞到新东西"。
- 四条收敛规则：① 3 轮之后让作者**退一步重新考虑方案**；② 前几轮后**只复审新增 diff**；③ **按 bug 类报**，一次修完同类；④ **已报过的 finding 不重复，已关闭的不重开**。
- 配套：只审「本轮引入 vs 存量」并分流（Pre-existing 不算本轮责任，交每晚存量扫描）；轮数 + 召回率双指标；噪声按人的反应分类；事故进 evalset。
- 效果（内部 PR，收敛改动前后）：一轮通过 65% → 78%；需 ≥5 轮 8.9% → 1.5%；平均通过轮数 2.08 → 1.32。

### Google EGM（大象金鱼）补充：一个施工、一个零上下文审核

- Google 2026-10-22 开源（Apache-2.0；README 注明非官方支持产品）的插件，不是新模型：7 skills、9 个 reviewer 角色、5 个审查阶段；在 Claude Code（≥2.1.271）/ Codex CLI / Antigravity / ChatGPT 等宿主内跑，消耗宿主模型额度。
- 三个角色：**Elephant（大象）**= 长会话、知道全部项目上下文，负责起草/改规格文档，**不写代码**；**Goldfish（金鱼）**= 每次新开的零上下文子代理，只拿「文档 + 文档引用的文件 + 审查标准」，专门找「文档没写清、作者以为对方知道」的漏洞；**你**= 拍板取舍、批准设计。
- 硬规则：**同上下文审查不算金鱼审查**——宿主不能新开子代理时 EGM 直接停下，不假装审过。
- 五阶段（egm-review）：Initial Zoom Out → **Comprehension Test（金鱼复述设计，复述错 = 文档有歧义）** → Critic Review（design / structural / style 并行）→ Intermediate Zoom Out → Implementation Readiness；**每阶段最多复审 1 次**，第二次仍要改就记「残留 = 接受取舍」并前进。
- review-loop 的收敛写法（`egm-review-loop/SKILL.md`）：finding 稳定 id `<reviewer>-<round>-<n>`、分级 🔴 Blocker / 🟡 Major / 🟢 Nit；**Settled**（争议 / 接受风险）跨轮保留、不再重开，**Fixed** 不算 settled、复现就要重开；**Clean round = 没有未 settled 的 Blocker/Major**（Nit 不挡）；**Converged = 连续 2 个 clean round**；**Cap = 5 轮**；**Churn**（新 finding 落在刚改动的范围内、回退该修复即可消除）→ 停下问用户：接受并继续 / 超 cap 继续 / 回起草。
- 失败 reviewer 记 `not run`，**不得当作零 finding**；Blocker/Major 必须带可核验引用（文件 + 标题 / 引文）或标 unverified。
- 已知边界：部分宿主（Codex CLI / Antigravity）有宿主说明文件（AGENTS.md / CLAUDE.md）漏进金鱼上下文的 issue（#237）；无公开准确率 benchmark，只有采用量与 e2e 测试记录；token 成本高。

## 2. 项目现状核对（2026-12-28，代码为据）

| 环节 | 现状 | 位置 |
|---|---|---|
| 自验→返工循环 | 有显式状态 + 计数熔断：同 `subject` 返工 >2 → 7 重新规划；连续 3 次自验不过 → 10 求助；空转 2 → 7；重规划 >2 → 10 | `RoundGateSession.cs` L17–32、L266–296 |
| 轮数上限 | ⚠ `8 返工` 会把 `SelfAcceptFailStreak` 清零（L240）→ 正常的「自验 fail → 8 返工 → 3 自验」循环里**永远到不了 3 连败熔断** | `RoundGateSession.cs` L223–243 |
| 缺陷标识 | `subject` 是模型自报的自由字符串，只做 Trim + 忽略大小写；**没有登记簿、没有按类、没有去重** | `RoundGateSession.cs` L86–87、L258–261、L310–311 |
| 自验提示词 | 每轮固定要求「逐条列出原始需求 → 是否满足 → 核验证据」→ **全量重审**；无增量复审、无历史记忆 | `RoundGatePrompts.cs` L34–40 |
| 输出循环检测 | 只认文本重复 / 同签名工具连续重复，**不识别「每轮不同新发现」的审查循环** | `QueryEngine.LoopIntervention.cs` L22–104 |
| 度量 | 日志只有一行 `[RoundGate] choice=…`，无 rounds-to-pass / 重复率 / 存量计数 | `QueryEngine.cs` L554–556 |
| 工具参数 | `round_gate(choice, note, evidence, subject, verdict)`，无类别、无来源 | `RoundGateToolHandlers.cs` L51–57、`RoundGatePolicy.cs` L413–423 |

**结论：项目已有「计数器」，缺 Anthropic 四条规则所依赖的「账本」。** 两个硬缺口：

1. **轮数上限是死代码**：`8 返工` 在 `RoundGateSession.cs` L240 把 `SelfAcceptFailStreak` 清零。正常一轮审查→返工→再审，streak 永远在 0/1 之间，`MaxSelfAcceptFailStreak=3`（L23）的 `10 求助` 熔断与 L283–285 的判定在自然循环中触发不了。
2. **`subject` 可自报绕开**：`_defectReworks` 以模型自报的 `subject` 自由字符串为键（L86–87、L258–261）。每轮换一个 subject（换个文件 / 行号 / 措辞）返工计数就不累计 → 同缺陷返工 >2 的熔断（L279–281）也能被绕过，50 轮也能跑。

也就是说：**Anthropic 的 50 轮死循环，在本项目的轮次闸门里是结构上可复现的**——模型每轮换一个新 `subject` 就够。

## 3. 落地方案（路线 A：护栏账本 + 单入口工作流，推荐）

两层，共用一套状态机，不新建第二套流程状态机：

1. **收敛护栏（§3.1–3.7，P1–P2）**：在 `RoundGateSession` 上补「审查账本」+ 按类计数 + 3 轮上限 + 动态提示，把 `3 自验 → 8 返工` 闭环真正关住。
2. **单入口工作流 + 审核鱼群（§3.10–3.11，P3–P5）**：用户只需说「审核这个 PR」或敲 `/review [pr]`；`/review` 升级为工作流启动器，主代理每轮派一个**审核鱼群**（3 条只读 `verification` 金鱼并行审不同维度）→ 汇总入账 → 按类修复 → 再派新鱼群复审 → 连续 2 个 clean 收敛或熔断停下；鱼群不可用时降级为单条零上下文 `agent(subagent_type="verification")` 金鱼。**「必然调用」= 提示词零件装配（软）+ 主机阶段门禁（硬，不靠模型自觉）**。

### 3.1 规则 → 落点对照

| Anthropic 规则 | 本项目的落点 | 改动 |
|---|---|---|
| ① 三轮之后退一步重新考虑方案 | 自验失败轮数计数（**不随返工清零**） | 新增 `ReviewRounds`：每 `3 自验 verdict=fail` +1，`8 返工` **不清零**，`3 自验 verdict=pass` 或 `7 重新规划` 清零；`ReviewRounds >= 3` → 强制熔断 `7 重新规划`（退一步换方案） |
| ② 只复审新增 diff | `3 自验` 动态提示 | `ReviewRounds >= 1` 时追加「只复审上轮失败后的新增 diff + 未关闭缺陷（列出 open 类）；不得重扫原始需求全文，不得把范围外旧问题拉进本轮」 |
| ③ 按 bug 类报，一次修全类 | `subject` → `defect_class` | `round_gate` 新增 `defect_class` 参数（`8 返工` 必填，缺失返回带写法的报错）；返工计数按归一化后的类，不按自由 `subject`；提示词要求「一次修完全部同类实例」 |
| ④ 已报问题不重复 | 无 → 新增 `ReviewFindingLedger` | 每类一条 `ReviewFinding`（Class / Origin / Status / ReworkCount / FirstRound / LastRound）；已 Fixed 的类再被报 → `FindingRepeats++`（不重复计入轮数）；提示词只列未关闭类 |
| 存量分流（Anthropic Pre-existing） | 无 | 新增 `finding_origin`：`introduced`（默认）\| `pre_existing`；`pre_existing` 不入账、不计数、不阻塞 `3 自验`，只记 `PreExistingFindings++` 并在 note 留痕 |
| 度量（rounds-to-pass 等） | 无 | Session 计数：`ReviewRounds` / `FindingRepeats` / `PreExistingFindings` / `NitFindings` / `ChurnCount` / 各 open 类返工数；日志 `[RoundGate] review_rounds=N classes_open=... repeats=K pre_existing=M nit=J churn=C` + `Diag.WriteLine` 供真机 grep |
| EGM：严重度分流 | `defect_severity` 参数 | `blocker` / `major`（缺省）/ `nit`：**只有 blocker / major 计入 `ReviewRounds` 与触发返工**；`nit` 只入账（`NitFindings++`）、不阻塞 `3 自验 verdict=pass`（与 Anthropic「Nit 不进自动修复」同一口径） |
| EGM：Settled / Fixed + 稳定 id | `ReviewFinding.Status` | 状态 `Open / Fixed / Settled`；id = 类名（归一化）+ FirstRound；`Settled`（争议 / 用户已接受）跨轮保留、再报不重开；`Fixed` 复现 → 重新 Open 并 `FindingRepeats++`；`4 用户验收` / `9 降级交付` 时仍 Open 的类 → 置 Settled（接受残留） |
| EGM：Clean round 判定 | `3 自验 verdict=pass` 语义 | 判定条件写成「本轮无未 settled 的 blocker / major」；纯 nit / pre_existing / 已 settled 类不挡 pass |
| EGM：Churn 判定 | `RoundGateSession` | 同一 `subject` 上 `8 返工` 后下一轮 `3 自验 fail` 出现**新类**（改一处、生一处，回退该修复即可消除）→ `ChurnCount++` → 强制 `7 重新规划`（不等 3 轮） |
| EGM：可核验引用 | `evidence` 要求（提示词） | `blocker / major` 的 `evidence` 必须给可核验引用（文件:行 / 需求条目）；空引用记 `uncited` 计数（不新增硬熔断，原三问护栏照旧） |
| EGM：reviewer not run 不算 clean | `RoundGateStep.ReviewerRunState` | 本期由审核鱼群逐节点消费（§3.11）：任一条金鱼节点未跑 / 失败 → `NotRun`，该轮**不得判 pass**（fail-closed） |

### 3.2 状态语义（确定性规则，写在 `RoundGateSession` 内）

- `3 自验 + verdict=fail`：`SelfAcceptFailStreak++`（旧）、`FailedSelfAccepts++`（旧）；本轮带 `defect_class` 则入账（新类 → Open；已 Fixed 类 → `FindingRepeats++` 并重新 Open；已 Settled 类 → 忽略、不重开）；**只有本轮存在 `introduced` 且 `defect_severity != nit` 的类**才 `ReviewRounds++`（纯 nit / 纯存量不推进轮数）。
- `8 返工`：对 `defect_class` 对应类 `ReworkCount++`；`origin=pre_existing` → 只 `PreExistingFindings++`；**不再清零 `ReviewRounds`**（旧语义照旧）；返工前若同一 `subject` 上一轮已返工过且本轮冒出新类 → `ChurnCount++`。
- `3 自验 + verdict=pass`：所有 Open 类置 Fixed；`ReviewRounds = 0`（纯 nit 附带项直接 Fixed 不阻塞）。
- `7 重新规划`：`ReviewRounds = 0`（新方案重新计轮），账本保留但 Open 类保留供摘要（Settled 不重开）；`ReplanCount` 及既有「>2 次重规划 → 10 求助」照旧。
- `4 用户验收` / `9 降级交付`：仍 Open 的类置 `Settled`（用户接受残留，后续轮次不重开）。
- 熔断优先级不变（`EvaluateFuse` 原顺序），新增两条熔断：`ReviewRounds >= MaxReviewRounds`（3）与 `ChurnCount >= MaxChurn`（1，默认单次即熔断）→ 都**强制 `7 重新规划`**（拍板点 2）。
- 兼容：开关关闭时全部走旧逻辑（逐字旧行为）；`subject` 保留为可选定位细节，不参与熔断计数（只用于 churn 判定）。

### 3.3 工具参数与提示词

- `round_gate` 新增可选参数（旧调用不改也能跑）：
  - `defect_class`（string）：缺陷类别，如「空引用 / 边界 / 契约漂移 / 测试缺口」；可逗号分隔多类；**开关开启时 `8 返工` 必填**（缺失返回 `BuildMissingDefectClassMessage` 同类诱导式报错）。
  - `finding_origin`（string）：`introduced`（默认）| `pre_existing`。
  - `defect_severity`（string）：`blocker` | `major`（**缺省**）| `nit`；可对多类以 `类:severity` 形式标注（如 `boundary:major,nit:doc-typo`）。
- `RoundGateToolHandlers.RoundGateAsync` 解析入 `RoundGateInvocation`（`RoundGatePolicy.BuildInvocation` 同点扩字段，JSON 兜底路径同步）。
- `RoundGatePrompts` 改动：
  - `SelfAccept`（L34–40）：追加「未通过项必须用 `defect_class` 标类别、用 `defect_severity` 标 `blocker/major/nit`；`blocker/major` 的 `evidence` 必须写可核验引用（文件:行 / 需求条目）；存量旧问题标 `finding_origin=pre_existing` 单列，不算本轮不通过依据；纯 nit 不阻塞通过」。
  - `Rework`（L91–96）：把「用 subject 标注缺陷标识」改为「用 `defect_class` 标注缺陷类别，**按类、不按行**，一次修完所有同类实例」。
  - `BuildStateAdvisory(step)`（L166–186）：加一行审查账本摘要「已审 N 轮｜未关闭类：A(major, 返工 x)、B(blocker, 返工 y)｜已 settle：C｜重复 k｜存量 m｜nit j」；`ReviewRounds >= 1` 时加「本轮复审只看新增 diff + 未关闭类」。
  - 新增 `ReviewRounds` 的熔断原因文案：「自验已 N 轮不通过（上限 3）— 退一步重新规划方案，不要继续原地修」；churn 文案：「刚修完 `subject` 又出现新类 — 回退该修复、退一步重新规划」。

### 3.4 开关（只留 2 个：总 + 1 子；其余全部收进内部规则与 YAML 参数）

| 开关 | env | 层级 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `ReviewConvergence` | `JCC_REVIEW_CONVERGENCE` | 总开关 | `true` | `true` | 关 = 整个审查收敛能力关，旧闸门与旧 `/review` 行为逐字不变；**开 = 账本 + 按类计数 + 去重 + `pre_existing` 分流 + 增量复审提示 + `ReviewRounds>=3` 熔断 + 严重度/Settled/clean round/churn + `8 返工` 必填 `defect_class` 一次到位**（这些都属同一套收敛规则，不再拆成 4 个子开关） |
| `ReviewConvergenceWorkflow` | `JCC_REVIEW_CONVERGENCE_WORKFLOW` | 子（父 `ReviewConvergence`） | `true` | `true` | **单入口工作流 + 审核鱼群 + 主机阶段门禁**：`/review`（及 `/security-review`）启动整条流水，每轮派 3 条只读 `verification` 金鱼并行审 → 主代理汇总 → 修复 → 新鱼群复审；未过审核鱼群（或降级金鱼）不能 pass/完成；含提示词零件 `review_workflow` + 自然语言关键词注入；关 = 总开关仍开时只做护栏，`/review` / `/security-review` 保持旧单发行为 |

- **为什么不是 1 个，也不是 6 个**：① 门禁 `Verify-FeatureFlagCatalog.py` 要求新开关必须多级（`parent` 挂总开关，或总开关带至少一个子开关），单独新增 1 个孤立开关会被门禁拒；② 原 6 个（总 + 5 子）会产生 `2^5` 种组合，其中像「严重度开、账本关」这类半开状态没有意义，真正需要独立控制的只有「护栏」与「单入口工作流 + 主机门禁」两段；③ 子开关只为分段落地与回滚留位（P1–P2 先在总开关下验，P3–P5 再在子开关下验），不是给用户日常调节的旋钮。
- 不是开关、但仍可调的**参数**（`params-abstractions.yaml`）：`ReviewWorkflowSession.MaxReviewRounds = 3`、`ReviewWorkflowSession.MaxChurn = 1`、`ReviewWorkflowSession.CleanRoundsToConverge = 2`（沿用既有 `RoundGateSession.MaxDefectReworks=2`）。
- 开关落点：`JccFeatureFlag.cs`（枚举成员 + XML 注释）、`JccFeatureFlags.cs`、`resources/config/feature_flags/flags.yaml`、`resources/config/env_catalog.yaml`；`Sync-CatalogDocs.py` 同步 `docs/reference/params.md`、`env-vars.md`。
- 启动诊断：沿用 `JccFeatureFlag` 启动日志即可；真机验收靠 `[RoundGate]` / `[ReviewFlow]` 日志行 grep。
- 现有可复用机制（已核对代码）：斜杠命令 `ReviewCommand`（`SendMessageStreamAsync` 发一条提示并打印结论）；`RoundGatePolicy` 的 `RequireRoundGate` + `QueryEngine.EvaluateRoundGateStop`「不调闸门就拦截收尾」（`JCC_ROUND_GATE_MAX_REJECT` 限次）；`QueryEngine.ProcessToolResultAsync` 能看到每次工具名 + 参数 + 结果；`KeywordInjectionMiddleware` 的关键词注入；`RoundGateSection` 这种「开关关 → 返回 null」的段落装配模式；`PlanModeManager` 这种会话级模式状态。

### 3.5 架构与合规

- **不新建状态机类型**：审查收敛只是 `RoundGateSession` 的计数与账本扩展，唯一裁决点仍是 `RoundGateSession` / `RoundGatePolicy`（ADR 0164 的「禁止在循环里另写一套判定」不变）；`QueryEngine` 只消费 `RoundGateStep`。工作流阶段（§3.10）也挂在同一 `RoundGateSession` 上，不另写第二套终验判定。
- **不引新流程状态机**（无生命周期迁移表）→ 不动 `state_machines.yaml`。
- **新增 ADR 0261《轮次闸门审查收敛》**（覆盖「按类计数 / 轮数上限 / 单入口工作流 / 审核鱼群并行与汇总 / 复审由主机门禁强制」规则），登记 `resources/jcca/doc_metadata.yaml`（三要素：根因 / 触发条件 / 有效期）；本 TASK 落地后转 implemented。
- 测试只守关键点（ADR 0194）：① 核心业务规则（轮数不随返工清零、3 轮熔断 7、按类计数、Fixed 类重报记 repeat、pre_existing 不计数、**nit 不推进轮数且不挡 pass、Settled 不重开、同 subject 冒新类记 churn 强制 7、未派合规审核鱼群不能 pass/完成、改完没派新鱼群复审不能 pass、任一条金鱼 NotRun 不得算 clean、等待鱼群回抛时允许结束本轮**）；② 对外契约（`round_gate` 新参数、`8 返工` 缺 `defect_class` 的报错、`defect_severity` 缺省 major、`/review` 与 `/security-review` 参数与产出、审查鱼群节点表）；③ 曾出 bug 处（自由 `subject` 换名绕过熔断的回归用例）。不写 getter/setter 测试。

### 3.6 分批与退出判据（ADR 0241 第十三条 + 第四十三条）

| 批 | 内容 | 退出判据 |
|---|---|---|
| P1 账本核心 | `ReviewFinding` + `ReviewFindingLedger`（同目录，`ReviewFinding` 加 `Sources` 来源金鱼列表）+ `RoundGateSession` 计数/熔断（含 severity 分流、Settled/Fixed、churn）+ `RoundGateInvocation` 三字段解析 + `params-abstractions.yaml` 的 `MaxReviewRounds` / `MaxChurn` / `CleanRoundsToConverge` | 编译 0 警告；`RoundGateSessionTests` / `RoundGatePolicyTests` 新用例全绿；开关关时旧用例全绿 |
| P2 工具面 + 提示词 | `RoundGateToolHandlers` 新参数（`defect_class` / `finding_origin` / `defect_severity`）+ 必填校验报错；`RoundGatePrompts`（SelfAccept / Rework / 新报错 / 账本摘要 / 引用要求）；审查包/汇总格式（先「我的理解：目标 + 改动摘要」再 findings，含 类/严重度/文件:行 引用、`Sources` 汇总格式）；`RoundGateStep` 加账本快照字段与 `ReviewerRunState`（按节点） | `RoundGateToolHandlersTests` 通过；提示词开/关文本断言通过 |
| P3 单入口 + 审核鱼群 + 主机必然调用 | ① `ReviewWorkflowSession`（挂在 `RoundGateSession` 扩展，字段：`Active` / `Phase`（AwaitingReviewDispatch / AwaitingReviewResults / ReviewAggregate / AwaitingFix / AwaitingReReviewDispatch / CleanPending / Converged / Stopped）/ `ReviewStandard`（代码/安全）/ `ReviewerMode`（ThreeFish 3 条金鱼 / OneFish 1 条金鱼，由启动参数或关键词解析写入，会话内固定）/ `PendingSwarmId` / `FishRuns`（按节点 completed/NotRun；OneFish 档记单节点 `goldfish`）/ `NeedsReReview` / `LastReviewerRun` / `CleanRounds`）；② `ReviewSchoolSpec`（每标准 3 个必需节点 id + objective/verification 模板 + constraints，全 `variant=verification`；另备 OneFish 档的单份合并审查包模板）；③ `ReviewCommand` 与 `SecurityReviewCommand` 同改：命令层只做参数/上下文/成本档位解析（`--fish 3` 默认 | `--fish 1`；裸 `/review` 交互在范围三选一后再问一问成本档位）→ 调 `IReviewWorkflowService.StartAsync(scope, standard, reviewerMode)` 建会话状态 + 发种子提示；自然语言命中由 `KeywordInjectionMiddleware` 解析档位并启动会话；④ `QueryEngine.ProcessToolResultAsync` 观测：两档都校验 `swarm_spawn` / `swarm_batch` 提交的节点集合：`ThreeFish` = 3 个必需节点全齐（code：correctness/contract/tests；security：authz/input/secrets），`OneFish` = 恰好 1 个节点 `goldfish`；全 `variant=verification`、无写边界 → `ReviewDispatchSubmitted(swarmId)` → 允许结束本轮等回抛；`ISwarmService` 快照 + 鱼群回抛报告：全部必需节点 completed → `ReviewerCompleted`，任一 failed/interrupted/blocked → 该节点 `NotRun`（`swarm_control(replace)` 补一条金鱼后 completed 才补齐）；两档正常路径都只认合规鱼群回抛，单发 `agent(verification)` 不算（仅 `SwarmFormation` 关/shadow 环境不可用时降级 `single-fallback`）；写工具成功 → `NeedsReReview=true`；⑤ `QueryEngine.EvaluateRoundGateStop` 扩展：`PendingSwarmId != null` 放行收尾（等异步回抛）；`Phase` 处于派发/汇总/改后未复审 → 拦截收尾并注入下一步强制提示（含当前档位，沿用拦截上限）；`3 自验 pass` / `5 完成` 只在 `LastReviewerRun==Completed && NeedsReReview==false`（`5 完成` 还需 Converged/Stopped）；⑥ 汇总规则：`ThreeFish` 档按 `类+文件:行` 合并、severity 取最高、origin 任一 introduced 则 introduced、`Sources` 记录金鱼 id；`OneFish` 档单份直接用、`Sources=[goldfish]`；汇总结果入 `round_gate` 账本（每轮记 `ReviewerMode`） | `ReviewWorkflowSessionTests` + `QueryEngineReviewWorkflowTests` + `ReviewSchoolSpecTests` 全绿（见 §5 验收点 3）；开关关时 `/review`、`/security-review` 旧行为全绿 |
| P4 提示词零件装配 + 自然语言入口 | ① 新静态段 `review_workflow`（`resources/prompts/sections/workflow/review_workflow.yml` + `ReviewWorkflowSection.cs`，开关关或非工作流场景返回 null，与 `RoundGateSection` 同模式）；登记 `sections.yaml` 与 `assembly_plans.yaml`（排在 `round_gate` 相邻）；② 写清审核鱼群用法：`swarm_spawn` 一次提交 3 条只读 `verification` 金鱼（维度表）、提交后结束本轮等回抛、禁止单发 `agent` 或同上下文自审顶替（降级路径除外）、每轮新鱼群不复用旧金鱼、1 条与 3 条只是节点数不同、汇总规则；③ 关键词注入与档位解析：登记「审核这个 PR / 审查 PR / review this pr / 看下这个 PR」→ 注入同一段 `review_workflow`（走 `KeywordInjectionMiddleware`，不新增命令），同时解析成本档位词（「一条金鱼 / 一条 / 省成本 / 省钱」→ `OneFish`；「三条金鱼 / 鱼群」→ `ThreeFish`；未提 → `ThreeFish`）并启动会话；④ `agent_tool.yml` 补「单金鱼必须显式 `subagent_type=verification`；省略 = fork 继承上下文，不算金鱼」；⑤ 动态阶段提醒：`BuildStateAdvisory` 增一行审查工作流状态（当前档位 / 当前阶段 / 必须做的下一步 / 账本摘要 / 剩余轮数 / 鱼群节点完成情况） | 提示词快照更新且开关关时逐字不变；关键词单测通过；装配清单门禁通过；`ReviewWorkflow` 段开/关文本断言通过 |
| P5 开关 + 指标 + 文档 | 2 个开关（总 `ReviewConvergence` + 子 `ReviewConvergenceWorkflow`；枚举 / 门面 / flags.yaml / env_catalog.yaml；复用现有 `SwarmFormation`，不新增鱼群开关）、`[ReviewFlow]` 日志字段（phase / round / reviewer / fish=completed×3|completed×1|not_run / clean_rounds / decision）、ADR 0261 + doc_metadata 登记、`Sync-CatalogDocs.py` 同步 | `Verify-FeatureFlagCatalog.py` 通过；`Verify-JccaRegulation.py` 通过；`Build-AllDomains.ps1` 通过 |
| P6 真机二值验收 | ① 护栏臂：同一 mock 输入「3 自验 fail → 8 返工」×3；② 工作流臂（开 `SwarmFormation` 且 `SwarmFormationShadow=false`）：同一 mock PR 输入 `/review 123`（3 条金鱼默认）、`/review 123 --fish 1`（1 条金鱼档）与自然语言一句，跑 §3.11 的 6 类脚本（正常 3 轮收敛（3 条金鱼）/ 1 条金鱼档 2 轮收敛 / 3 轮熔断 / 金鱼失败 replace / 跳过复审反例 / 档位不符反例）；③ 关臂：`JCC_REVIEW_CONVERGENCE=0` 同一输入走旧 `/review` 单发；留原样输出/日志 | 关 = 旧 `/review` 单发 + 旧闸门；开 = 一条命令自动跑完「3 条金鱼鱼群并行审（或 1 条金鱼鱼群审）→ 汇总 → 按类修 → 新鱼群/新金鱼复审 → 连续 2 clean → 收敛报告」；跳过复审或档位不符被拦回；原样证据写入本 TASK |

### 3.7 四列验收表（落地态）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ReviewFindingLedger` + `ReviewFinding`（按类/状态 Open·Fixed·Settled/重复/存量/严重度/churn/`Sources` 来源金鱼） | `RoundGateSession.Record` / `EvaluateFuse` | 是 | 是（`ReviewFindingLedgerTests` 7 用例；`Brain.Other.Tests` 153 通过） |
| `RoundGateInvocation` 新增 `DefectClass` / `FindingOrigin` / `DefectSeverity` | `RoundGatePolicy.BuildInvocation`、`RoundGateToolHandlers` | 是 | 是（`RoundGateToolHandlersTests` 32 通过，非法 origin/severity 诱导报错） |
| `ReviewRounds` 计数与 `>=3 → 7 重新规划` 熔断 + churn 熔断 | `RoundGateSession.ApplyTransition` / `EvaluateFuse` / `Recommend` | 是 | 是（`ReviewConvergenceSessionTests.ThreeFailRounds_FusesToReplan` / `SameSubjectNewClassAfterRework_CountsChurn_AndFusesToReplan`；旧 RoundGate 121 用例全绿） |
| clean round 判定（本轮鱼群全部必需节点 completed 且无未 settled 的 blocker/major 才 pass） | `RoundGateSession.ApplyTransition`（`3 自验`） | 是 | 是（`ReviewWorkflowSessionTests.FullConvergence_TwoCleanRounds_ThenDoneAllowed`、`FailRound...`、`NitOnlyFailure...`） |
| `ReviewerRunState` 按金鱼节点（completed / not run ≠ clean；replace 补一条金鱼） | `RoundGateSession` + `QueryEngine.ProcessToolResultAsync` 观测 `swarm_spawn`/`swarm_control` 与 `ISwarmService` 回抛 | 是 | 是（`ReviewWorkflowSessionTests.ObserveSwarmNodes_ReplacedNode...` / `NotAllCompleted...` / `SingleFallback...`） |
| `ReviewWorkflowSession` 阶段机（Phase / PendingSwarmId / FishRuns / NeedsReReview / CleanRounds / Converged / Stopped） | `RoundGateSession` 扩展、`QueryEngine.CreateRoundGateSession` / `EvaluateRoundGateStop` | 是 | 是（`ReviewWorkflowSessionTests`、`ReviewConvergenceSessionTests`） |
| `ReviewSchoolSpec` 审查鱼群节点表（ThreeFish：code correctness/contract/tests、security authz/input/secrets；OneFish：单节点 `goldfish`；全 `variant=verification`、无 depends_on） | `swarm_spawn` 参数（主代理调用，主机 `QueryEngine.HandleReviewSwarmSpawnAsync` 按表校验） | 是 | 是（`ReviewSchoolSpecTests` 7 用例） |
| 成本档位 `ReviewerMode`（ThreeFish = 3 条金鱼（默认） / OneFish = 1 条金鱼（省成本）） | `ReviewCommand` / `SecurityReviewCommand` 的 `--fish 3` / `--fish 1` 与交互第二问；`KeywordInjectionMiddleware` 档位词解析；`ReviewWorkflowSession.Mode` | 是 | 部分（`TryParseFishCount`/`TryDetectModeFromText` 单测 + 真机 `slash_schema` 显示 `fish` 参数；TUI 交互弹窗第二问未真机点击） |
| 主机汇总/入账（severity 取最高、去重、`Sources`、NotRun fail-closed） | `ReviewFindingLedger`（去重/严重度取高/来源合并）+ `review_workflow.yml` 汇总规则提示词 + `RoundGateSession.Record`（`round_gate(..., sources=...)` 由 `RoundGatePolicy` 解析入账） | 是（账本机械合并；金鱼自由文本由主代理按提示词汇总，主机不解析自然语言；来源金鱼 id 经 `sources` 参数真正写入账本并跨查询保留） | 是（账本合并/策略解析/工具 echo/跨查询 Sources 单测通过；用户确认无需真实 LLM 端到端） |
| `/review` 单入口工作流启动器（本地变更 / PR / 取消 → 第二问档位 → 种子提示）；`/security-review` 复用同引擎 | `ReviewCommand`、`SecurityReviewCommand`、`ReviewWorkflowRegistry` → `ChatService.SendMessageStreamAsync` | 是 | 是（`BuildSeedPrompt` 单测 + 真机 `slash_schema` + `/review` 入口参数/档位解析；用户确认无需真实 LLM 对话跑批；命令失败/取消会清理工作流） |
| 主机强制门禁：未派合规鱼群 / 改完未派新鱼群复审 / 失败未修不得空转复审 / 失败金鱼必须 replace → 拦收尾并注入强制提示；仅运行中待回抛放行 | `QueryEngine.CreateRoundGateSession` / `ObserveReviewToolResultAsync`（含 `swarm_delete` 终止）/ `RoundGateSession.EvaluateStop` / `ReviewWorkflowSession` 跨查询持久化账本与计数 | 是 | 是（会话层 161 项 + QueryEngine 集成测试验证 `RequireRoundGate=false` 时工作流仍强制门禁；全仓编译 0 警告；用户确认无需真实 LLM 多轮） |
| 提示词零件 `review_workflow` 段 + 装配清单 + 关键词注入 | `resources/prompts/sections/workflow/review_workflow.yml`、`sections.yaml`、`KeywordInjectionMiddleware`、`ReviewWorkflowSection`、`agent_tool.yml` | 是 | 是（`Brain.Prompts.Tests` 265 通过；真机 `jcc prompt --section review_workflow` 关=空 / 开=1964 字符，见 §7） |
| 2 个开关：总 `ReviewConvergence` + 子 `ReviewConvergenceWorkflow` | `JccFeatureFlag` / `JccFeatureFlags` / `flags.yaml` | 是 | 是（`Verify-FeatureFlagCatalog.py` 通过；真机 关/开/子关 三态输出对比见 §7） |
| 审查收敛 + 工作流指标日志 | `QueryEngine.ProcessToolResultAsync` 的 `[RoundGate]` / `[ReviewFlow]` 日志 + `Diag` | 是 | 是（代码路径 `[ReviewFlow]` 覆盖 dispatch/write/replace/stop/同步节点；编译通过；真实多轮日志按用户决定不跑 LLM） |
| ADR 0261 与 doc_metadata 登记 | `docs/implemented/adr/architecture/0261-review-loop-convergence-guard.md`、`resources/jcca/doc_metadata.yaml` | 是 | 是（`Verify-DocMetadata.py --check-index` 通过） |

### 3.8 候选路线对比（拍板点 1）

| 路线 | 做法 | 工作量 | 结论 |
|---|---|---|---|
| **A（推荐，按你最新要求）** | 接进既有轮次闸门 `3 自验 → 8 返工` 闭环 **+ 把 `/review` 升级成唯一入口**：一句话或一条 `/review` 命令，主代理按工作流自动跑完「**审核鱼群（3 条只读 verification 金鱼并行审不同维度）** → 汇总入账 → 按类修复 → 新鱼群复审 → 连续 2 clean 收敛」；主机阶段门禁保证必然调用 | 中：6 批（P1–P6），约 2–3 个工作日；`RoundGateSession` 扩展 + `ReviewWorkflowSession` + `ReviewSchoolSpec` + `ReviewCommand` / `SecurityReviewCommand` + `QueryEngine` 观测/门禁 + 提示词段 + 测试 + 1 ADR | **推荐**：用户只记一个入口；鱼群只做只读并行审核（复用现有 `SwarmFormation` 的 `verification` 金鱼），汇总与修复归主代理；不加 `/egm-*` 式多命令 |
| B | 只做自然语言入口（不改 `/review`，仅靠提示词/关键词注入让主代理自己起流程） | 小 | 不够：没有确定性的 `/review` 命令入口，且无主机门禁时模型可以只口头审、不派鱼群 |
| C | EGM 式多命令（`/review-start`、`/review-fix`、`/review-loop`…），或用鱼群做并行写代码 worker | 大 | 不采用：命令多、太重；写代码鱼群需要 worktree 与边界隔离，与「一个主代理管一条审查流、修复归主代理」不符 |

### 3.9 Google EGM（大象金鱼）融合取舍

| EGM 可取之处 | 本期是否融进 TASK382 | 怎么融 / 为什么不融 |
|---|---|---|
| 严重度分流（Blocker / Major / Nit；Nit 不挡 clean） | ✅ 本期（P1–P2） | `defect_severity`（缺省 major）；只有 blocker / major 推进 `ReviewRounds`、触发返工；nit 只入账 |
| Settled / Fixed 语义 + 稳定 finding id | ✅ 本期（P1） | 账本状态 `Open / Fixed / Settled`；Settled 不重开、Fixed 复现重开并记 repeat；id = 归一化类名 + 首轮 |
| Clean round 判定 | ✅ 本期（P1） | `3 自验 verdict=pass` 判定条件 =「无未 settled 的 blocker / major」 |
| Churn 检测 | ✅ 本期（P1） | 同一 `subject` 返工后下一轮冒出新类 → `ChurnCount++` → 立即强制 `7 重新规划` |
| 可核验引用（Blocker / Major 必带文件 + 标题 / 引文） | ✅ 本期（P2，提示词） | `blocker / major` 的 `evidence` 要求 文件:行 / 需求条目；空引用记 `uncited` 计数，不新增硬熔断 |
| Failed reviewer 记 not run、不算零 finding | ✅ 本期（P3） | 主机逐条观测审核金鱼：全部 `completed` → `ReviewerCompleted`；任一 `failed / interrupted / blocked / 没派 / 被取消` → 该条金鱼 `NotRun`，本轮不得计 clean（`3 自验 pass` 与 `5 完成` 均不通过，fail-closed）；可用 `swarm_control(action=replace)` 同边界补一条新金鱼重跑该维度 |
| 零上下文「金鱼复审」→ **审核鱼群**（详见 §3.11；每条金鱼 fresh、只读、只拿自己的任务包） | ✅ 本期核心（P3–P4） | 每轮审核派 **1 个审核鱼群**（`swarm_spawn` / `swarm_batch`，1–6 节点，默认 3 条，节点 `variant="verification"` 只读、不建 worktree、不可派发），各条金鱼并行审不同维度（见 §3.11 维度表）；只给「PR/需求 + 本轮 diff + 变更文件 + 本维度审查标准 + 审查包格式」，不给对话历史；**每次修复后必须派新鱼群（新 `swarm_id`、新金鱼）**复审，不复用上一轮金鱼；审核鱼群不可用（`SwarmFormation` 关 / shadow 模式）时降级为单条 `agent(subagent_type="verification")` 金鱼并按日志 `reviewer=single-fallback` 记录 |
| 理解复述测试（金鱼先复述，复述错 = 范围/需求失真） | ✅ 本期（P2/P4） | 审查包第一段固定要求「我的理解：PR 目标 + 改动摘要（≤5 行）」再给 findings；由审核鱼群中 `correctness` 金鱼（主评审金鱼）负责输出该段；主代理发现复述与需求/PR 说明不一致 → 先澄清范围再评审（不单独加阶段、不加命令） |
| Clean round 收敛：连续 clean 才算收敛 + cap | ✅ 本期（P1/P3） | `CleanRoundsToConverge = 2`（参数，可设 1）；一轮 review 无未 settled 的 blocker/major → `CleanRounds++`；连续 2 个 clean → `Converged`；cap 5（`MaxReviewRounds=3` 失败轮 + clean 2 轮共用总轮预算，实施时用同一 `ReviewRounds` 计） |
| 5 阶段 + 9 个 reviewer 角色 + 6 个头脑风暴视角 | ⛔ 不搬 | 那是设计文档评审工具，不是「改完再查」的收敛护栏；搬进来等于多命令、多角色、重量级 |
| Drift report（文档↔代码漂移定期巡检） | ⛔ 不纳入 | 不是延期：它是文档巡检产品，不属于「审核 PR」这条闭环，本次不排期 |

**一句话取舍**：把 EGM 的「账本语义」（严重度 / Settled / Fixed / clean round / churn / 引用 / not run）和「零上下文金鱼」都收进本期，但**不给用户加任何 EGM 式命令**——全部藏在 `/review` 这一条命令和主代理内部工作流里。

### 3.10 单入口工作流：一句话 / 一条 `/review` 跑完全程（你对「轻松」的要求）

**用户体验（只记两个动作，二选一；成本档位可选）**

- 输入 `/review`（先弹现有三选一：审查本地变更 / 审查 Pull Request / 取消；再弹一问**鱼群规模**：🐟🐟🐟 3 条金鱼（默认，更快更全，≈3 倍审核 token）/ 🐟 1 条金鱼（省成本，单线程审完））；也可一步到位：`/review 123 --fish 3` 或 `/review 123 --fish 1`（不加参数默认 3 条金鱼）；`/security-review` 同样支持 `--fish 3` / `--fish 1`。
- 或直接对主代理说：「审核这个 PR」「帮我审一下 123」「看下当前改动」；想省钱就说「用一条金鱼审这个 PR」「省成本审一下」，想快就说「用三条金鱼审这个 PR」「鱼群审一下」。
- 之后不用再敲任何命令：主代理按你选的金鱼条数派出 **1 个审核鱼群**（3 条或 1 条，都是同一种只读金鱼，底层同一个 swarm 机制），自动跑完「审查 →（3 条时）汇总 → 按类修 → 新鱼群复审 → 结论」（修了什么、还剩什么、为什么停、这次用的是 3 条还是 1 条金鱼）。

**工作流阶段（一个主代理指挥；每轮审核由新开的审核鱼群完成：默认 3 条金鱼，省钱档 1 条金鱼；鱼群只读、不写代码）**

```mermaid
stateDiagram-v2
    [*] --> AwaitingReviewDispatch: 入口 /review [pr]（--fish 3 默认 | --fish 1）或 自然语言命中
    AwaitingReviewDispatch --> AwaitingReviewResults: 主代理派审核鱼群（1 个 swarm：3 节点 或 1 节点 goldfish）→ 本轮结束等回抛
    AwaitingReviewResults --> ReviewAggregate: 鱼群终态回抛（节点全部 completed）
    AwaitingReviewResults --> AwaitingReplace: 有金鱼 failed 且其余节点已终态 → 不得借待回抛逃逸收尾
    AwaitingReplace --> ReviewAggregate: swarm_control(replace) 补同维度金鱼并 completed
    ReviewAggregate --> AwaitingFix: 汇总有 blocker/major → round_gate 3 自验 fail + 8 返工
    ReviewAggregate --> Converged: 汇总无 blocker/major → round_gate 3 自验 pass 且连续 CleanRoundsToConverge 个 clean
    ReviewAggregate --> AwaitingReReviewDispatch: 3 自验 pass 但还差 clean（NeedsReReview=true）
    AwaitingFix --> AwaitingReReviewDispatch: 主代理按类修改文件成功（写工具 → NeedsReReview=true）
    AwaitingReReviewDispatch --> AwaitingReviewResults: 派新鱼群（新 swarm_id + 新金鱼，只看增量 + 未关闭类）
    AwaitingReviewDispatch --> Stopped: ReviewRounds>=3 或 churn 或拦截至上限
    AwaitingFix --> Stopped: 同上
    Converged --> [*]: round_gate 5 完成 → 输出审查报告
    Stopped --> [*]: 按拍板 2 转 7 重新规划 或 10 求助 / 报告停因
```

**命名约定（本任务统一口径）**：对外（交互文案、`review_workflow` 提示段、账本、日志、报告、ADR）只出现 **金鱼 / 鱼群**——`1 条金鱼` = 1 节点鱼群，`3 条金鱼` = 3 节点鱼群，只是条数不同；对内底层仍复用现有 `SwarmFormation`（工具名 `swarm_spawn` / `swarm_batch` / `swarm_control`，其文档把只读验证节点叫 `verification`），**映射关系：鱼群 = 1 个 review swarm；金鱼 = 其中 1 个 `variant="verification"` 只读节点**。不新增 `fish_*` 工具。

**「让主代理必然调用」的三层模块装配（软 + 硬 + 兜底）**

| 层 | 做什么 | 复用/落点 | 为什么是「必然」 |
|---|---|---|---|
| 软：提示词零件装配 | 新增段落 `review_workflow`：写明「用户要求审查 PR/变更 → 走工作流：先 `swarm_spawn` 派审核鱼群（`ThreeFish`：3 个节点 correctness / contract / tests；`OneFish`：1 个节点 goldfish；全部 `variant=verification`）→ 等鱼群回抛 → 汇总写 `round_gate` → 按类修 → 再派新鱼群复审 → 连续 2 个 clean 才结束；提交鱼群后按编队规则先结束本轮，禁止 await/poll，禁止用单发 `agent` 或同上下文自审顶替鱼群（除非鱼群运行环境不可用时的显式降级）」；在 `agent_tool.yml` 补「单金鱼必须显式 `subagent_type=verification`，省略 = fork 继承上下文不算金鱼」 | `resources/prompts/sections/workflow/review_workflow.yml` + `ReviewWorkflowSection.cs`（开关关/非工作流返回 null，仿 `RoundGateSection`）；登记 `sections.yaml`；`assembly_plans.yaml` 排在 `round_gate` 相邻；`agent_tool.yml` | 让主代理一开始就知道规则、每轮被动态提示（当前档位/规模 + 账本摘要 + 当前阶段 + 下一步必须做什么，仿 `RoundGatePrompts.BuildStateAdvisory`） |
| 硬：主机阶段门禁（关键） | `QueryEngine.ProcessToolResultAsync` 已经能拿到每次 `ToolName + 参数 + ToolResult`：① 观测 `swarm_spawn` / `swarm_batch` 提交：按 `ReviewerMode` + `ReviewStandard` 校验本轮鱼群——`ThreeFish` 节点集合全齐（code：`correctness` / `contract` / `tests`；security：`authz` / `input` / `secrets`），`OneFish` 恰好 1 个节点 `goldfish`；全部 `variant="verification"`、无写边界 → 记 `ReviewDispatchSubmitted(swarmId)`、`Phase=AwaitingReviewResults`、`PendingSwarmId=swarmId`；不合规提交不算数并回提示重提（例如 `OneFish` 交了 3 个节点、`ThreeFish` 少一个维度）；② 观测鱼群终态回抛（`ISwarmService` 快照 + 回抛报告）：所有节点 `completed` → `ReviewerCompleted`；任一 `failed / interrupted / blocked` → 该节点 `NotRun`（可用 `swarm_control(action=replace)` 同边界补一条新金鱼，新金鱼完成才算齐）；`SwarmFormation` 关闭或 shadow 模式（鱼群没真跑）→ 不计 `completed`（仅此时允许降级 `single-fallback`：单条 `agent(subagent_type="verification")` 成功，日志 `reviewer=single-fallback`，报告注明）；③ 观测写工具（FileEdit/FileWrite/NotebookEdit 等）成功 → `NeedsReReview=true`；④ `QueryEngine.EvaluateRoundGateStop` 扩展：`PendingSwarmId != null` 时**允许结束本轮**（等异步回抛，符合 `formation.yml`「提交后立即结束本轮，禁止 await/poll」）；`Phase ∈ {AwaitingReviewDispatch, AwaitingReReviewDispatch, ReviewAggregate}` 或 `NeedsReReview==true && PendingSwarmId==null` → **拦截收尾**并注入下一步强制提示（含当前鱼群规模，同 `RequireRoundGate` 的拦截机制，`JCC_ROUND_GATE_MAX_REJECT` 限次）；⑤ `RoundGateSession` 拒绝 `3 自验 pass` / `5 完成` 直到 `LastReviewerRun==Completed && NeedsReReview==false`（`5 完成` 还要 `Converged` 或 `Stopped`）；⑥ 拒绝同上下文自审顶替：没有合规鱼群 completed（或环境降级的 `single-fallback` 成功）不算 `ReviewerCompleted`；鱼群环境可用时，单发 `agent(verification)` 不算（`OneFish` 也必须走 1 节点鱼群） | `RoundGateSession` 扩展（`ReviewWorkflowSession` 阶段字段 + `ReviewerMode`）+ `QueryEngine.ProcessToolResultAsync` + `QueryEngine.EvaluateRoundGateStop` + `ReviewCommand` / `SecurityReviewCommand` + `ISwarmService`（只读快照） | **模型不按你选的鱼群规模完成审查就收不了尾、改完文件不派新鱼群复审也收不了尾**（被拦截并强制续跑），不靠模型自觉；与 `round_gate` 是同一条已验证的机制（`RequireRoundGate` 已能拦「不调闸门就收尾」） |
| 兜底：自然语言关键词注入 | 用户不敲 `/review` 时说「审核这个 PR / 审查 PR / 看下这个 PR」→ `KeywordInjectionMiddleware` 命中关键词 → 注入 `review_workflow` 段落（同 `RoundGateSection` 正文），主代理立即看到工作流协议并启动；动态关键词配置 `~/.jcc/keyword-sections.yml` 也可配 | 关键词表（`UserPromptKeywordAnalyzer` 生成链）+ `KeywordInjectionMiddleware`（已有） | 自然语言入口不依赖模型「猜」；即使没命中关键词，静态段里的路由规则仍会引导主代理走工作流 |

**入口命令改造（`ReviewCommand` 为唯一用户入口；`SecurityReviewCommand` 复用同一引擎）**

- 保留现有参数与交互：`/review`（本地变更 / PR / 取消三选一）、`/review 123`（指定 PR）、错误输入报错不变；新增可选成本参数 `--fish 3`（默认）/ `--fish 1`（裸 `/review` 的交互流程在选完范围后追加一问「成本：🐟🐟🐟 3 条金鱼 还是 🐟 1 条金鱼？」；带 PR 号的直接调用不追问，默认 `--fish 3`，要省成本加 `--fish 1`）。
- 选完之后**不再只发「你是代码审查员…」一条提示就结束**：改为调用 `IReviewWorkflowService.StartAsync(scope: 本地变更 | PR n, standard: Code, reviewerMode: ThreeFish | OneFish)` → 建立会话级 `ReviewWorkflowSession`（`Active=true`、`Phase=AwaitingReviewDispatch`、`ReviewerMode`、账本清零），然后 `ChatService.SendMessageStreamAsync(种子提示)`；种子提示只写「本次审查范围（`git diff` / `gh pr diff n`）+ 成本档位（3 条金鱼 / 1 条金鱼）+ 按 `review_workflow` 工作流执行」。
- `SecurityReviewCommand` 同一次完成：不再用 `SendMessageAsync` 单发一次性安全审查提示；改为同一 `IReviewWorkflowService.StartAsync(scope: 当前分支变更, standard: Security, reviewerMode: ThreeFish | OneFish)`（`--fish 3` 默认：authz / input / secrets 3 个节点；`--fish 1`：1 节点 `goldfish`，同一安全标准合并成一份审查包），同样受主机门禁约束。
- 自然语言入口：关键词命中时由 `KeywordInjectionMiddleware` 同步启动会话（`scope=本地变更`、`standard=Code`），并按触发词解析 `ReviewerMode`：「一条金鱼 / 一条 / 单条 / 省成本 / 省钱」→ `OneFish`；「三条金鱼 / 三条 / 鱼群 / 全量」→ `ThreeFish`；未指定 → 默认 `ThreeFish`。注入的 `review_workflow` 段里写明当前档位（鱼群规模）。
- 对模型无感：主代理只看到一条用户消息；后续阶段全由主机状态机 + 提示词 + 已有的 `swarm_*` / `agent` / `round_gate` 工具驱动。
- 不加子命令（不设 `/review status`、`/review-loop` 等）：用户只看最终报告；档位一次选定，本轮内固定（想换档重开 `/review --fish 1` 或 `--fish 3`）。

**一次完整 run 长什么样（主线）**

1. 用户：`/review 123`（可选 `--fish 3` 默认 / `--fish 1`；或说「审核这个 PR」「用一条金鱼审这个 PR」；安全审查用 `/security-review`）。
2. 主机：建 `ReviewWorkflowSession`（含 `ReviewStandard` 与 `ReviewerMode`）；种子提示带 PR 号 / 本地变更 + 档位。
3. 主代理按鱼群规模派审（**两档都走同一个 `swarm_spawn`**，只是节点数不同）：
   - `ThreeFish`：`gh pr diff 123`（只读）→ `swarm_spawn` 提交审核鱼群 3 个互不依赖的节点（`correctness` / `contract` / `tests`，均 `variant="verification"`、只读、无 `depends_on` → 并行）；
   - `OneFish`：`gh pr diff 123`（只读）→ `swarm_spawn` 提交审核鱼群 1 个节点 `goldfish`（`variant="verification"`、只读；一份合并本审查标准三个维度的审查包）；
   - 两种规模都按编队规则结束本轮，回一句「已启动审核鱼群（3 条金鱼 / 1 条金鱼）…」；主机记 `PendingSwarmId`，等回抛（不 await/poll）。
4. 鱼群回抛 → 主代理汇总入账：
   - `ThreeFish`：汇总 3 份报告（去重、严重度取最高、来源合并；`correctness` 金鱼先给「我的理解：PR 目标 + 改动摘要（≤5 行）」再给 findings）→ 聚合结果写入 `round_gate(choice=3, verdict=fail, defect_class=类:severity …)`；
   - `OneFish`：1 份报告（节点 `goldfish`，先「我的理解」再 findings）直接写入 `round_gate(choice=3, …)`（`Sources=[goldfish]`）。
   - 若有 blocker/major → `8 返工` 按类修（写工具成功 → `NeedsReReview=true`）。
5. 修完 → **必须按同一鱼群规模派新一轮复审**（新鱼群、新 `swarm_id`、新 3 条或 1 条金鱼，不复用上一轮金鱼），只给「新增 diff + 未关闭类 + 上轮已修类」→ clean → `3 自验 pass`（`NeedsReReview=false`）→ `CleanRounds=1`。
6. 若 `CleanRoundsToConverge=2`：按同一规模再派一轮确认（只看当前变更）→ clean → `CleanRounds=2` → `Converged` → 主代理 `5 完成` 输出报告：鱼群规模（3 条 / 1 条金鱼）、轮数、每轮各维度发现（按类）、已修、剩余 nit、是否 `pre_existing`、每轮鱼群 id / 金鱼节点 id 清单、是否发生 `single-fallback`。
7. 若第 3 轮失败 / churn：主机熔断 → 按拍板 2 转 `7 重新规划` 或 `10 求助`，并输出停因。

**明确不做（一次性交付，不留尾巴；下面都是设计上不属本闭环，不是延期）**

- 不新增 `/review-start`、`/review-fix`、`/review-loop` 等命令；不要求用户记 8 个命令。
- 鱼群只用于**只读并行审核**（`variant="verification"` 金鱼，1–6 条，默认 3 条）；不派写代码的 `code` 变体节点——修复仍由主代理做；不搞多写 worker 并发。
- EGM 的 5 阶段、9 个 reviewer、6 个头脑风暴视角不搬（那是设计文档评审）；Drift report 不做（文档↔代码漂移巡检，不属「审核 PR」）。
- 不做 Goal 循环的轮次上限（TASK347 已明确只设预算闸）。

**新增文件/改动面（按批）**

| 文件 | 类型 | 批 |
|---|---|---|
| `modules/abstractions/abstractions_utils/core/misc/ReviewWorkflowSession.cs`（或并入 `RoundGateSession` 同目录；含阶段机、账本引用、`ReviewStandard`、`ReviewerMode`（ThreeFish/OneFish）、`PendingSwarmId`、`RequiredNodes`、`FishRuns` 状态、`Sources` 汇总来源） | 新 | P1/P3 |
| `modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs`（`ProcessToolResultAsync` 观测 swarm_*/agent/写工具结果 + 鱼群回抛续跑；按 `ReviewerMode` 判定 `ReviewerCompleted`） | 改 | P3 |
| `modules/cognition/brain_query/query2/token_budget/core/QueryEngine.LoopIntervention.cs`（`EvaluateRoundGateStop` 扩展：等待鱼群时放行结束，缺派/缺复审/档位不符时拦收尾） | 改 | P3 |
| `modules/composition/slash/hands/code/ReviewCommand.cs`、`SecurityReviewCommand.cs`（工作流启动器 + `--fish 3`/`--fish 1` 参数 + 裸 `/review` 交互第二问） | 改 | P3 |
| `modules/abstractions/abstractions_utils/core/misc/ReviewSchoolSpec.cs`（审查鱼群节点表：维度 id / objective / verification 模板 / 审查包格式；OneFish 档的单份合并审查包模板） | 新 | P3 |
| `resources/prompts/sections/workflow/review_workflow.yml` + `modules/cognition/prompts/sections/workflow/ReviewWorkflowSection.cs` | 新 | P4 |
| `resources/prompts/sections.yaml`、`resources/prompts/assembly_plans.yaml`、`resources/prompts/sections/agent/agent_tool.yml` | 改 | P4 |
| `modules/abstractions/abstractions_utils/core/misc/RoundGatePrompts.cs`（工作流动态状态行（含当前档位）+ 审查包/汇总格式） | 改 | P2/P4 |
| `resources/config/feature_flags/flags.yaml`、`env_catalog.yaml`、`JccFeatureFlag.cs`、`JccFeatureFlags.cs`、`params-abstractions.yaml` | 改 | P5 |
| `docs/implemented/adr/architecture/0261-*.md`、`resources/jcca/doc_metadata.yaml` | 新/改 | P5 |

> 说明：`ReviewWorkflowSession` 阶段机属于 `RoundGateSession` 的扩展字段/方法（不走新的流程状态机文件）；`state_machines.yaml` 不新增条目。复用现有 `SwarmFormation` 开关（真机验收时设 `JCC_SWARM_FORMATION=1` 且 `SwarmFormationShadow=false`——shadow 默认 true 只校验不真跑；不新增鱼群开关）。

### 3.11 鱼群并行审核 + 多轮验收（按你最新要求）

**为什么叫鱼群、为什么合适**：审核是**只读、可切维度、彼此不依赖**的活——正好适合鱼群形态（底层 `formation.yml`：只读核对用 `variant="verification"` 的只读验证节点，1–6 个节点、无 `depends_on` 即并行；审查语境把每个只读节点叫 **1 条金鱼**，1 个 review swarm 叫 **1 个审核鱼群**）。**「1 条金鱼」和「3 条金鱼」是同一种鱼群，只是节点数不同**：都由主代理一次 `swarm_spawn` 提交，都等异步回抛，都走同一套主机门禁。主代理仍是唯一指挥：取 diff → 组任务包 → `swarm_spawn` 一次提交 → 鱼群跑 → 回抛 → 汇总（1 条直接入账，3 条机械合并）。

**审核鱼群编成（全部只读 `variant="verification"`）**

| 标准 | 档位 | 节点 id | 审什么（objective 要点） | verification（节点验收标准） |
|---|---|---|---|---|
| 代码审查（`/review`） | `ThreeFish` | `correctness`（主评审金鱼） | 逻辑/边界/空引用/异常路径/并发/资源释放；**先写「我的理解：PR 目标 + 改动摘要（≤5 行）」** | 每条 finding 给 类 / 严重度（🔴blocker·🟡major·🟢nit）/ 文件:行 引用；先复述后列 findings；无问题写 `No findings` |
| 代码审查 | `ThreeFish` | `contract` | API/协议/序列化/配置键与默认值/兼容迁移/文档与验收条目一致性 | 同上；只审本维度，越界不算 |
| 代码审查 | `ThreeFish` | `tests` | 测试缺口/回归风险/关键路径未被覆盖/是否满足需求说明的验收条目 | 同上；给「缺哪条测，对应哪个验收条目」 |
| 安全审查（`/security-review`） | `ThreeFish` | `authz` | 权限/越权/鉴权绕过/权限边界 | 同格式；只审本维度 |
| 安全审查 | `ThreeFish` | `input` | 注入/路径遍历/反序列化/输入校验缺失 | 同格式 |
| 安全审查 | `ThreeFish` | `secrets` | 凭据/敏感信息/日志泄露/危险默认配置 | 同格式 |
| 代码审查 | `OneFish` | `goldfish` | 合并三维度：correctness + contract + tests；**先写「我的理解：PR 目标 + 改动摘要（≤5 行）」** | 同格式：每条 finding 给 类/严重度/文件:行 引用；先复述后 findings；只读 |
| 安全审查 | `OneFish` | `goldfish` | 合并三维度：authz + input + secrets（同一安全标准） | 同格式 |

节点骨架（`swarm_spawn` 的 `nodes[]` 写法示意，实际按 `SwarmSpecInput` 线格式）：

```text
# ThreeFish（3 条金鱼，无 depends_on 并行）
nodes: [
  { id: "correctness", variant: "verification", objective: "<共享审查包> + 维度: 逻辑/边界/空引用/异常/并发；先写我的理解", verification: "每条 finding 带 类/严重度/文件:行 引用；无则 No findings", depends_on: [] },
  { id: "contract",    variant: "verification", objective: "<共享审查包> + 维度: API/协议/序列化/配置/兼容", verification: "同上，越界不算", depends_on: [] },
  { id: "tests",       variant: "verification", objective: "<共享审查包> + 维度: 测试缺口/回归风险/验收条目", verification: "同上，给对应验收条目", depends_on: [] },
]
# OneFish（1 条金鱼，同一 swarm_spawn，nodes 只有 1 项）
nodes: [
  { id: "goldfish", variant: "verification", objective: "<合并审查包> + 三个维度全审；先写我的理解", verification: "同格式：类/严重度/文件:行 引用；无则 No findings", depends_on: [] },
]
constraints: ["只读：禁止改文件、禁止编译/测试、禁止派发子代理", "只报问题，不给修复代码", "第一轮后才出现的旧代码问题标 pre_existing 单列", "不回传对话历史，只依据审查包"]
```

**成本档位 / 鱼群规模：用户手动选「3 条金鱼」还是「1 条金鱼」（`ReviewerMode`）**

| 档位 | 怎么触发 | 实际做什么 | 成本 | 主机门禁怎么验 | 适用 |
|---|---|---|---|---|---|
| 🐟🐟🐟 `ThreeFish`（默认） | `/review` 交互选「3 条金鱼」；`/review 123`（不带参）；`/review 123 --fish 3`；或说「用三条金鱼审 / 鱼群审」 | 每轮 1 个审核鱼群 = `swarm_spawn` 提交 3 个只读 `verification` 节点并行（code：correctness/contract/tests；security：authz/input/secrets）→ 等回抛 → 主代理汇总 | ≈3 份只读审查 + 主代理汇总；更快、维度更全 | 必须提交合规 3 节点鱼群（节点集合全齐、全 `variant=verification`、无写边界）且全部节点 completed；单发 `agent(verification)` 不算；`SwarmFormation` 关/shadow 不计 completed（可降级 single-fallback，见下） | 默认；PR 较大、想一次看清逻辑/契约/测试三类问题 |
| 🐟 `OneFish`（省成本） | `/review` 交互选「1 条金鱼」；`/review 123 --fish 1`；`/security-review --fish 1`；或说「用一条金鱼审 / 一条金鱼 / 省成本审这个 PR」 | 每轮 1 个审核鱼群 = `swarm_spawn` 提交 1 个只读 `verification` 节点 `goldfish`（一份合并三维度的审查包）→ 等回抛 → 单份报告直接入账，无需汇总 | ≈1 份只读审查；省 2/3 审核 token（仍是同一鱼群机制） | 必须提交合规 1 节点鱼群（恰好 1 个节点 id=`goldfish`、`variant=verification`、无写边界）且 completed；交 3 节点或单发 `agent(verification)` 均不算（`single-fallback` 例外）；改完同样必须派新 1 节点鱼群 | 小改动、热修复、预算敏感时 |

- **档位只影响鱼群节点数，不影响收敛规则与门禁**：两档共用同一 `ReviewWorkflowSession` / `ReviewFindingLedger` / `ReviewRounds` / `CleanRounds` / 连续 2 个 clean / 3 轮熔断 / churn / 汇总入账（`OneFish` 汇总恒为单份，`Sources=[goldfish]`）。
- **会话记录与报告**：`ReviewWorkflowSession.ReviewerMode` 写入每轮账本 `Round.ReviewerMode` 与 `[ReviewFlow]` 日志（`mode=3fish|1fish`）；最终报告注明「本次用 3 条金鱼 / 1 条金鱼、共 N 轮」。
- **固定不混用**：同一轮 `ThreeFish` 只认 3 节点合规鱼群、`OneFish` 只认 1 节点 `goldfish`，错档提交不算 `ReviewerCompleted`；环境降级 `single-fallback` 除外；想换规模重开 `/review --fish 1|3`。
- **不新增开关**：鱼群规模是启动参数/会话字段（`ReviewCommand` / `SecurityReviewCommand` / 关键词解析写入会话状态），不是 feature flag；开关仍是总 + 1 子共 2 个。
- **自然语言解析**：「一条金鱼 / 一条 / 单条 / 省成本 / 省钱模式」→ `OneFish`；「三条金鱼 / 3 条金鱼 / 鱼群 / 全量」→ `ThreeFish`；都没提 → 默认 `ThreeFish`。关键词注入时由 `KeywordInjectionMiddleware` 写入 `ReviewWorkflowSession.ReviewerMode`，保证不是靠主代理「猜」。

**并行 + 汇总规则（确定性，主代理只做机械合并，不自由发挥）**

| 步骤 | 规则 |
|---|---|
| 派发 | 主代理一轮内调一次 `swarm_spawn`（或 `swarm_batch`）提交 `RequiredNodes(ReviewerMode, ReviewStandard)` 个**互不依赖**节点（全部 `variant="verification"`，无写边界）；**不复用**上一轮金鱼（每轮新 `swarm_id` + 新金鱼节点）；提交后按编队规则结束本轮，不 await/poll |
| 完成判定 | **本轮鱼群的全部必需节点** `completed` 才算本轮 `ReviewerCompleted`（`ThreeFish` 3 个、`OneFish` 1 个）；任一 `failed / interrupted / blocked` → 该节点 `NotRun`（用 `swarm_control(action="replace", node_ids=[...])` 同边界补一条新金鱼，新金鱼完成才算齐）；仍缺 → 本轮不得计 clean；`SwarmFormation` 关或 shadow → 鱼群没真跑 → `NotRun`（仅此时可降级 `single-fallback`） |
| 去重合并 | `ThreeFish`：`类 + 文件:行（或同 evidence）` 相同 → 合并为一条：`severity` 取最高（blocker > major > nit）、`origin` 有任一 `introduced` 则 `introduced`、`Sources` 记 `[fish-id,…]`、`evidence` 保留最强引用；`OneFish`：1 份报告直接入账，`Sources=[goldfish]` |
| 冲突 | 两条金鱼同一条严重度不一 → 取高并在 `evidence` 注明两来源；一条金鱼 `No findings`、另一条金鱼有 → 以有的为准 |
| 入账 | 汇总后主代理调 `round_gate(choice=3, verdict=fail/pass, defect_class="类:severity,类:severity", evidence=…)`；账本记 `ReviewFinding.Sources` 与 `Round.FishRuns`（节点状态）；`8 返工` 仍按类（一次修完同类所有实例） |
| 复述校验 | 主代理读 `correctness`（`OneFish` 读 `goldfish`）的「我的理解」；与 PR/需求说明不一致 → 先澄清范围（记录不一致点），不进入修复 |
| clean round | 鱼群全部必需节点 `completed` 且合并后无未 settled 的 blocker/major → `CleanRounds++`；连续 `CleanRoundsToConverge=2` → `Converged` |

**多轮验收——分两层，都在本次交付内**

1. **工作流内多轮审核验收（每轮都验，不靠最后一锤）**：
   - 第 N 轮验收对象 = 本轮鱼群的全部节点（`ThreeFish` 3 条 / `OneFish` 1 条金鱼；各自的 `verification` 字段逐节点核对）+ 主机 `ReviewerRunState`（每节点 completed/NotRun，fail-closed）；
   - 每一轮的输入是「全量首轮」或「仅新增 diff + 未关闭类 + 上轮已修类」，修复后**新鱼群**重审（fresh 上下文，不复用上一轮金鱼）；
   - 轮数账本：`ReviewRounds`（失败轮）/ `CleanRounds`（连续 clean）/ `ChurnCount` / `FindingRepeats`；**`ReviewRounds >= 3` 或 churn → 强制 `7 重新规划`**；**连续 2 个 clean → `Converged`**；
   - 主机硬门禁逐轮生效：未派合规鱼群不能收尾；改完文件不派新鱼群不能 `3 自验 pass`；任一必需节点 `NotRun` 不得计 clean；同上下文自审不算。
2. **交付验收多轮（实现与测试阶段，P1–P6 连续跑）**：
   - P1–P5 每批有自己的退出判据（编译 0 警告 / 单测全绿 / 门禁通过），前批通过再进后批；
   - P6 真机二值（ADR 0243）用同一 mock PR 跑多轮脚本，**关 → 开**各跑一轮并逐字对照：

| 真机脚本场景 | 轮次序列 | 预期 |
|---|---|---|
| 正常收敛（开，默认 `--fish 3`） | R1：3 条金鱼并行，`correctness` 报 1 个 blocker；主代理修 → R2：新鱼群（3 条新金鱼）复审 clean(1) → R3：新鱼群确认 clean(2) | `CleanRounds=2` → `Converged` → `5 完成` 出报告；日志 3 个 `[ReviewFlow] round=… fish=completed×3 clean_rounds=…` |
| 上限熔断（开） | R1/R2/R3 每轮各报 1 个 blocker，修复后仍失败 | 第 3 轮 `fail` 后强制 `7 重新规划`（或拍板 2 选 `10 求助`），不再派鱼群 |
| 金鱼失败 / 未跑（开） | R1 中 `tests` 金鱼 `failed` → `swarm_control(replace)` 补一条新金鱼 completed；另造不 replace 的用例 | 不 replace：`NotRun` → `3 自验 pass` 被拒；replace 后 completed → 可 pass |
| 跳过复审（开，反例） | R1 clean(1) 后主代理直接 `5 完成`（不派第 2 个鱼群）；或改文件后不派新鱼群直接 `3 自验 pass` | 被 `EvaluateRoundGateStop` 拦回并注入强制提示；不得收尾 |
| 一条金鱼档（开，`--fish 1`） | 同一 mock PR：`/review 123 --fish 1`（或说「用一条金鱼审这个 PR」）跑 1–2 轮 | 每轮走 `swarm_spawn` 提交 1 节点鱼群 `goldfish`（`mode=1fish fish=completed×1`），等回抛；同样受「改完必须再派新鱼群 / 连续 2 clean」门禁；若误交 3 节点或只调单发 `agent` → 不算合规复审 |
| 档位不符（开，反例） | `--fish 1` 下主代理交 3 节点鱼群或只调单发 `agent(verification)`；`--fish 3` 下只交 1 节点 `goldfish` 或单发 `agent(verification)` | 都不算 `ReviewerCompleted`，被拦回并提示「当前规模：3 条金鱼 / 1 条金鱼」 |
| 关（对照） | `JCC_REVIEW_CONVERGENCE=0` 同一 mock PR 跑 `/review 123` | 旧单发 `/review`：无鱼群/规模档位、无账本、无拦截；原样输出贴回本 TASK |

> 用户视角：「多轮」全是主机与主代理内部轮次，用户只发一条命令；每轮鱼群提交时最多看到一句进度（「已派审核鱼群 3 条 / 1 条金鱼…」），回抛后自动续跑，最终收到一份收敛报告。用户中途说「停」→ `swarm_delete` + 工作流 `Stopped`，不再派新鱼群。

## 4. 实现路径图

```mermaid
flowchart TD
    S["起点：用户只说「审核这个 PR」或敲 /review [pr]"] --> E0["入口装配：/review 命令（确定性）<br/>自然语言 → 关键词注入 review_workflow 段"]
    E0 --> P1["P1 审查账本 + 按类计数 + 严重度/Settled/churn + Sources<br/>产出：RoundGateSession 扩展"]
    P1 --> V1[["✅ 验收点 1：账本核心单测"]]
    V1 --> P2["P2 工具参数 + 增量复审/引用/汇总格式提示词<br/>defect_class / finding_origin / defect_severity"]
    P2 --> V2[["✅ 验收点 2：工具契约 + 提示词开/关断言"]]
    V2 --> P3["P3 单入口 + 成本档位（3 条金鱼 / 1 金鱼）+ 审核鱼群 + 主机必然调用<br/>ReviewSchoolSpec / ReviewWorkflowSession / QueryEngine 观测 + 拦收尾"]
    P3 --> V3[["✅ 验收点 3：3 条金鱼合规校验 / 1 条金鱼档校验 / NotRun fail-closed / 改完没复审 → 拦回"]]
    V3 --> P4["P4 提示词零件装配 + 关键词与档位词注入 + agent_tool 金鱼说明"]
    P4 --> V4[["✅ 验收点 4：提示词快照/装配门禁/关键词单测"]]
    V4 --> P5["P5 2 个开关（总 + 工作流子）+ 日志指标 + ADR 0261"]
    P5 --> V5[["✅ 验收点 5：开关目录门禁 + 全仓编译 0 警告"]]
    V5 --> P6["P6 真机多轮二值验收（关→开）：3 条金鱼收敛 / 1 条金鱼档收敛 / 3 轮熔断 / 金鱼失败 replace / 跳过复审与档位不符反例"]
    P6 --> V6[["✅ 终验：开 = 一条 /review → （3 条金鱼并行审 | 1 金鱼全审）→ 修复 → 新一轮复审 → 2 连 clean 收敛；关 = 旧单发"]]
    V6 --> E["终点：用户一个入口，主代理指挥审核鱼群并行审核并汇总<br/>→ 按类修 → 新鱼群复审 → 收敛/熔断停"]
```

## 5. 验收点 → 你怎么测

| 验收点 | 你怎么测（命令 / 连续动作） | 预期看到 |
|---|---|---|
| 验收点 1：账本核心 | 在仓库根目录跑：`dotnet test modules/cognition/brain_other_tests/Brain.Other.Tests.csproj --filter "FullyQualifiedName~RoundGate"` | 全绿；新增用例覆盖：`8 返工` 不清 `ReviewRounds`、3 次 `verdict=fail` 后熔断 7、按 `defect_class` 计数、Fixed 类重报记 repeat、`pre_existing` 不计数（换 `subject` 绕不过）、`nit` 不推进轮数且不挡 pass、`Settled` 不重开、同 `subject` 冒新类记 churn 强制 7；`Sources` 合并 |
| 验收点 2：工具契约 + 提示词 | `dotnet test modules/mcp/mcp_tests/Mcp.Tests.csproj --filter "FullyQualifiedName~RoundGateToolHandlers"` | 全绿；开关开时 `choice=8` 缺 `defect_class` 返回带写法的报错；`defect_severity` 缺省按 `major`；关时旧行为逐字不变；提示词含「按类」「只复审新增 diff」「引用」；审查包含「我的理解：目标 + 改动摘要」段 |
| 验收点 3：单入口 + 审核鱼群/1 条金鱼档 + 必然调用 | `dotnet test modules/cognition/brain_other_tests/Brain.Other.Tests.csproj --filter "FullyQualifiedName~ReviewWorkflow"`（新增用例） | 全绿，至少覆盖：① `ThreeFish` 档流程 Active 且未派合规鱼群直接收尾 → `EvaluateRoundGateStop` 拦截且拒绝原因含「派 swarm_spawn 审核鱼群（3 节点 correctness/contract/tests，variant=verification）」；② 提交的鱼群缺维度 / 含非 `verification` 节点 → 不算 `ReviewDispatchSubmitted`，被拦回重提；③ 鱼群回抛全部 completed → `ReviewerCompleted`；任一节点 failed/interrupted → `NotRun`，`3 自验 pass` 被拒；`swarm_control(replace)` 后新金鱼 completed → 可 pass；④ 写文件成功后未派新鱼群 → `3 自验 pass` 被拒、`NeedsReReview` 仍为 true；⑤ `PendingSwarmId != null` 时允许结束本轮（等待回抛，不 await/poll）；⑥ 汇总：两条金鱼报同类同文件 → 合并一条、severity 取高、`Sources` 记两条金鱼；⑦ 第 3 轮 fail 或 churn → 强制 7；⑧ 开关关时 `/review`、`/security-review` 单发旧行为逐字不变；⑨ `/security-review` 以 `ReviewStandard=Security`（authz/input/secrets）进入同一工作流；⑩ `SwarmFormation` 关或 shadow 模式下鱼群不算 completed（降级单 `agent(verification)` 路径单独用例）；⑪ `--fish 1` / 关键词「一条金鱼 / 省成本」→ `ReviewerMode=OneFish`：只认 1 节点 `goldfish` 鱼群 completed（交 3 节点或单发 `agent(verification)` 不算），修完必须再派新 1 节点鱼群，`Sources=[goldfish]`；⑫ `--fish 3` 档下单发 `agent(verification)` 或交 1 节点 `goldfish` 不算 `ReviewerCompleted`（仅 `single-fallback` 例外） |
| 验收点 4：提示词装配 + 关键词 | `dotnet test modules/cognition/brain_prompts_tests/Brain.Prompts.Tests.csproj` + 装配清单门禁 | `review_workflow` 段开/关文本断言通过；快照仅在开关开时新增该段；「审核这个 PR / 审查 PR / review this pr」命中并注入；`review_workflow` 含「3 条只读 verification 金鱼（correctness/contract/tests）」「1 条金鱼（agent verification）」「提交后结束本轮等回抛」「每轮新鱼群/新金鱼」「汇总规则」「成本档位由用户选、不许擅自改档」；`agent_tool.yml` 含「必须显式 `subagent_type=verification`，省略=继承上下文不算金鱼」 |
| 验收点 5：开关目录 + 全仓编译 | `python non_deliverables_tools/scripts/Verify-FeatureFlagCatalog.py` → `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `python non_deliverables_tools/scripts/Verify-JccaRegulation.py` | 开关目录通过（新开关 2 个：总 1 + 子 1，层级父子正确；`SwarmFormation` 复用现有，不新增；成本档位是启动参数不是开关）；编译 0 警告；条例门禁通过 |
| 终验：真机多轮二值 | 同一 mock PR，先 `JCC_REVIEW_CONVERGENCE=0` 跑 `/review 123`；再 `JCC_REVIEW_CONVERGENCE=1`（`JCC_SWARM_FORMATION=1`、`SwarmFormationShadow=false`）跑同一输入，走 §3.11 的 6 类脚本（正常 3 轮收敛（ThreeFish）/ 1 条金鱼档收敛（`--fish 1`）/ 3 轮熔断 / 金鱼失败 replace / 跳过复审反例 / 档位不符反例） | 关：旧单发 `/review`（无鱼群/金鱼规模档、无账本、无拦截）；开（ThreeFish）：一条 `/review 123` 自动完成「R1 3 条金鱼并行审 → 汇总 → 8 返工修复 → R2 新鱼群 clean(1) → R3 新鱼群 clean(2) → Converged → 报告」，日志 `[ReviewFlow] mode=3fish round=… fish=completed×3 clean_rounds=… decision=converged`；开（OneFish）：`/review 123 --fish 1` 走 `mode=1fish`，每轮 `swarm_spawn` 1 节点 `goldfish` 回抛，日志 `fish=completed×1`，同样 2 连 clean 收敛；反例被拦回；两份原样输出都贴回本 TASK |

## 6. 需要你拍板的点 / 当前假设

1. **拍板 1：入口形态** —— **A（推荐）** `/review [pr]` 作为唯一代码审查入口（`/security-review` 复用同一工作流引擎）+ 自然语言「审核这个 PR」兜底（主代理路由 + 关键词注入）/ B 只做自然语言、不改 `/review`（不够稳，不推荐）/ C EGM 式多命令（不采用）。
2. **拍板 2：`ReviewRounds >= 3` 或 churn 后的出口** —— **`7 重新规划`（推荐**，Anthropic「退一步重新考虑方案」口径）/ 保持现有 `10 求助/升级`。
3. **拍板 3：「必然调用」的强度** —— **主机硬门禁（推荐：未派合规审核鱼群 / 改完没派新鱼群复审，`3 自验 pass` 与 `5 完成` 一律拦回并强制续跑）** / 只靠提示词与关键词软约束（不采用，模型可绕）。
4. **拍板 4：收敛阈值** —— **连续 2 个 clean round（EGM 默认，`CleanRoundsToConverge=2`，推荐）** / 1 轮 clean 即收敛（更省，设 1）。
5. **拍板 5：成本档位（用户手动选）与降级** —— **默认 🐟🐟🐟 3 条金鱼并行；用户可选 🐟 1 条金鱼省成本**（`/review` 交互第二问、`--fish 3` / `--fish 1`、自然语言「一条金鱼 / 省成本」都可指定；本轮固定不混用，推荐）/ 只给一种档位不做选择（不推荐）；鱼群环境（`SwarmFormation` 关或 shadow）不可用时 **降级为单条 `agent(subagent_type="verification")` 金鱼（推荐，日志 `reviewer=single-fallback`、报告注明）** / 直接 fail-closed 停下要用户开鱼群或改用 `--fish 1`。

**当前假设**（不同意可直接改）：

- 开关 2 个默认全开（总 `ReviewConvergence` + 子 `ReviewConvergenceWorkflow`），关闭时逐字回退旧行为；验收必须「关 → 开」各跑一次。审核鱼群复用现有 `SwarmFormation`（不新增鱼群开关）；真机验收环境设 `JCC_SWARM_FORMATION=1` 且 `SwarmFormationShadow=false`（shadow 默认 true 只校验不真跑）。成本档位是启动参数/会话字段，不是 feature flag。
- 开关开启后 `8 返工` 必填 `defect_class`；`defect_severity` 缺省按 `major`；`subject` 保留为可选定位信息，不再参与熔断计数（只用于 churn 判定）。
- `Settled` 只在 `4 用户验收` / `9 降级交付` 时由系统把仍 Open 的类置位（不新增用户输入参数）；churn 默认单次即熔断 `7 重新规划`（`MaxChurn=1`）。
- 审核按 `ReviewerMode` 分两档、一轮内固定、同一套审核鱼群机制：`ThreeFish`（默认）= 每轮新开 3 节点只读 `verification` 鱼群（无 `depends_on` 并行、任务包不含对话历史、不复用上一轮金鱼）；`OneFish` = 每轮新开 1 节点 `goldfish` 只读鱼群（一份合并三维度审查包）；两档都异步回抛、任一必需节点 failed/interrupted/blocked 即 `NotRun`，本轮不得计 clean，只能用 `swarm_control(action="replace")` 同边界补一条金鱼；`SwarmFormation` 关/shadow 不算 completed，两档均走降级 `single-fallback`（单条 `agent(subagent_type="verification")`）。
- 汇总由**主代理**做机械合并（不另派汇总代理/不加层级）；`ThreeFish` 档按 `类+文件:行` 合并、severity 取最高、origin 任一 introduced 则 introduced、`Sources` 记金鱼 id、`evidence` 取最强；`OneFish` 档单份直接用、`Sources=[goldfish]`。
- **主代理负责修复**（直接改文件 / 或本地修复；不派 `code` 变体节点改代码）；鱼群只做只读审核，不建 worktree。
- 遵守 `formation.yml`：提交鱼群后立即结束本轮回复，不 await / 不轮询 `swarm_status`；回抛作为独立消息异步到达后续跑；用户中途「停」→ `swarm_delete` + `Stopped`。两档都走鱼群异步回抛，无同步 `agent` 主路径（`single-fallback` 降级除外）。
- 自然语言入口靠「静态 `review_workflow` 段（路由规则）+ 关键词注入」双保险；关键词表覆盖「审核这个 PR / 审查 PR / 看下这个 PR / review this pr」及规模词「一条金鱼 / 单条 / 省成本 / 省钱 / 三条金鱼 / 鱼群」。
- `/review` 的三选一交互保留并在其后追加成本一问；`/security-review` 走同一个工作流引擎（`ReviewStandard=Security`，`--fish 3`：authz/input/secrets 三条金鱼，`--fish 1`：1 节点金鱼鱼群，本次一起交付）。
- 不在本次范围（设计取舍，不是留待下期）：Goal 循环的轮次上限（TASK347 已明确只设预算闸）、写代码的 `code` 鱼群/多写 worker、EGM 五阶段/九角色/六视角、Drift report（文档巡检）。
- 一次性交付（P1–P6 连续做完、不拆期），工作量约 2–3 个工作日量级；改动集中在 `RoundGateSession.cs` / `RoundGatePolicy.cs` / `RoundGatePrompts.cs` / `RoundGateToolHandlers.cs` / `ReviewWorkflowSession.cs`（新） / `ReviewSchoolSpec.cs`（新） / `ReviewCommand.cs` / `SecurityReviewCommand.cs` / `QueryEngine.cs` / `QueryEngine.LoopIntervention.cs` / `review_workflow.yml`（新） / `ReviewWorkflowSection.cs`（新） / `sections.yaml` / `assembly_plans.yaml` / `agent_tool.yml` / 开关与参数文件 + 测试 + ADR 0261。

**确认后从 P1 开始**（先写 `ReviewFindingLedger` 与 `RoundGateSession` 的 `ReviewRounds` 计数 + 单测，再按 P2 → P6 推进）。

## 7. 落地与真机二值验收记录（2026-12-29）

### 7.1 命令与真实输出（原样）

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 01:43.84`
- 开关与参数门禁：`python non_deliverables_tools/scripts/Verify-FeatureFlagCatalog.py` → `[OK] 开关目录通过：85 开关（多级 63 / 单级存量基线 22）/ 6 阈值 / 1210 参数 / 99 TUI 参数（分域 16 文件）`
- 文档门禁：`python non_deliverables_tools/scripts/Verify-DocMetadata.py --check-index` → `[OK] 索引计数: docs/README.md 四状态计数与 ADR 目录地图（235 个 ADR）全部对账通过`；`文书三要素门禁通过`
- 轮次闸门 + 审核收敛测试：`dotnet test modules/cognition/brain_other_tests/Brain.Other.Tests.csproj -c Debug --filter "FullyQualifiedName~Review|FullyQualifiedName~RoundGate"` → `已通过! - 失败: 0，通过: 161，已跳过: 0，总计: 161`（新增跨回调查询持久化 / 失败金鱼 AwaitingReplace+replace / 未修不得空转复审 / 聚合前禁派新鱼群 / `sources` 入账 / QueryEngine 强制门禁集成用例）
- 闸门工具契约测试：`dotnet test modules/mcp/mcp_tests/Mcp.Tests.csproj -c Debug --filter "FullyQualifiedName~RoundGate"` → `已通过! - 失败: 0，通过: 33，已跳过: 0，总计: 33`
- 提示词与关键词测试：`dotnet test modules/cognition/brain_prompts_tests/Brain.Prompts.Tests.csproj -c Debug` → `已通过! - 失败: 0，通过: 265，已跳过: 0，总计: 265`（黄金快照随新增 `review_workflow` 段更新）
- 上下文关键词测试：`dotnet test modules/cognition/brain_context_tests/Brain.Context.Tests.csproj -c Debug --filter "FullyQualifiedName~Keyword|FullyQualifiedName~Review"` → `已通过! - 失败: 0，通过: 15，已跳过: 0，总计: 15`

### 7.2 真机二值对比（`jcc.exe prompt --section review_workflow`，日志目录 `.xxx/logs/review-verify/`）

| 臂 | 环境变量 | 原样结果 |
|---|---|---|
| 关（总开关关） | `JCC_REVIEW_CONVERGENCE=false` | `section-off.txt len= 1 heading= False`（仅空行，无该段） |
| 开（总开关开） | `JCC_REVIEW_CONVERGENCE=true`（默认） | `section-on.txt len= 1964 heading= True`，首行 `# 审核鱼群工作流（代码审查 / 安全审查统一入口）` |
| 子开关关（总开子关） | `JCC_REVIEW_CONVERGENCE=true` + `JCC_REVIEW_CONVERGENCE_WORKFLOW=false` | `section-child-off.txt len= 1 heading= False` |
| 真机斜杠参数 | `jcc.exe slash_schema /review` / `/security-review` | `/review` 返回 `properties`: `pr_number`、`fish`（`"鱼群规模档位：3（默认，三条金鱼）/ 1（一条金鱼省成本）"`）；`/security-review` 返回 `fish` 属性 |

### 7.3 未验证路径与原因（诚实报告）

- 用户明确确认「可以不用真实 LLM 跑」，因此不做真实 LLM 多轮 mock PR 对话回放；相关规则改由 `ReviewWorkflowSessionTests` / `ReviewConvergenceSessionTests` / `ReviewFindingLedgerTests` / `ReviewSchoolSpecTests` / `RoundGatePolicyTests` / `RoundGateToolHandlersTests`（161 + 33 通过）与 `QueryEngineRoundGateTests`（含活动工作流强制收尾门禁集成用例）覆盖，`QueryEngine` 观测接线与全仓 240 项目编译 0 警告验证。
- 未在 TUI 中真机点击 `/review` 的两级弹窗（范围三选一 + 鱼群规模二问）：命令参数解析与种子提示已单测，`slash_schema` 已确认真机暴露 `fish` 参数；弹窗 UI 属已有 `Dialog` 组件复用，未做键鼠回放（非 LLM 路径的唯一未点击 UI 项）。
