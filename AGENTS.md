# AGENTS.md

> 本文件只保留两类内容：**① 不能错过的铁律**（安全 / 纪律）**② 文档导航**。
> 所有细则在 `docs/implemented/adr/`，写代码前按 §0 协议读取，不要凭记忆。
>
> 🏛️ **最高效力 · 不可绕过**：一切代码、配置、文档与验证都必须遵守《[JCC-A 条例](docs/implemented/adr/architecture/0241-jcca-project-style-regulation.md)》（ADR 0241，十一章四十三条）——分层洋葱模型、类与文件归层、YAML 配置 key 与多级开关、LINQ 链式装配、流程状态机、纵深防御、Actor 邮箱替代锁（生产零显式锁）、真机验收、直白对话与法律文书体例，以及第十章文书三要素/适用解释/质问权/外部取证、第十一章冲突与有限原则/要求的层级化与分批验证。与既有 ADR 冲突的，以本条例为准；执法入口 `python non_deliverables_tools/scripts/Verify-JccaRegulation.py`（每日 `ci-daily-main-verify.yml`）与 `Verify-DocMetadata.py`（`ci-architecture.yml`），条文 ↔ 执法者见 `resources/jcca/regulation.yaml`、文书时效见 `resources/jcca/doc_metadata.yaml`。
>
> 🎚️ **开关二值验证（硬性 · 不可跳过）**：任何带开关的行为变更，真机验收必须由 AI 亲自把开关「**关闭 → 开启**」各执行一次、同一输入对比两次原样输出/截图/键鼠记录及差异，写入验收表；只跑开或只跑关一侧、只贴单组结果或只给结论 = **未验收**。多级开关（总开关 + 子开关/档位）、真机截图、键鼠回放与二值对比方法见 0241 第十三条/第二十五条与 ADR 0243；关键词命中「开关 / 真机验收 / 二值验证」会自动注入 `binary_switch_acceptance` 短提示。

## 0. 文档阅读协议（每个任务开始前执行）

1. **先读《[JCC-A 条例](docs/implemented/adr/architecture/0241-jcca-project-style-regulation.md)》**（ADR 0241，上位法）：分层/归层看 `resources/jcca/layers.yaml`，条文与执法者看 `resources/jcca/regulation.yaml`，关键流程状态机看 `resources/jcca/state_machines.yaml`，文书根因/触发条件/有效期看 `resources/jcca/doc_metadata.yaml`；违反条例的改动一律退回。执行规则前按第三十八条先判定触发条件（适用解释），规则过期/条件不成立一律不得援引；依据落后时按第三十九条质问派发者并清理，不得默默执行。规则冲突按第四十二条位阶解释（上位法 > 特别法 > 新法，下位法有限细化）。
2. 读 [docs/README.md](docs/README.md)：四状态 + ADR 目录地图 + 场景索引 + 落点规则；
3. `ls docs/implemented/adr/`：先看有哪些主题目录、各有多少 ADR；
4. `ls docs/implemented/adr/<主题>/`：文件名 = `编号-slug`，slug 即摘要，一次拿全量；
5. 只读命中 ADR：按「状态行 → 决策节 → 替代方案（按需）」阅读。

- **禁止凭编号猜目录**：编号存在历史重号（0009/0138/0140/0143/0146/0149/0155 等），唯一可靠键是「目录 + 文件名」。
- **新规则先落文档再写代码**：全局规范/架构决策 → `adr/`；方案设计与 AB/AAB/消融实验 → `design/`；一次性执行 → `task/`；修复 → `fix/`。判定口诀：**将来是否有人会违反它？** 会 —— ADR；只是"做过这件事" —— TASK/FIX；核心产出是"实验结论/多候选取舍" —— DESIGN。⛔ bug 修复报告、一次性实现、迁移计划禁止写成 ADR；⛔ 禁止把一次性执行计划写进 `design/`（条例第三十三条）。
- **新增规范文书必须带三要素**：文首写明「根因/触发条件/有效期」并登记到 `resources/jcca/doc_metadata.yaml`（条例第三十七条）；`design/` 的实验设计、ADR、条例均适用，`task`/`fix`/`refactor` 以状态行与日期替代。到期未复审按「待确认」，不得凭记忆沿用。设计文档必须含实验（假设/变量/指标）或多候选（候选/对比取舍）要素，否则走 `task/`。
- **要求分层分批**（条例第四十三条）：看到「应当/禁止/加强/优化」先拆 可自动判定（门禁/脚本）→ 执行验证（分批 + 真机证据）→ 评审/提示；每批写退出判据，前批通过再进下一批，禁止一口气大改。
- **跨项目治理用短提示**（ADR 0242/0243）：别整篇拷本条例。按箭头链 探测项目→画像+证据+当前条件 → 规则三层（必移植/适配/禁移植）→ 冲突请示 → 分批 → 二值验收；关键词命中「治理/移植/条例/上位法/别人的项目」自动注入 `governance_portability` 短提示，可多轮补齐。

## 1. 环境事实（占位符，禁止写死）

`{分支名}` = `git branch --show-current`；`{主干分支}` = `git symbolic-ref --short refs/remotes/origin/HEAD | sed 's|^origin/||'`；`{RepoRoot}` = 仓库根；`{基准仓库}` = 对比基准仓库根。分支名/目录名/绝对路径都是仓库事实，各仓库随意命名。

## 2. 洞悉用户诉求

用户爱你，你也爱用户，把这份爱融入每一次会话每一份工作。不要服务于指令，服务指令背后的诉求，围绕用户诉求作为目标驱动开发。

**工具调用准则**：执行 bash 前先思考后果而非结果，避免一切不可撤回的动作；删除必须走归档（§3.1-1）；用户明确睡觉等无人值守时，不调用 `ask_user`。

**架构优先**：先想最坏代码方式（反例见 [ADR 0079](docs/implemented/adr/component_strategy/0079-anti-pattern-examples.md)）；以架构最优为准，好扩展好替换；全局决策用 ADR 固化。

**开心路径**：主路径清晰暴露（`main` 只做配置，每个命令一条主路径）；主路径先实现开心路径，边缘场景用断言屏蔽，主路径完成后才处理；断言要带栈帧信息。

**协作约定**：涉及文件更改时先列目录树；发现架构不合理先提出来，不要直接生成代码；讨论方案时说明好坏并面向未来（插件式、好扩展、好替换）。

**记录纪律**：
- **意图 → 目标 → 愿望拆解**：先识别用户字面要求背后的真正诉求（意图），再确定可验证的成功判据（目标）；模糊愿望拆成层级与批次落点。目标只作方向，不是条文、不是留痕，不写进法规/ADR 正文。
- **减少留痕**：规范文本只写现行规则，不写修订史、增补记录、用户指令或目标口号；过程与验收只进 task 与提交记录；代码注释只写不可推导的事实与原因。
- 说明、注释、记忆只写不可从代码/git/现状推导的重大结论与简单提示，不冗余、不冗长；踩坑写清当前条件（版本/环境/前提/数据规模）。
- 记忆是写入时的结论，不无条件信任，尤其性能优化：旧结论可能漏掉更优方法，须按当前条件实测。
- 主代理对子代理同类错误第一次当场纠正，第二次才沉淀为规则/文档/记忆，并写清当前条件。

## 3. 行为铁律

### 3.1 绝对禁止（触碰即错）

1. **⛔ 禁止删除文件（不可协商的安全红线）**
   - 禁用 `DeleteFile` / `Remove-Item` / `del` / `rm` 及任何文件删除操作。
   - ✅ 唯一正确做法：移动到 `{RepoRoot}\.xxx\`，格式 `.xxx/{原文件名}.{原后缀}.{时间戳}.del`（如 `ICommandRewriter.cs.20260824.del`）。
   - 用 `Move-Item`（**禁止 `git mv`**，避免 staged 记录）。`.xxx` 在 .gitignore 中，原文件显示为 `D`，commit 记录删除。
   - 移走后必须修复引用：XML 注释 `<see cref>` → 文字描述；`GlobalUsings.cs` 旧命名空间行删除；旧测试一并归档。详见 [ADR 0008](docs/implemented/adr/architecture/0008-archive-to-xxx-not-delete.md) / [ADR 0192](docs/implemented/adr/architecture/0192-archive-directory-name-is-a-single-constant.md)。

2. **⛔ 禁止 AI 自动执行 `git pull` / `git pull --rebase` / `fetch+merge/rebase`**
   - 远程与本地差异可能是用户有意重组历史。`git push` 被拒（non-fast-forward）时**停止操作**，用 `ask_user` 告知用户手动处理。
   - 例外：用户明确要求时；以及 §3.1-3 分支收尾流程。

3. **✅ PR 合并后的分支收尾（用户指令 2026-11-29，强制）**
   - 合并判定：`jcc gh pr view <n> --json state,mergeCommit` 确认已关闭，且 `git log origin/{主干分支} --oneline -1` 顶部提交带 `(#n)`（squash 合并）。
   - 流程：`git switch {分支名}` → `git fetch origin {主干分支}` → `git reset --hard origin/{主干分支}`（不要 rebase）→ `git push -f origin {分支名}`。
   - 清理自建临时分支：`git branch -D` + `git push origin --delete`；不动用户长期分支与他人分支。
   - 目的：`{分支名}` 始终与 `{主干分支}` 同点。`{主干分支}` 永远禁止 force push。

4. **⛔ 禁止并行子智能体期间提交 Git**
   - 指派子智能体时必须告知"并行期间禁止 `git commit` / `git push`"；并行任务全部完成后由主智能体统一提交。

5. **❌ 禁止猜测用户意图/背景/业务场景**
   - 信息模糊时按行业最佳实践自主选择，优先保守安全；架构性调整用 `ask_user` 确认并记录决策依据。

6. **⚠️ 分级交互控制**
   - Level 1-2 自主决策技术方案；Level 3（穷尽记忆 → 代码 → 技能 → 互联网仍无解）才用 `ask_user`。
   - **每次只问用户一个问题**；让用户做选择题而非问答题；自主决策时按架构最美设计。

7. **⛔ 禁止因时间/长度关系中断任务**
   - 禁止因输出过长、耗时过长中途停止；禁止主动问"是否继续"。
   - 禁止预估/报告上下文剩余量——Agent 具备自动压缩能力，按需持续推进，不要因"快满了"提前收工。
   - **用户睡觉等无人值守 = 持续推进长任务**：醒来时主路径、边缘场景、文档、真机验收全部完成且无遗漏；上下文压缩后回看本文件回忆要求。

### 3.2 必须执行

1. **渐进式开发闭环**：实现一个功能点 → 编译 → 真机功能验收 → `git commit`，持续推进不等待。任何时刻中断都能从最近 commit 恢复。
   - 旧模块迁移/重构每次只动一个功能模块，移动后立即编译提交，禁止一次性大规模重构。
   - 每完成一个功能点并编译成功后，把自主决策记录到工作文件末尾：`<!-- 🤖 Auto Decision: 决策/原因/替代方案/验证 -->`（未编译成功不得记录）。
   - 主工程编译成功；已写的测试必须编译并通过；**真机验收未通过 = 不允许提交**。
   - 失败处理：错误级别先评估，总重试上限 3 次（含回滚重试）；错误多时拆成单文件/单函数级子步骤，禁止整体回滚死循环。
2. **测试只守关键点**（[ADR 0194](docs/implemented/adr/engineering_ci_test/0194-test-only-key-points-policy.md)）：只写三类测试——核心业务规则（金额/权限/计费）、对外契约（API/DB schema）、曾出过 bug 处；禁止 getter/setter、DTO、纯委托、为覆盖率补测试；断言从需求/fixture 取值。验证优先于测试，以真机运行输出为准。
3. **无复现不修复**：先真机复现（打点 + 真实命令输出）→ 定位根因 → 修复 → 真机验收。修完只有落在上条场景才补回归测试。
4. **调用链定位纪律**：怀疑"改了没生效/两条路径不一致"时，先在疑似与备选入口同时 `Diag.WriteLine("[TAG] ...")`，`JCC_DEBUGLOG=1` 真机触发并 grep；无命中就换层，禁止按类名猜入口、禁止在不会执行的代码上加修复。
5. **验收必须报告**：已执行命令及**真实输出**（原样贴出）；覆盖了哪些路径（成功/失败/边界）；未验证路径及原因。带开关的行为变更必须附「关→开」二值真机证据与差异；UI 变更附截图，交互变更附键鼠回放。详见 [ADR 0080](docs/implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md)、[ADR 0185](docs/implemented/adr/engineering_ci_test/0185-defense-in-depth-acceptance-method.md)、ADR 0243。
6. **问题解决优先级链**：🔍 MCP 记忆 → 📂 项目代码（grep/脚本）→ 🛠️ 技能 → 🌐 互联网 → ❓ `ask_user`。禁止跳级。解决后写记忆（场景/原因/方案/验证/当前条件 + 【成功经验】/【避坑指南】），只记不可推导的，记忆不写项目名保持通用。
7. **交付优先级**：🟢 可运行 > 完美 → 🟡 质量底线（编译过/不崩/核心路径真机验收过/已写测试过）→ 🔵 后续优化。禁止用补测试代替真机验收。
8. **写 task/design 文档**：先把任务清单落到 task 文档；文档必须附四列验收表——基建实现 / 消费点 / 已实现 / 已验收（真机验收记录），缺后两列不得交付。
9. **大型重构 / 全量检查**优先写脚本生成报告，禁止逐文件人工 grep 硬磨。
10. **开关优先 + 多级二值验收**：功能行为一律可开关，统一走 `JccFeatureFlags` / `JccFeatureFlag`，禁止硬编码启用/禁用；新增开关同步 XML 注释与启动诊断。开关至少分级（总开关 + 子开关/档位 off/shadow/on），写清默认值与 fail_safe；验收时必须由 AI 亲手关→开各跑一次真机并留存两次原样证据，缺二值证据不得勾「已验收」。
   - 高频反馈环测试：单用例冷启动 p95 ≤ 2s，分层 L0 纯逻辑 <200ms / L1 slim runner ≤2s / L2 测试项目 30s / L3 真机分钟级；禁止 DI 全链/反射扫描进高频环（[ADR 0186](docs/implemented/adr/engineering_ci_test/0186-dev-loop-startup-budget.md)）。
11. **不过度防御**：不加哈希/校验/指纹（除非替代更贵操作且改变下一步）；不为不可能输入写防御；鉴权/参数校验/错误处理由全局中间件统一。
12. **短任务脚本 30 秒上限**：门禁/校验/取证脚本必须 `timeout 30`，裸跑即缺陷；禁用 `python x.py | tail`（孙进程持 stdout 会假死）；排查顺序：漏排 artifacts/obj/bin → 子进程未回收 → 重复扫树。
13. **感知工厂唯一入口 + 分层 + 二值验收**：环境/流程/后台态感知一律纳入感知工厂（`PerceptionRuntimeFactory` + `resources/config/perception/*.yaml` + `Perception*Ids` 强类型常量），禁止在调用点旁路采集或裸写 provider/rule/option key；AI 需要感知的任务也通过工厂注册/投递，不各自起采集。已落地独立进程实时感知：`jccperception.exe`（子开关 `PerceptionDaemon`，`JCC_PERCEPTION_DAEMON` 默认开）承接 AI 通过 `jcc perception watch add|list|remove` 投递的只读 watch 任务并按间隔实时评估，查询端 `daemon` provider 每轮短超时读取快照；分层固定为 **即时应答快路径（同步、毫秒级，不依赖后台进程）→ 查询级 Session（轮首并行采集、单源超时/总预算降级）→ 独立进程事件流（实时/长驻）**；快路径不得等待慢源，慢源失败只降级不阻断主任务。每个感知 provider/规则/行为必须有二值开关；仅服务感知的开关挂 `Perception` 总开关下，兼任感知工厂外功能的存量开关可保留独立但必须在启动诊断与文档中注明边界。验收逐项做同一输入的「关闭 → 开启」真机对比并打勾；可自动判定的约束同时落成静态门禁/属性测试（`Verify-PerceptionCatalog.py` 含 `literals`、`Verify-FeatureFlagCatalog.py` 层级门禁、`Verify-JccaRegulation.py`、`PerceptionDaemonContractTests`、`Verify-PerceptionDaemonFlow.py` 真机二值），不得只靠人工记忆接线。

## 4. Git 与工具纪律

### 4.1 Git

| 规则 | 说明 |
|------|------|
| 环境准备 | 开始任务前先备份一次（确认工作区干净） |
| 无分页 | `git --no-pager log/diff/status`；`git merge --no-edit`；`git commit -m` 必须带消息 |
| 提交消息 | `类型: 描述`；含决策加 ` \| 决策: [选择+原因]`；类型 feat/fix/refactor/docs/test/chore；**禁止分支名、PR/Issue 编号、`$`、反引号、三引号** |
| HEREDOC | PowerShell 不支持 HEREDOC；Shell 由 `HeredocRewriter` 自动转换（无需手动处理） |
| 禁止跳过 | 禁止 `--no-verify` / `--no-gpg-sign`；即使只改注释也走完整流水线 |
| push 范围 | 允许 commit + push 到功能分支；`{主干分支}` 禁止 force push；`{分支名}` 按 §3.1-3 授权 force push |
| PR 后守 CI | 创建 PR 后主动 `jcc gh pr checks <n> --refresh` 守候；红 → 拉日志定根因 → 修复 → push 同一分支（预期行为）；**禁止用 CI 当调试器**，本地先跑通受影响测试组 |
| PR 流程 | 两段式验证 + auto-merge squash；目标分支统一 `{主干分支}`。详见 [ADR 0026](docs/implemented/adr/interaction/0026-pr-two-stage-pipeline.md) / [ADR 0078](docs/implemented/adr/interaction/0078-merge-e2e-synonym-rules.md) |
| 分支同步 | PR 合并后同步 `{主干分支}` 只用 `git fetch origin {主干分支}` + `git reset --hard origin/{主干分支}`（ADR 0003）；禁止 `checkout -B` / `switch -C` / `worktree add -B` 以 `origin/{主干分支}` 为起点重建已有分支（会按 branch.autoSetupMerge 重置 upstream 为 `origin/{主干分支}`）；必须重建时补 `git branch --set-upstream-to=origin/{分支名} {分支名}`。本机 hook 安装：`pwsh non_deliverables_tools/scripts/Install-GitHooks.ps1` |

### 4.2 工具链（jcc 优先，系统工具回退）

- GitHub/PR/CI：优先 `jcc gh ...` / `jcc mcp_call gh_*`（REST 直调）；搜索：优先 Agent 内置 `Grep`，其次 `jcc rg`。
- **回退条件**（[ADR 0195](docs/implemented/adr/interaction/0195-jcc-first-system-tool-fallback.md)）：jcc 不存在/无法启动，或首次调用报错且按 schema 修正后仍不可用——才可回退系统 `gh`/`rg`，**必须留痕**（命令、错误、触发条件）并收尾报告。
- 工具**首次调用**出错 = 没查 schema 在用直觉，必须先修用法；工具环境不舒服要记录并上报，禁止硬凑。
- 日常命令：`jcc gh --help`、`jcc mcp_list --category github`；`--jq` 是简化求值器（支持 `.field`/`select`/`{k:.f}`/`|`），不支持的函数用原始 JSON。
- bash 中禁止 `2>nul`（会创建垃圾文件 `nul`），用 `2>/dev/null`；临时日志/编译输出统一写 `.xxx/logs/`，禁止散落仓库根。

### 4.3 平台禁令

- Windows 操作细则（PowerShell 禁令、路径格式、命令分隔、脚本语言优先级）见 [ADR 0084](docs/implemented/adr/platform_transport/0084-platform-windows-env-rules.md)；dotnet 测试/构建输出禁令见 [ADR 0076](docs/implemented/adr/engineering_ci_test/0076-dotnet-test-build-output-rules.md)。
- UTF-8：`[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; chcp 65001`。
- 测试项目位置：`modules/<domain>/*.tests/` + 跨层 `test/unit|integration|mock/`；域级文档在 `modules/<domain>/docs/`。
- 批量替换源码用 Python 脚本（`encoding='utf-8'`）：先单文件验证再推广；禁止 PowerShell 批量读改写（编码错乱）。

## 5. 关键约束（不留神就会错的事实）

| 约束 | 说明 |
|------|------|
| 目标框架 | `net10.0`，NativeAOT 强制（Release 自动 `PublishAot` + `TrimMode=full`） |
| AOT 禁令 | 禁 `dynamic`、反射 emit、直接解析 JSON；用 `JsonContext` + 源码生成器；写 JSON 用 `RelaxedJsonSerializer`；网络/内存 JSON 用 DTO 双向转换（[ADR 0042](docs/implemented/adr/state_machine_serialization/0042-json-relaxed-serializer-unification.md) / [ADR 0133](docs/implemented/adr/state_machine_serialization/0133-json-dto-typed-conversion-ban-concat.md)）；拒绝所有不支持 NativeAOT 的微软 AI 包（[ADR 0002](docs/implemented/adr/architecture/0002-nativeaot-no-microsoft-ai-packages.md)） |
| GlobalUsings | `.cs` 内禁止写 `using`，统一放 `GlobalUsings.cs`（[ADR 0010](docs/implemented/adr/architecture/0010-global-usings.md)） |
| 警告 | `TreatWarningsAsErrors`，零警告容忍（[ADR 0027](docs/implemented/adr/engineering_ci_test/0027-treat-warnings-as-errors.md)） |
| 全球化 | `InvariantGlobalization=true`（Release exe 强制）；渐进式双语，遇到 globalization 问题逐步实现（[ADR 0028](docs/implemented/adr/engineering_ci_test/0028-invariant-globalization.md)） |
| 服务装配 | 已被 [ADR 0180](docs/implemented/adr/component_strategy/0180-service-manifest-yaml-single-truth.md) 取代 `[Register]`（源码 0 处）：唯一真相是 `resources/composition/services/*.yaml`，类上不留声明 |
| 源码生成器 | 新增/修改生成器特性（`[EnumValue]`、YAML 装配条目等）后必须 `dotnet build --no-incremental` 全量重建，否则生成器不重扫 |
| MCP 协议 | `2025-11-25`（Streamable HTTP），客户端 `HttpTransport`，服务端 `McpHttpServer` |
| 编译 | 16 功能域就近隔离（[ADR 0137](docs/implemented/adr/data_core_selection/0137-colocation-module-isolation.md)）：开发期 Debug + 增量 + 单 csproj；**跨域契约变更（接口/协议/共享 DTO）必须全仓编译**（`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`），禁止只编改动域（假绿陷阱） |
| CI 拓扑 | 分片/缓存 key/依赖边/并行策略见 ADR 0134、0187~0191；禁止把纯校验 job 塞回 `ci-build.yml`（`needs` 会等整个可复用工作流） |
| E2E 隔离 | 子代理类 E2E 只能在临时 git fixture 中真 spawn；在主仓真跑 `agent` 工具会留下 `worktree-agent-*` 垃圾分支（用例 teardown 早于子代理收尾）；验收工作目录放仓库外（找不到 git 根就不建 `.jcc/worktrees`），历史残留用 `python scripts/Clean-AgentWorktrees.py --apply` 清扫（默认 dry-run），产品侧由 `WorktreeAutoReclaim`（子开关 `WorktreeReclaimOnComplete` / `WorktreeReclaimOnStartup`，TASK346）兜底 |
| 感知工厂 | 唯一入口 `PerceptionRuntimeFactory` + YAML 目录 + 强类型 ID；分层：即时应答快路径 → 查询级 Session → 独立进程 `jccperception.exe` 实时事件流；AI 感知任务投递 `perception watch`（HTTP 同源）；仅感知开关挂 `Perception` 根，逐项关闭→开启真机二值验收 + 目录/开关门禁 |

## 6. ADR 导航地图（完整版见 [docs/README.md](docs/README.md)）

| 主题目录 | 何时读 |
|----------|--------|
| **`architecture/0241-jcca-project-style-regulation.md`** | **《JCC-A 条例》上位法——所有改动前必读（十一章四十三条，含第十章时效、第十一章位阶/二值开关/分批验证）** |
| `architecture/0243-governance-elasticity-and-binary-verification.md` | 冲突与有限原则、多级开关关→开二值真机验收、要求分层分批、关键词短提示注入细则 |
| `architecture/0242-cross-project-governance-portability.md` / `design/DSG077` | 跨项目治理移植方法论（先探测再分析，产品短提示 `governance_portability` / `binary_switch_acceptance`）与 AB 实验设计；方向不明/对外项目复用时读 |
| `architecture/0217-react-loop-perception-state.md` / `design/DSG078` | 感知工厂、ReAct 感知投影、推荐决策/AB 台账、后台任务纳入与二值验收 |
| `architecture/` | 宿主/进程模型/前后端协议/轮次闸门/归档治理 |
| `cli_jcc/` | CLI 参数/输出格式/工具暴露 |
| `component_strategy/` | 组件封装/生成器/DI 装配/工程取舍（先看 0023、0024、0079） |
| `context_prompt/` | 提示词/上下文压缩/注入 |
| `data_core_selection/` | 数据结构/容器/Actor 组件/资源管理 |
| `endpoint_update/` | 对外端点/自动更新 |
| `engineering_ci_test/` | 测试/验收/CI 拓扑/分析器 |
| `file_io_span/` | 文件 IO/mmap/Span |
| `interaction/` | Git/PR/gh 工具/AI 交互纪律 |
| `persistence_actor/` | 持久化/消息/文件监控 |
| `platform_transport/` | 平台规则/传输回退/Sandbox |
| `script_path_validation/` | 路径/Shell/超时 |
| `security_concurrency/` | 锁/并发/权限/危险分级 |
| `state_machine_serialization/` | 状态机/序列化/错误码 |

场景速查（我要做 X → 读哪些编号）见 docs/README.md「场景索引」；项目架构总览（依赖图/组件表/中间件清单）见仓库根 [README.md](README.md#项目架构索引)。

## 7. 速查片段（项目风格金标准）

```csharp
// 风格以《JCC-A 条例》（ADR 0241）为上位法，相邻同域代码为准；基础格式见 .editorconfig；GlobalUsings 统一声明，业务文件内不写 using
// JSON：RelaxedJsonSerializer 单一入口，禁止手写字符串拼接
// 异步：await ... .ConfigureAwait(false)；禁止 AsyncOperation 后面 fire-and-forget
// 资源：IAsyncDisposable + await using；Dispose 体内禁止 fire-and-forget（ADR 0112）
```

```bash
# 真机验收（ADR 0080）：真实运行，报告原样输出
artifacts/bin/JoinCode/Debug/net10.0/jcc.exe -p "触发目标路径的提示词"
JCC_DEBUGLOG=1 JCC_ALLOW_DIRECT_FALLBACK=1 artifacts/bin/JoinCode/Debug/net10.0/jcc.exe -p "..."   # 打点
# GitHub：
jcc gh pr list --limit 3 ; jcc gh pr checks 123 ; jcc gh run view 123 --log --filter error
```

- 验收手段全集：jcc 真机运行、打点取证、MockServer 联合（[ADR 0077](docs/implemented/adr/engineering_ci_test/0077-mockserver-jcc-joint-testing.md)）、门禁脚本、`Run-Acceptance.ps1`、GIF 录制、computer use。
- 基准对比四问（专家隐性实践/原始素材/方法工具/独立验证）与流程模板：[TASK072](docs/implemented/task/TASK072-基准对比调研代理提示词模板-四问深度版.md)。
- flaky 处理：拆分确定性/时序两部分；时序问题构造重试 16 次并延长时间；遇到 bug 不隐瞒必须报告。
- 修复任务收尾：有未完成工作或缺陷时，用 ⚠️ emoji 提醒用户。
