# TASK184 — 文档体系重组与 AGENTS.md 瘦身

> 状态: implemented（2026-12-08 完成，验收见 §5/§6）
> 日期: 2026-12-08
> 决策依据: [ADR 0193](../adr/architecture/0193-docs-governance-and-reading-protocol.md)

## 1. 目标（用户诉求）

1. AGENTS.md 只留必要约束（安全/行为铁律），其余全部改为 ADR 导航；项目风格可通过阅读小片段获得，只有"不注意就会错"的内容才留在 AGENTS.md。
2. ADR 文档重新组织：状态错位归位、过时判定（superseded/archived）、降低 AI 阅读难度。
3. ADR 阅读诱导：任何 AI 先读 `docs/README.md` → `ls docs/implemented/adr/` 掌握目录与数量 → `ls` 命中目录 → 只读命中文件。
4. 任务型 ADR 不再写 ADR：ADR 只承载全局规范/架构决策，一次性执行落 `task/`，方案设计落 `design/`，修复记录落 `fix/`，重构记录落 `refactor/`。

## 2. 现状诊断（2026-12-08 实测）

| 问题 | 实证 |
|------|------|
| AGENTS.md 过时 | 源码 `[Register]` 0 处（ADR 0180 已落地 2026-12-04），AGENTS.md 仍写 [Register] 规则 |
| AGENTS.md 矛盾 | ADR 0089 写"禁止系统 gh/rg"，AGENTS.md 写"jcc 不可用直接回退" |
| 测试策略无载体 | "只守关键点（取代原 TDD 铁律）"在 docs 中零记录；ADR 0006 双层 TDD 仍 accepted |
| 状态错位 | proposed/adr 中 42 个 accepted（含已落地 0180 系列）、4 个 superseded；implemented/adr 中 1 个 superseded（0143-engine） |
| 放错目录 | implemented/task/0009、0013 是真正的 ADR |
| 编号冲突 16 组 | 0138×3、0146×3、0155×3、0143×2、0149×2、0150×2 等（两套序列并行所致；外部引用多，不重排） |
| 任务型 ADR | 0131/0140/0092/0057/0058/0121/0150/0105 共 8 个一次性记录占用 ADR（0176/0109 经代码引用核对后回流 ADR，见 §6.5） |
| 阅读成本 | ADR 总量 206 个约 2.4 万行；docs/README.md 无阅读协议与目录地图 |

## 3. 阶段计划

| 阶段 | 内容 | 状态 |
|------|------|------|
| P0 | 建 TASK184 + ADR 0193（本文件 + 治理决策） | ✅ |
| P1 | ADR 规范化：0009/0013 归位、42 个 accepted 移入 implemented、superseded 归档、任务型降级、0187-0191 转正 | ✅ |
| P2 | 过时判定：0046→superseded by 0180、0006→superseded by 0194、0089→superseded by 0195；0107 补状态 | ✅ |
| P3 | docs/README.md 重写为导航中枢（阅读协议 + 目录地图 + 落点规则 + 编号登记） | ✅ |
| P4 | AGENTS.md 重写（铁律 + 导航 + 速查，实际 174 行） | ✅ |
| P5 | 验证：状态头齐全、计数一致、导航链接可解析、旧规则落点映射表 | ✅ |
| P6 | 0193/0194/0195 转 accepted 并移入 implemented/adr | ✅ |

## 4. 文档落点规则（由 ADR 0193 固化）

| 文档类型 | 落点 | 判据 |
|----------|------|------|
| 全局规范 / 跨模块架构决策 | `docs/{状态}/adr/<主题>/` | 有替代方案取舍，长期约束所有人 |
| 方案设计（未决策/多方案） | `docs/{状态}/design/` | 描述"怎么设计"，可含多个候选 |
| 一次性执行（迁移/对齐/功能实现） | `docs/{状态}/task/` | 有明确完成态，完成后价值递减 |
| 缺陷修复记录 | `docs/{状态}/fix/` | 复现→根因→修复→验收 |
| 重构记录 | `docs/{状态}/refactor/` | 结构调整，行为不变 |

## 5. 四列验收表

> 本任务为纯文档改动，无代码路径；「已验收」= 验证脚本真实运行（输出见 §6）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| docs/README.md 阅读协议 + 目录地图 + 场景索引 + 落点规则 + 编号登记 | AGENTS.md §0 首部指令、全部 AI 会话入口 | ✅ | ✅（verify_docs_nav.py PASS：主题计数与实测一致、AGENTS/README 本地链接 0 缺失） |
| ADR 状态与目录规范化（状态归位/降级/归档/编号登记） | docs 全站导航、后续 ADR 新增 | ✅ | ✅（全量扫描：implemented 177 个全 accepted、archived 13 个全 superseded、proposed 14 个全 proposed，0 例外） |
| AGENTS.md 瘦身（672 → 174 行） | 全部 AI 会话入口 | ✅ | ✅（旧规则落点映射见 §6.2，安全铁律逐条保留） |
| ADR 0193（文档治理）/0194（只守关键点）/0195（工具回退链）/0196（安全 fail-closed） | README、AGENTS.md §0/§3.2/§4.2、SSRF/拦截器代码注释 | ✅ | ✅（四个 ADR 已转 accepted 并归位 implemented/adr） |
| 全站历史坏链清理（677 → 0） | 156 个文件导航头、跨目录相对引用、死链降级 | ✅ | ✅（audit_links.py broken 0，见 §6.4） |
| 代码内 ADR 编号引用核对（1127 处 / 81 个编号） | modules/ test/ build/ .github/ 全部代码注释与脚本 | ✅ | ✅（缺失编号 0、死端引用 0；受影响 7 工程 Debug 编译全绿，见 §6.5/§6.6） |

## 6. 执行记录

### 6.1 搬迁与状态统计（2026-12-08）

| 项 | 数量 | 明细 |
|----|------|------|
| git 重命名搬迁 | 72 | 0009/0013 归位 ADR；42 个 accepted 从 proposed→implemented；4 个 superseded→archived；10 个任务型降级；16 个剩余 proposed 文件按主题入子目录 |
| 新增 ADR | 3 | 0193（architecture）、0194（engineering_ci_test）、0195（interaction） |
| 状态修正 | 8 | 0046→superseded by 0180；0006→superseded by 0194；0089→superseded by 0195；0146(旧稿)→superseded；0141(native-tui bridge)→accepted 降级可选形态；0187~0191 转 accepted；0155(agent-hub)→accepted；0127 退回 proposed（无实现证据） |
| 任务型 ADR 降级 | 8 | task：0140、0057、0058；design：0150、0105；refactor：0131、0121；fix：0092（文件内已加"原为 ADR"注记。0176/0109 于 §6.5 回流） |
| 跨文档链接修复 | 53 处 / 34 文件 | 指向被搬迁旧路径的链接按新位置重算；模块文档 0 处受影响 |

ADR 计数：**before** implemented 141 / proposed 59 / archived 6 → **after** implemented 173 / proposed 15 / archived 13。

### 6.2 旧 AGENTS.md 规则落点映射（防丢失核对）

| 旧内容 | 新落点 |
|--------|--------|
| 环境事实占位 / 洞悉用户诉求 / 工具调用 / 架构优先 / 开心路径 | AGENTS §1、§2（保留） |
| 绝对禁止 1 禁删文件（含 .xxx 格式与引用修复） | AGENTS §3.1-1（保留原文）+ ADR 0008/0192 |
| 绝对禁止 2 禁 pull / 3 PR 收尾 / 4 并行禁提交 / 5 禁猜测 / 6 分级交互 / 7 禁中断+无人值守 | AGENTS §3.1-2~7（保留，补充"禁预估上下文"） |
| 绝对禁止 8 不把 bug 修复写成 ADR | AGENTS §0 + ADR 0193 D3 |
| ADR 工作流（新决策先 ADR / 状态流转 / 不可删除） | AGENTS §0 + docs/README 落点与状态规则 + ADR 0193 D4 |
| 渐进式开发（每功能点编译/验收/提交、失败 3 次上限、降级拆小） | AGENTS §3.2-1 |
| 测试铁律（TDD→只守关键点、断言来源、挂测判定、修 bug 流程） | ADR 0194 + AGENTS §3.2-2/3 |
| 真机验收 / 验收后报告 / 打点验证 / 调用链定位纪律 | AGENTS §3.2-4/5 + ADR 0080/0185 |
| 经验复用与问题解决优先级链 / 记忆写法 | AGENTS §3.2-6（含写记忆） |
| 交付优先级 / 开关优先 / 2s 反馈预算 / 不过度防御 | AGENTS §3.2-7/10/11 |
| 文档四列验收表（旧"必须执行 6"） | AGENTS §3.2-8 |
| 脚本检测法（大型重构生成报告） | AGENTS §3.2-9 |
| Git 规范全表（提交格式/禁分支名 PR 号/HEREDOC/特殊字符/禁跳过/push 范围/PR 后守 CI/两段式） | AGENTS §4.1（表格保留） |
| gh / rg 工具链（含 jcc 优先 + 回退） | AGENTS §4.2 + ADR 0195（取代 0089） |
| 平台专属禁令 / dotnet 输出禁令 / 短任务 30s / 2>nul / 临时日志 / UTF-8 / 批量替换 | AGENTS §3.2-12、§4.2、§4.3 + ADR 0084/0076/0087 |
| 关键约束（AOT/GlobalUsings/警告/全球化/服务装配/MCP/编译） | AGENTS §5 表（[Register] 已按 0180 更正为 YAML 装配） |
| CI 流水线 + 9 条拓扑铁律 | ADR 0134、0187~0191（全 accepted）+ AGENTS §5 两行要点（needs 陷阱、E2E worktree 陷阱） |
| 测试项目地图 / 基准对比四问 / flaky / 修复计划状态表 | §4.3/§7 pointer；修复计划表为历史进度已过时，删除 |
| ADR 索引表（30+ 链接） | AGENTS §6 目录地图 + docs/README 完整地图与场景索引 |

### 6.3 验证记录（真实命令输出）

```
$ python .xxx/verify_docs_nav.py
AGENTS.md: 174 lines
docs/README.md: 173 lines
actual: {'implemented/adr': 173, 'proposed/adr': 15, 'archived/adr': 13}
max ADR number: 195
RESULT: PASS
```

校验项：① AGENTS/README 本地链接全部可解析；② 173+13+15 个 ADR 状态与所在目录一致、状态头 0 缺失；③ README 主题计数与 `ls` 实测一致；④ 0193+ 新编号无重复。

### 6.4 历史坏链清理（2026-12-08 补充完成）

- **清理前**：docs 全站 677 处本地坏链——475 处为 ADR 头部 `adr/README.md` 旧导航行/失效"上游索引"行，202 处为跨目录相对引用错位（含 2 处旧标题）。
- **清理后：0 处**。手段：
  1. **导航头归一**：156 个文件统一为一行 `> 📍 导航: [docs/README.md](相对路径)（唯一入口…）`；删除 145 行指向不存在索引的"上游索引"样板行——被搬迁文件面包屑里的旧状态目录（proposed/implemented）矛盾随之消除；
  2. **相对路径重算**：`docs/` 根相对 22 处、剥离 `../` 后仓库根相对 1 处、唯一 basename 144 处、唯一后缀匹配 9 处（如 `0012-*` → `REF001-0012-*`）、README 6 处、旧标题别名 2 处（0166-streaming-partial-sidecar → transcript-persistence；0167-session-epoch-page-turn → query-identity）；
  3. **死链降级**：13 处指向从未入库的历史文件（0081 七层构建策略、0012 双 IToolHandler 等）降级为纯文本并注明"历史文档，已不存在于仓库"，不虚构目标；
  4. **非文件伪链接**（`[text](url)` 语法示例、表格备注等 10 处）保持原样。
- **复验**：`audit_links.py` → broken total: **0**；标准化导航行 151 处全部可解析；`verify_docs_nav.py` → PASS。
- 历史重号 16 组保留（ADR 0193 D5），导航以目录+文件名为准。

### 6.5 代码内 ADR 编号引用核对（2026-12-08 补充完成）

**动机**：AI 写代码时惯于在注释里留 ADR 编号标记工作位置，需验证代码里的编号是否真实、是否张冠李戴。

**扫描范围**：`modules/ non_deliverables_tools/ test/ build/ .github/` 的 cs/py/ps1/yml/csproj 等，共 **1126 处** ADR 引用、**82 个**不同编号。

| 发现 | 处理 |
|------|------|
| 编号不存在（0109 ×26、0176 ×16） | 两文档内容确为全局规范且被代码当规范引用 → **回流为 ADR**（0109 → data_core_selection，0176 → state_machine_serialization）；降级数 10 → 8 |
| ActorBase 引用 `0125-actor-register-inflight-dispose-guard`（从未存在）+ 0155 旧路径 | 合并为一条正确引用：ADR 0155 + implemented 路径 |
| in-flight 守卫引用 ADR 0125（不存在）共 7 处（ActorBase/BackgroundTaskActor/GatewayActor/GlobalBuildQueue/MailboxBase/BridgeTokenRefresh 测试） | 全部改指 ADR 0155（统一 fire-and-forget 基础设施） |
| IAutoRebaseService 引用 ADR 0018（已被 0038 取代且主题不符） | 改指 ADR 0038（状态机 + 守卫） |
| ServiceRegistrationGenerator JCC4012 "对齐 ADR 0046"（已被 0180 取代） | 改指 ADR 0180（YAML 服务装配单一真相） |
| SSRF / fail-closed 相关 5 文件 6 处 "ADR 0140" | 张冠李戴（0140 为 TUI 渲染与 WebFetch 集成，均无 SSRF 内容）→ 去编号留描述；**已补 ADR 0196 承载该不变量，注释回指 0196** |
| 命令拦截 fail-closed 2 处 "ADR 0140" | 同上，**回指 ADR 0196**（与 SSRF 双闸同篇收口：安全关键路径 fail-closed） |
| fix_modules_broken_links.py 中 0105 旧路径 | 更新为 implemented/design/ 路径 |
| ADR 0142（异步权限确认）状态 proposed 但代码已实现 ConfirmAsync + CLI/TUI 处理器 | 按代码证据 **转 accepted 并归位** implemented/adr/interaction/ |
| ADR 0178（零件目录）41 处代码引用 | 保持 proposed：TASK164 仍 in_progress，状态诚实，不转正 |
| 冲突编号歧义（0138/0141/0143/0146/0150/0155/0156/0171/0173 等 174 处） | 逐组抽查上下文均指向同号 accepted 文档（0143 指向引擎库化起源，历史出处合法）；按登记表政策不重排 |
| `§2.2`/`§1.8` 等 12 处"缺失标记" | 审计脚本误报（章节序号非字面标题），无需处理 |
| doc_migration_plan.json 3 处历史文件名 | 一次性迁移数据，保留原样 |

**复核**：`audit_code_refs` → 不存在的编号 0；`audit_links`（docs）→ 坏链 0；相关工程 Debug 编译通过（见 §6.6）。

### 6.6 编译验证（注释类改动）

受影响工程（仅注释/文档引用改动）：AsyncLock、Abstractions.Agents、Hands.Web、Hands.Api.Tests、Guard.Hooks、McpToolDispatch.Generator、Transport.Impl.Tests。

```
dotnet build <csproj> -c Debug --no-restore
AsyncLock exit=0 · Abstractions.Agents exit=0 · Guard.Hooks exit=0 · Transport.Impl.Tests exit=0
McpToolDispatch.Generator exit=0 · Hands.Web exit=0 · Hands.Api.Tests exit=0
```

首轮 Hands.Web / Hands.Api.Tests / McpToolDispatch.Generator 因 RS1033（诊断描述须以 ASCII 句号结尾）失败——注释改为全角句号触发分析器；改回 ASCII 句号后 7/7 全绿。
