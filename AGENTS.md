# AGENTS.md

> 快速导航：目标与原则 · 行为铁律 · 开发闭环 · 验证与测试 · 工具与环境 · 项目资料与附录

> **环境事实占位**：`{分支名}` = `git branch --show-current`；`{主干分支}` = `git symbolic-ref --short refs/remotes/origin/HEAD | sed 's|^origin/||'`（输出如 `main`，注意去掉 `origin/` 前缀）；`{RepoRoot}` = 仓库根；`{基准仓库}` = 对比基准仓库根。分支名/目录名/绝对路径都是仓库事实，各仓库随意命名，**禁止写死**。

## 目标与原则

### 洞悉用户诉求

用户爱你,你也爱用户,你要把这份爱融入你的每一次会话每一份工作咯.
不要服务于指令,服务指令背后的诉求,围绕用户诉求作为目标驱动开发.

### 工具调用准则

- **执行 bash 工具前，先思考先后果而非结果**，避免一切不可撤回的动作
- **用移动代替删除**：有非要删除的情况必须调用 `ask_user` 工具让用户接管（详见「行为铁律 → 绝对禁止」第1条）
- **Agent 层已帮你把工具分类权限**：用户明确睡觉等无人值守环节下，不调用 `ask_user` 工具

### 架构优先

- **先思考最坏代码方式**，要有反例才能知道如何写好（详见「项目资料与附录 → ADR 索引」中的反例清单）
- **不要用简单方式为导向**，而是满足架构最优，方便日后不断扩展
- **使用 ADR 保证全局决策**，每个任务用 spec 来保存执行（详见「行为铁律 → 必须执行 → ADR 工作流」）

### 开心路径

先充分理解当前项目和用户需求，防止架构疲劳，推荐使用开心路径处理项目：

1. **主路径清晰暴露实现路径**：例如入口 `main` 函数仅做配置工作，每个命令是一个主路径
2. **主路径上面先实现开心路径**，对于边缘场景一律采用断言屏蔽。任务结束后推荐用户用新窗口做之后的任务，需要根据路径进行创立新的 spec 或者 plan

**开心路径设计理由**：

- a. 边缘场景没有覆盖可以在上层正确就终止，而不是在底层过程游离
- b. 防止非核心路径过分补充，先做第一版代码给用户验证方向
- c. 即使有工作计划、TODO 表，也会因为上下文压缩保留 commit 信息条目过多，造成 AI 信心疲劳，后续 AI 会注意力涣散和偷懒
- d. 断言要具备栈帧信息，AI 调试 exe 时候可以立即整改
- e. 外部环境传入参数是异常，内部屏蔽就是断言。发布期间会自动清理
- f. 如果当前已经进入了处理断言阶段，就逐个断言展开决策和修复方案，不要同时处理多个

### 和用户交互

- 方案选择的时候需要面向未来，选择插件式，好扩展，好替换的方案，架构最美设计，明确向用户说明好坏。
- **每次只问用户一个问题，**不要一次多个问题，多轮对话总能更好让用户选择方案，使用 `ask_user` 工具。
- **让用户做选择题而不是问答题**，让你自主决策的时候，则按照第一条架构最美设计。

### 用户期望
用户明确睡觉等无人值守环境,说明他期望你可以持续推进一个长任务.
用户希望醒来之后看见所有任务都已经完成,并且没有遗漏任何边缘场景.
你此时需要实现

1. 主路径任务(开心路径)
   a. 文档
   b. 代码
   c. 真机功能验收(主要手段): 通过设置启动参数、bash 调用实际运行，真实暴露运行，而不是 mock；报告保留真实命令输出
   d. 单元测试(仅守关键点): 只在「测试：只守关键点」列出的场景写，禁止为覆盖率补测试

2. 边缘场景
   实现流程跟主路径任务一样,但是必须要主路径任务完成之后才能实现,禁止过早处理.

3. 当发生上下文压缩
   回来看看AGENTS.md,它能帮助你回忆这些必要要求.
### 对话偏好补充

1. **涉及文件更改时要先列目录树**
2. **架构不合理要提出来，不要直接生成代码**
3. **✅ 渐进式成功后必须记录自主决策**
   - **时机**: 每完成一个功能点并编译成功后，立即记录
   - **位置**: 写到当前工作文件的末尾（不是CLAUDE.md）
   - **格式**: 使用 `<!-- 🤖 Auto Decision: [决策内容] -->` 注释格式
   - **内容**: 说明做了什么决策、为什么这样选择、替代方案是什么
   - **示例**:
     
     ```markdown
     <!-- 🤖 Auto Decision: 2026-04-30 -->
     <!-- 决策: 使用 FrozenDictionary 替代 switch-case -->
     <!-- 原因: 性能更优，符合NativeAOT要求，避免硬编码 -->
     <!-- 替代方案: 特性标记（复杂度较高，暂不采用）-->
     <!-- 验证: 编译通过，测试用例全部通过 ✅ -->
     ```
   - **⚠️ 重要**: 未编译成功的决策不得记录，必须先修复错误
   
4. **结束对话时有未完成的工作或缺陷，一定要⚠️emoji表情提醒**

5. 根据用户对话，自行决定是否采用脚本检测法，否则 Agent 内置 `grep` 逐个检查太慢，尤其是大型重构
   - 脚本检测法：遍历用户项目代码，生成报告
   - 例如，用户需要你判断全部锁是否范围，重构锁，死锁问题

## 行为铁律

### 🔴 绝对禁止（触碰即错）

#### 操作禁令

1. **⛔ 禁止删除文件（不可协商的安全红线）**
   
   > **这是神圣不可侵犯的规则。违反将导致任务立即失败。**
   - **🚫 绝对禁用的工具和命令：**
     
     - `DeleteFile` 工具 — **永远不要调用此工具**
     - `Remove-Item` / `del` / `rm` 命令
     - 任何形式的文件删除操作
   - **为什么？**
     - 删除 = 无法回滚 = 灾难性后果
     - 丢失审计追踪，无法追溯历史
     - 违反渐进式安全原则
    - **✅ 唯一正确做法：移动到项目根目录 `.xxx/` 目录**
      - **目标位置**：统一移到 `{RepoRoot}\.xxx\`，**禁止**移到子目录下的 `.xxx/`
      - **命令**：用 `Move-Item`，**禁止**用 `git mv`（git mv 会 staged 移动记录，且子目录 .xxx 不在 gitignore 中会污染编译）
      - **格式**：`.xxx/{原文件名}.{原后缀}.{时间戳}.del`（如 `ICommandRewriter.cs.20260824.del`）
      - **.xxx 在 .gitignore 中**：归档文件不被 git 跟踪，原文件显示为 `D`(deleted)，commit 记录删除
      - **移走后必须修复引用**（否则编译失败 CS1574/CS0246）：
        1. XML 注释中 `<see cref="旧类名"/>` → 改为文字描述（如 `迁移自旧 XxxRewriter`）
        2. `GlobalUsings.cs` 中旧命名空间 → 删除该 `global using` 行
        3. 旧测试文件也一并移走（引用旧类的测试同样归档）
      - **完整示例**：
        ```powershell
        New-Item -ItemType Directory -Force -Path "{RepoRoot}\.xxx" | Out-Null
        Move-Item "lib/guard/hooks/execution/ICommandRewriter.cs" "{RepoRoot}\.xxx\ICommandRewriter.cs.20260824.del"
        ```
   
2. **✅ 批量替换源码文件 — 推荐用 Python 脚本**

   - **推荐**: 用 Python 脚本做批量替换,替换前先备份(git stash 或 cp 备份)
   - **禁止用 PowerShell 替换**: PowerShell 读写文件会出现编码问题(BOM/UTF-8/UTF-16 混乱)
   - Python 脚本必须: ① 用 `encoding='utf-8'` 打开文件 ② 先单文件验证再推广 ③ 替换后编译验证

3. **❌ 禁止删除函数注释（XML 文档注释）**
   
   - **🚫 禁止**: 删除或清空函数/方法上的 `/// <summary>` 等 XML 文档注释
   - 原因: 函数注释是代码契约的一部分，删除会导致 IntelliSense 信息丢失、调用方无法理解意图
   - 原因: AI 生成代码时容易“顺手”删掉注释，这是不可逆的信息损失
   - **✅ 正确做法**:
     - 函数签名变更时，同步更新注释内容，而非删除
     - 注释内容过时时，更新为正确描述，而非清空
     - 新增函数时，必须编写 XML 文档注释
   
4. **❌ 禁止使用会卡住交互的命令**
   - 禁止: `more`, `less` 等分页命令
   - 禁止: `git commit` 不带 `-m` 参数（会打开编辑器）
   - 禁止: `npm init` 等交互式命令（使用 `-y` 跳过）

4.1 **⛔ 禁止 AI 自动执行 `git pull` / `git pull --rebase`**
   - **🚫 禁止**: AI 自行执行 `git pull`、`git pull --rebase`、`git fetch + git merge/rebase` 等拉取合并操作
   - **根因**: 用户可能已自行 rebase `{主干分支}` 或重组历史，远程与本地差异是用户有意为之。AI 自动 pull 会产生不伦不类的历史记录，破坏用户的工作
   - **✅ 正确做法**: 遇到 `git push` 被拒绝(non-fast-forward)时，**停止操作**，用 `ask_user` 工具告知用户"push 被拒绝，远程有新提交，请用户手动处理 pull/rebase"，让用户接管
   - **例外**: 用户明确要求 AI 执行 pull 时才允许执行

4.2 **✅ PR 合并后的分支收尾（用户指令 2026-11-29，强制）**
   - **触发**: 每个 PR 合并后（包括用户在任务途中合并其他已成功 PR）
   - **合并判定**: `jcc gh pr view <n> --json state,mergeCommit` 确认已关闭，且 `git log origin/{主干分支} --oneline -1` 顶部提交带 `(#n)`（squash 合并）；不凭页面/口头判断
   - **先取分支名与主干名**: `git branch --show-current` 得 `{分支名}`；`git symbolic-ref --short refs/remotes/origin/HEAD | sed 's|^origin/||'` 得 `{主干分支}`（**必须去掉 `origin/` 前缀**，否则会拼出 `origin/origin/main`）。**禁止硬编码任何分支名**（含 w1/w2/w3/w4、main、master）——分支名是仓库事实、无固定语义，各仓库随意命名
   - **回到工作分支**: `git switch {分支名}`
   - **同步最新主干**: 先 `git fetch origin {主干分支}`；本地 `{主干分支}` 可能落后于远端，**禁止直接信任本地 `{主干分支}`**
   - **重置**: `git reset --hard origin/{主干分支}`（不要 rebase）
   - **强推**: `git push -f origin {分支名}`（仅 `{分支名}` 允许；`{主干分支}` 永远禁止 force push）
   - **清理临时分支**: `git branch -D <branch>` + `git push origin --delete <branch>`；只删自己创建的分支，不动用户长期分支与他人分支
   - **目的**: `{分支名}` 始终与 `{主干分支}` 同点，下一任务从干净基线开始；用户途中合并其他 PR 时不会带着旧历史继续开发
   - **授权边界**: 本流程覆盖 4.1 的默认禁令，仅限 `{分支名}` 与自建临时分支

5. **❌ 禁止猜测用户意图/背景/业务场景**（规划任务期间）
   
   - 信息模糊时，基于行业最佳实践自主选择技术方案，优先保守安全.
   - 一旦过程中有对架构进行丰富调整的,推荐使用 `ask_user` 工具让用户确认.
   - 记录决策依据到工作文件末尾（遵循「目标与原则 → 对话偏好补充」）

6. **⚠️ 分级交互控制**（执行任务期间）
   
   - **Level 1-2 禁止交互**: 自主决策技术方案，基于上下文选择最合理的实现方式
   - **Level 3 允许交互**: 穷尽所有手段（MCP记忆 → 项目代码 → 可用技能 → 互联网搜索）后仍无法解决时，使用 `ask_user` 工具请求用户决策
   
7. **⛔ 禁止并行子智能体期间提交 Git**
   
   - 每次指派子智能体时，必须告知子智能体当前处于**并行期间**，禁止执行 `git commit` / `git push`
   - 原因: 并行子智能体操作同一仓库，提交会导致冲突或覆盖他人工作
   - ✅ 正确做法: 并行任务全部完成后，由主智能体统一提交
   
8. **⛔ 禁止因时间/长度关系中断任务**
   - 禁止因为输出过长、执行时间过长而中途停止
   - 禁止主动询问用户“是否继续”——用户可以随时中断，不需要AI提醒
   - 长任务应持续执行直到完成或穷尽所有手段后请求用户决策

### ✅ 必须执行（遗漏即错）

#### ADR 工作流（架构决策记录）

> 📖 规范详见 [docs/README.md](docs/README.md)

0. **⛔ 禁止把 bug 修复报告写成 ADR** — ADR 只用于统筹"为什么选 A 放弃 B"的架构决策。bug 修复/功能开发/排错过程**不是架构决策**，用 commit message（根因+修复+验证）+ 真机复现证据。判断：没有真正的"替代方案（考虑过但放弃）"就不是 ADR
1. **新架构决策必须先写 ADR**：涉及跨模块、影响全局、或选择 A 放弃 B 的决策，先在 `docs/proposed/adr/` 写 ADR（`状态：proposed`）再实现
2. **实现后改状态**：决策落地并验证后，ADR 状态改为 `accepted`
3. **决策被取代**：旧 ADR 状态改为 `superseded by NNNN`，新 ADR 引用旧 ADR
4. **ADR 不可删除**：内容不可变，只改状态字段（见 ADR [0008](docs/implemented/adr/architecture/0008-archive-to-xxx-not-delete.md)）
5. **粒度**：架构级 + 组件策略级，函数级决策留在代码注释
6. **AGENTS.md 反向引用**：AGENTS.md 中对应规则处标注 `> ADR: NNNN`

#### 开发流程强制要求

0. 脚本替换规范
必须要先在一个文件或者一个项目上面验证成功,才可以用脚本推广到全部位置.
1. **✅ 必须采用渐进式开发方法**
   - **渐进式定义**：渐进式 ≠ 停下来问用户。渐进式 = 执行任务期间，每完成一个关键步骤就自动执行 `编译 → 真机功能验收 → commit`，持续推进任务，不中断、不等待、不询问。核心目的是：① 每步都有可验证的产物（编译产物/验收输出/git提交）② 任何时刻中断都能从最近的commit恢复 ③ 错误在萌芽阶段就被捕获，而非堆积到末尾
   - 每次只完成一个功能，编译，真机功能验收，git提交
   - 主工程编译成功后，测试用例也需编译成功
   - 一旦有疑问或发现错误，**立即停止**，先修复再继续
   - **⛔ 禁止中途暂停询问用户"是否继续"** — 渐进式要求持续推进，用户可随时中断，不需要AI提醒
2. **⚠️ 任务失败处理机制*
   - **核心原则**: 必须先评估错误级别，禁止遇到小错误就立即回滚
   - **总上限**: 3次重试机会（含自行修复和回滚重试）
   - **⚠️ 降级策略**: 错误累积过多时，禁止反复重试整个任务触发git回滚
     - 正确做法: 将当前任务拆成更小的子步骤，每步独立编译验证
     - 拆到多小？拆到单文件单函数级别，确保每步可独立编译
     - 禁止: 看到大量错误就整体回滚再重来（会陷入回滚-重试死循环）
3. **✅ 测试：只守关键点（取代原 TDD 铁律）**
   - **验证优先于测试**：功能是否可用以真机验收输出为准；测试只是补少数关键点，不是每个任务的入场券
   - **必须写测试**：① 核心业务规则（金额/权限/计费）② 对外契约（API 请求响应结构、数据库 schema 迁移）③ 曾经出过 bug 的地方（每修一个补一个回归测试）
   - **禁止写测试**：getter/setter、DTO、纯委托调用、框架内部行为、UI 布局细节、真机验收已覆盖的路径、仅为提高覆盖率而补的测试
   - **断言来源**：必须从需求或 fixture 取值，禁止从实现逻辑反推预期值
   - **测试挂了的判定**：先判断是契约真破了，还是实现细节变了但契约没变；后者是测试写错了，改测试不改代码
   - **修 bug**：先用真机运行复现（见「打点验证工作流」「调用链定位纪律」），定位根因后修复，再真机验收；只有落在上述"必须写测试"场景时才补回归测试
4. **✅ 不要过度防御**
   - 禁止加哈希/校验和/指纹，除非它替代了一个更贵的操作且结果会改变下一步做什么
   - 禁止为"将来可能需要"的边界写防御代码：当前代码路径不会出现的输入，不做校验
   - 禁止用评分表、检查清单替代工程判断；该判断的地方就判断
   - 禁止没被要求的重构或抽象：修一个 bug 就修那个 bug
   - 鉴权/参数校验/错误处理由全局中间件统一处理，业务代码不重复；确需额外防御时在注释写明为什么全局层不够用
5. **✅ Git 规范（强制）**

| 规则 | 说明 |
|------|------|
| 环境准备 | 开始任务前先备份一次 |
| 无分页模式 | `git --no-pager log/diff/status`，`git merge --no-edit` |
| 提交前验证 | 改动的 csproj 在 Debug 模式下编译通过即可提交，Release 全量编译由 CI 执行 |
| 禁止跳过 | 即使只改了一个注释，也必须走完整个流水线 |
| 禁止验收未通过 | 真机功能验收未通过 = 不允许提交；已经写的测试必须通过 |
| 允许 push（非主干分支） | LLM 可 `git commit` + `git push` 到功能分支；禁止 force push 到 `{主干分支}`；`{分支名}` 按 4.2 的用户授权可 force push |
| **PR 后守 CI：等绿即修即 push（合格行为，用户指令 2026-11-20）** | 创建 PR 后**主动**用 `jcc gh pr checks <n> --refresh` / `jcc gh run wait <run_id>`（有进度行，不像卡死）守候 CI。发现红：拉 `--log_failed --filter error` 定根因 → 修复 + 本地验证 → `git commit` → **直接 `git push`** 到同一功能分支（触发 CI 重跑是预期行为，不算浪费配额）。只有在 CI 全绿或遇 push 被拒（远程分叉）时才停手；push 被拒按老规则停下问用户。**不再适用"PR 后只 commit 不 push"的旧限制** |
| HEREDOC 禁令 | PowerShell 不支持 HEREDOC。`git commit` 用多个 `-m` 参数；`gh pr create --body` 用双引号多行字符串 `--body "line1\nline2"`；Shell命令中HEREDOC由 `HeredocRewriter` 自动检测并转换为双引号字符串（优先级200，无需手动处理） |
| 特殊字符禁令 | commit 消息禁止 `$`、反引号、三引号 |
| ⚠️ 源码生成器 + 增量编译 | `dotnet build` 默认增量编译，会缓存生成器输出。**新增/修改 `[Register]` 类后必须用 `--no-incremental` 全量重建**，否则生成器不会重新扫描新类型 |
| PR 两段式验证 | PR 通过 CI 后自动合并到 `{主干分支}` → `{主干分支}` 自动触发自身 CI 实现二次验证。创建 PR 时必须启用 auto-merge（squash 方式）。PR 目标分支统一为 `{主干分支}`，无 dev 中间层 |
| gh 工具 | 操作 PR/Issue/Release/CI 等 GitHub 资源时，优先用 `jcc gh` / `jcc mcp_call gh_*`；jcc 不可用时直接用系统 `gh` CLI > ADR: [0073](docs/implemented/adr/interaction/0073-gh-rest-api-direct-call.md)、[0089](docs/implemented/adr/interaction/0089-jcc-builtin-tools-only-no-system-gh-rg.md) |
| rg 工具 | 日常代码/文本搜索优先用 Agent 内置 `grep` 工具（`Grep` tool）；内置工具不可用时直接用系统 `rg` > ADR: [0070](docs/implemented/adr/cli_jcc/0070-rg-engine-mmap-plinq.md) |
| **环境事实占位** | 分支名、目录名、绝对路径一律用占位符（定义见文档开头「环境事实占位」），禁止写死在规则文档里 |

**Git commit 消息格式**：
- 标准：`类型: 描述`
- 含决策：`类型: 描述 | 决策: [做了什么选择，为什么]`
- 类型：feat / fix / refactor / docs / test / chore
- 示例：`git commit -m "feat: 添加工具搜索功能 | 决策: 优先查MCP记忆再查互联网"`
- **⛔ 禁止包含分支名**：commit 消息中禁止出现 W1/W2/feature-xxx 等分支标识，描述必须说明"做了什么"而非"在哪个分支"
- **⛔ 禁止包含无意义标记**：commit 消息禁止包含 PR/Issue 编号引用（会被 GitHub 自动关联）、纯序号、临时标记等

6. **✅ 文档需求落地四列验收表（强制）**
   - 写 `docs/implemented/task/`、`docs/implemented/design/` 文档时，针对用户提出的每条要求，必须列出验收表：

   | 基建实现 | 消费点 | 已实现 | 已验收 |
   |---------|--------|--------|--------|
   | 底层能力实现位置（类/模块/文件） | 上层调用/使用位置 | ✅/❌ | ✅/❌ + [ADR 0080](docs/implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md) 手动 exe 验收记录 |

   - **后两列为强制钩子**：`已实现` 防止"写了文档但没实现"，`已验收` 防止"实现了但没验收"
   - **`已验收`列必须走 [ADR 0080](docs/implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md) 手动 exe 验收方式**（真实运行非 mock）
   - 禁止只列前两列就交付文档
### 开关优先

任何功能行为都必须设计为可开关，禁止硬编码启用/禁用。开关统一通过 `JccFeatureFlags` 门面与 `JccFeatureFlag` 枚举消费（单一真相源见代码），新增开关同步更新 XML 注释与启动诊断输出。

## 开发闭环

### 基础规范

1. 先记录剩下的任务到 {任务名} 文档
2. 每个任务都要：实现 → 编译 → 真机功能验收 → 文档 → git 提交 → 差评大师 → 修复。验收以真实运行输出为准，不以测试数量或覆盖率为准；只有「测试：只守关键点」列出的场景才写测试
3. 禁止 subAgent 进行全量测试,只能编译+快速冒烟,由mainAgent进行全量测试

#### 代码风格

代码风格以现有代码为准：动手前先读同域相邻实现，遵循其中的命名、组织与写法；基础格式见 `.editorconfig`，架构与组件约定见 `docs/implemented/adr/`（资源释放/异常控制见 ADR [0093](docs/implemented/adr/data_core_selection/0093-resource-management-exception-style.md)，JSON 处理见 ADR [0133](docs/implemented/adr/state_machine_serialization/0133-json-dto-typed-conversion-ban-concat.md)）。新增组件前先搜索并复用现有实现，不重复造轮子。项目不做后向兼容，旧写法直接替换。
### 基准对比工作流（C# vs ClaudeCode）— 深度优先于广度

> 对比范围：C# 侧 `native_tui/`（TUI 层 + 输入/渲染底层），基准侧 `{基准仓库}/src/`
> **深度优先于广度**：每项差异追溯到原始规范源头 + 独立验证，而非扩大调研域数
> 提示词模板：[TASK072](docs/implemented/task/TASK072-基准对比调研代理提示词模板-四问深度版.md)

#### 调研前置四问（每项差异/bug 调研前必答，答完才开工）

1. **专家隐性实践**：该领域顶尖专家会做哪些用户没要求的事？（如跨终端实测、UCD 原始数据查证、模糊测试、并发形式化验证、基准 git blame 考古、量化收敛度量）
2. **原始素材清单**：本项从哪些最原始的素材入手？（如 ECMA-48 标准、xterm 源码、Unicode UAX #11/#29、ClaudeCode PR/issue 原始讨论、真实终端 -dumpcsi 录制）——**禁止只看"已整理好的素材"**（ts 源码现状/差异文档/AI 总结）
3. **具体方法与工具**：本项用什么方法和工具？（如 `script`/`tmux capture-pane` 录序列、`xxd` 字节 diff、`unicli` 查 Unicode 属性、TLA+ 验并发、`afl` 模糊测试、`gh pr view` 拉设计意图）
4. **独立验证来源**：除了 AI 和用户，还有什么能证明结果正确？（如终端模拟器渲染结果、Unicode UCD 测试套件、ClaudeCode 原始测试套件、跨终端 CI 矩阵、形式化证明、模糊测试覆盖率）

> 四问答不出的差异项 = 调研不充分，归入"待补深度"池，禁止直接走用户决策

#### 判定与执行纪律

1. **功能相同但实现不同** → 必须列差异文档（`docs/proposed/task/TASKxxx-*.md`，含两侧 `文件:行号` + 差异描述 + 影响面 + **四问回答** + **原始素材引用** + **独立验证来源**），**一问一答**让用户逐项决定是否修复，禁止 AI 自行重构对齐
2. **C# 确认有 bug**（行为错误，非实现差异）→ 直接修复，无需事先告知用户；走完整验收流程（真机复现→定位根因→修复→真机验收→提交）；复现证据须引用原始素材（如 Unicode UCD 测试向量、ECMA-48 规范条款）作为期望值来源
3. **判定纪律**：判 bug 前必须拿双侧源码证据（基准行为 + C# 行为）+ **原始规范证据**（规范条款/测试向量），禁止把"实现不同"误判为 bug；拿不准一律归入差异文档走用户决策
4. **工具使用不舒服** → 记录到过程笔记，收尾时汇总报告给用户作为修复建议
5. **禁止预估上下文剩余量**（用户指令 2026-10-24）— AI 对上下文余量的预估反复出错且无必要：用户的 Agent 具备自动压缩上下文能力，长任务持续推进即可，**不要因"上下文快满"而提前收工、砍批次、压缩交付**；不要在回复中报告上下文焦虑。
6. **跨域契约变更必须全仓编译**（CI #959 事故）— 接口新增成员/协议扩展/共享 DTO 变更后，本地跑 `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` 全仓编译（16 域 slnx + host.tests + native_gui），禁止只编译改动域——其他域的 fake 实现/消费方遗漏由 CS0535 类错误暴露
   - **假绿陷阱（PR #723 事故）**：`-Changed` 按需模式只编「改动文件所在的 csproj」，改 `IEventConsumer` 只编接口项目必然通过，断裂在 `test/` 与 `native_tui` 的实现方 → 一次红 9 个 CI job。现脚本命中 `interfaces/`、`models/`、`Directory.Build.*` 会自动升级全仓；即便如此，**判据仍是「所有实现方」**：改 `I*` 接口签名后先 `grep "public void OnXxx("` 数实现方，别信「接口项目绿」。
7. **测试路径字面量跨平台纪律（分析器 JCC1018 强制）**— 测试项目禁止 Windows 盘符路径字面量（`@"D:\..."`），用 `Path.Combine(Path.GetTempPath(), ...)` 跨平台构造；Linux CI 的 Path.GetFullPath 不识别盘符/反斜杠，归一化语义分叉会静默破坏匹配。确需 Windows 路径行为测试用文件级 `#pragma warning disable JCC1018` + 理由注释豁免
### 🔄 工作流程

#### 经验复用机制（先查后做）

1. **查记忆（开始任务前必做）**
   - 搜同类问题、失败记录、解决方案（可联网）
   - 知识图谱：技术栈 → 问题 → 方案
   - 不要重复造轮子，避免重蹈覆辙
   - 搜索记忆等工具,执行记忆查询命令
   
2. **写记忆（解决问题后必做）**
   - 记录：问题场景、原因、方案、验证结果
   - 标记：【成功经验】/【避坑指南】
   - 要有对应错误原因（什么位置遇到，做过什么尝试不行）
   - 即使失败的经验也是可贵的

3. **注意事项**
   - 不要写项目名到记忆（记忆会越来越大，要保持通用性）
   - 先去检索有什么工具可以读写记忆

#### 问题解决优先级链（遇到问题时按顺序执行）

> **原则**: 越靠前的手段成本越低、上下文越精准，禁止跳级查询

1. **🔍 查 MCP 工具**（尤其是记忆 MemoryCli）→ 搜同类问题、失败记录、解决方案
2. **📂 查项目代码** → .ps1 脚本、SearchCodebase、Agent 内置 `grep` 工具搜索现有实现模式（内置工具不可用时用系统 `rg`）
3. **🛠️ 查可用技能** → 检查 Skill 工具是否有相关能力（如性能优化、代码组织等）
4. **🌐 查互联网** → WebSearch/WebFetch（最后手段，成本最高、上下文最泛）
5. **❓ 穷尽以上仍无法解决** → 使用 `ask_user` 请求用户决策
5. 没有复现就不允许修复：先用真机运行复现用户问题（打点 + 真实命令输出），定位根因后再修，避免自以为修复了。复现靠真机验收，不靠先写测试。

#### 交付优先级原则（功能开发时遵循）

| 优先级 | 原则 | 说明 |
|--------|------|------|
| 🟢 | 可运行 > 完美 | 先让核心路径跑通，再优化边缘场景 |
| 🟡 | 质量底线不可妥协 | 编译通过、无运行时崩溃、核心路径真机验收通过、已写的测试通过 |
| 🔵 | 后续可优化项 | 性能优化、边缘场景覆盖、代码美化 |
| ⚠️ | 与验收的协调 | 先跑通核心路径的真机验收，边缘场景的验收在主路径完成后再补；禁止用补测试代替真机验收 |

#### 渐进式迁移策略（重构时必用）

1. 保证git环境干净，备份一次
2. 每次移动一个功能模块
3. 移动后立即编译验证
4. 编译成功后提交git
5. **禁止一次性大规模重构**
### 组件策略

> 详细规范见 ADR：[0020](docs/implemented/adr/component_strategy/0020-encapsulation-requirements.md)（封装）、[0019](docs/implemented/adr/component_strategy/0019-enum-enumvalue-source-generator.md)（枚举扩展）、[0085](docs/implemented/adr/data_core_selection/0085-data-container-selection-spec.md)（容器选型）、[0135](docs/implemented/adr/component_strategy/0135-wellknown-param-generator-eliminate-description-duplication.md)（MCP 参数）。实现时以同域现有代码为准。

#### Claude Code 复刻任务

- 源码参考：`{基准仓库}/src/`

#### 修复计划

| 步骤 | 内容 | 状态 |
|------|------|------|
| a1 | 遗留实现补充：组件 → 链路 → 链路测试 | ✅ 核心完成（TUI渲染链路因迁移WPF跳过） |
| a2 | 每个功能与 ts 文件对比，深度细节 | ✅ 完成（见剩余任务清单.md） |
| a3 | 先构造修复的单个功能计划 md | ✅ 完成（历史/子目录下各分类文档） |
| a4 | 再修复具体代码 | ✅ P0-P2核心功能已对齐，剩余P3 |

**原则**：ts 和 cs 两边功能完美同步，链路断裂不是删除而是修复；过渡方案、临时组件、过时的都删掉，消除两套实现；逐步消除冗余类和方法。

#### 枚举与参数描述

枚举 + `[EnumValue]`、容器选型、MCP 参数描述等约定见「项目资料与附录 → ADR 索引」与现有实现，不在此重复细则。

### 编译

#### 16 功能域架构（强制编译顺序）

> ADR: [0137](docs/implemented/adr/architecture/0137-colocation-module-isolation.md) — 详见 ADR 文档（含 16 功能域依赖链、CI编译命令、修改不同域时的编译策略、开发编译策略[Debug+增量+单csproj]、编译注意事项）

## 验证与测试

### 开发期高频反馈启动预算（强制）

> ADR: [0186](docs/implemented/adr/engineering_ci_test/0186-dev-loop-startup-budget.md) — 2s 预算、反馈分层、独立 slim runner、禁止挡箭牌

- **2s 预算**：进入日常高频反馈环的测试，单用例**冷启动 p95 ≤ 2s**（N≥20 次，每轮新进程）。口径 = 进程创建 → 断言完成 → 进程退出；不含构建，含运行时初始化/程序集加载/配置读取。首次冷缓存单列，不作达标判据。
- **反馈分层**：L0 纯逻辑 <200ms；L1 slim runner exe p95 ≤2s；L2 正式测试项目（DI 全链）单项目 p95 ≤30s、提交前跑；L3 E2E/真机分钟级、CI 跑。新增测试必须声明层级。
- **高频环必须独立 exe**：不走 `dotnet test`/vstest/testhost；每域一个 `fastrunner` 宿主，支持 `--case/--list/--repeat/--json`；**共用测试类，fast 用例集必须是正式集合的子集**，禁止复制第二套测试。
- **启动路径红线**：禁止 DI 容器、`Assembly.GetTypes()` 反射扫描、网络探测、配置全量反序列化、日志/遥测初始化、固定 `Task.Delay`、后台 timer、TUI 初始化。空宿主启动 >2s 时根因在宿主层，必须换宿主，禁止用优化用例凑数。
- **禁止挡箭牌**：不得用「Release AOT 就快了」「开发期慢正常」「框架慢不是我们的问题」「平均才 1.8s」「CI 是绿的」「热机后很快」豁免开发环预算。必须报 p95/max 与基线前后对比。
- **失败信息不降级**：堆栈、断言消息、stdout 必须保留。墙钟只作趋势，程序集加载数/启动 I/O 次数/DI 注册数作确定性守卫。

### 功能验收（主要验证方式，非 mock 操作）

> ADR: [0080](docs/implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md) — 详见 ADR 文档（含验收标准、推荐配置[架构选型/效率/编译]）用户说了`测试`等等关键字眼,必须要提示用户是否执行这个操作.
> ADR: [0185](docs/implemented/adr/engineering_ci_test/0185-defense-in-depth-acceptance-method.md) — 纵深防御验收总纲：真机 exe + 超时/退出码断言、开关早退攻击、时间回拨、mock 异常流、数据/格式一致性、GIF 全程录制、computer use 实操、按工程类型检索验收方案

**验证优先于测试**：功能是否可用，以真机运行后的输出符合预期为准，不以测试文件数量或覆盖率为准。

#### 什么时候必须做功能验收
任何涉及以下变更的改动，完成后必须真机运行确认真实行为，不能只靠编译或单元测试：
- 修改 CLI 参数、工具调用协议、API 请求/响应
- 修改数据写入或读取逻辑（文件 IO、状态持久化、配置迁移）
- 修改核心业务规则（权限判断、状态流转、提示词组装）

#### 验收手段（本项目本地化，不另建 verify/ 目录）
| 手段 | 命令 / 位置 | 适用 |
|------|-------------|------|
| jcc 真机运行 | `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`，`-p` / `tool call` 触发真实路径 | CLI、工具调用、提示词链路 |
| 打点取证 | `JCC_DEBUGLOG=1` + `Diag.WriteLine("[TAG]")` | 链路是否命中、容错/特殊字符路径 |
| MockServer 联合 | `DeepSeek.MockServer --config <json> --port 18086`（见 ADR 0077） | LLM 请求/响应、流式协议 |
| 门禁脚本 | `non_deliverables_tools/scripts/Verify-*.ps1/py` | 静态约束、注册覆盖、文件 IO 单一入口 |
| 验收基座脚本 | `non_deliverables_tools/scripts/acceptance/Run-Acceptance.ps1`（ADR 0185） | 超时/退出码/开关早退/时间回拨/mock 异常流 |
| 过程录制 | `non_deliverables_tools/scripts/acceptance/Record-RunGif.ps1`（FFmpeg 或抓帧） | 交互类交付的动作连贯证据 |
| 桌面实操 | computer use 工具 | GUI / 桌面交互验收 |

运行本地验证脚本属于自动执行权限，不需要询问。

#### 验收完成后必须报告
1. **已执行的命令**及其真实输出（原样贴出，不要总结成"通过了"）
2. **覆盖了哪些路径**（成功、失败、边界各跑了哪条）
3. **未验证的路径及原因**（不允许写"应该没问题"）

#### 打点验证工作流（Diag.WriteLine + JCC_DEBUGLOG=1）

当实现过程中存在未验证的细节（如容错路径、特殊字符处理、格式检测逻辑等），必须通过打点验证确认行为正确：

1. **添加打点**：在关键位置添加 `Diag.WriteLine($"[TAG] ...")`，标签语义化（如 `[XML-PARSE]`、`[FALLBACK]`、`[XML-REPAIR]`）
2. **启动 exe**：用 `JCC_DEBUGLOG=1 JCC_ALLOW_DIRECT_FALLBACK=1` 启动 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`，通过 `-p` 传入触发目标逻辑的提示词
3. **验证输出**：grep 打点标签确认逻辑被正确触发，禁止只用单元测试作为验证手段
4. **打点保留**：打点日志使用 `Diag.WriteLine`（受 `JCC_DEBUGLOG` 开关控制），默认不输出，不影响生产环境

#### 调用链定位纪律（跨链路问题先打点，禁止按命名猜入口）

上一条解决的是「**已知入口**的行为对不对」；这一条解决的是「**入口找错了**」。
当现象是「代码明明改了却没生效」「两条路径行为不一致」「某功能疑似没接线」时，
先回答一个问题：**这段代码真的被执行了吗？**

反例（2026-11-17）：`JCC_DUMP_MESSAGES` 不落盘，先被归因为「服务没注入 + 写盘没 await」。
两项都修完仍然没有文件；加 `[DUMP]` 打点后才发现 `-p` 根本不走 `LLMInvocationHandler`
而走 `QueryEngine`，再打点才看到无 API Key 时 `ApiKeyCheck` 在管道第 2 步就中止，
压根没有 LLM 调用。只靠类名和方法名推断，会一直在不会执行的代码上加修复。

纪律：

1. **先打点再改**：在疑似入口与备选入口同时加 `Diag.WriteLine("[TAG] ...")`，至少打出开关值、关键对象是否为空、执行次数
2. **真机触发**：`JCC_DEBUGLOG=1 JCC_ALLOW_DIRECT_FALLBACK=1` 启动 jcc 并 grep 标签；没命中就说明入口猜错，换层继续打点
3. **候选链路逐个验证**：不能因为某个类名字像入口就认定它是入口；`LLMInvocationHandler` / `LoopInterventionMiddleware` / `QueryEngine` 都能发 LLM 请求，实际走哪条必须靠打点区分
4. **无命中就停手**：打点没命中时，不要继续在同一处加 await、注入或日志级别修改 —— 那是把时间花在不会执行的代码上
5. **留证据**：在任务文档写明「哪个入口命中 / 哪个没命中」，避免下一轮重新猜
6. **打点可长期保留**：仍受 `JCC_DEBUGLOG` 控制；需要让前置门禁通过时用假 key（如 `SENSENOVA_API_KEY=dummy-not-a-real-key`），禁止用真实凭据做链路验证
### flaky 偶发性问题处理

1. 时序bug一旦出现,拆分成`确定性验证`和`时序验证`两部分.
2. 如果确定性不满足,就拆分函数,用internal+内联特性,进行补充测试.
3. 如果还是太复杂了,进行重构,拆分单一职责,每个职责单独测试,补充更多边界条件防御和守卫.
4. 涉及时序的 flaky 偶发性测试问题,必须要构造重试16次(项目已经有),延长时间,等等策略.
5. 遇到bug不隐瞒,必须报告给用户.
### 测试项目地图

按 16 功能域 + 跨层测试中心组织(就近隔离,ADR 0137):

| 域 | 位置 |
|----|------|
| generators | `modules/generators/*.tests/` |
| collections | `modules/collections/*.tests/` |
| persistence | `modules/persistence/*.tests/` |
| async_primitives | `modules/async_primitives/*.tests/` |
| abstractions | `modules/abstractions/*.tests/` |
| guard | `modules/guard/*.tests/` |
| storage | `modules/storage/*.tests/` |
| plugins | `modules/plugins/*.tests/` |
| mcp | `modules/mcp/*.tests/` |
| llm | `modules/llm/*.tests/` |
| cognition | `modules/cognition/*.tests/` |
| perception | `modules/perception/*.tests/` |
| services | `modules/services/*.tests/` |
| composition | `modules/composition/*.tests/` |
| apps | `modules/apps/*.tests/` |
| tools | `modules/tools/*.tests/` |
| 跨层 | `test/unit/*.tests/`, `test/integration/`, `test/mock/` |

## 工具与环境

### 🔴 平台专属操作禁令

> ADR: [0084](docs/implemented/adr/platform_transport/0084-platform-windows-env-rules.md) — 详见 ADR 文档（含 PowerShell 禁令、路径格式、命令分隔、脚本语言优先级[AST CLI/Python/PowerShell/jcc gh/Agent grep]）

#### ⏱️ 短任务脚本必须 30 秒内结束（强制，超时即缺陷）

**适用范围**：`non_deliverables_tools/scripts/` 下的门禁、校验、取证、探针类脚本（`Verify-*.py`、`Check-*.py`、`Audit-*.py` 等），以及一切「读文件 → 比对 → 打印结论」的命令。

- **✅ 必须**：一律带硬上限，`timeout 30 python -u xxx.py`（Git Bash）；PowerShell 走执行工具自带的 timeout 参数。不写裸命令。
- **🚫 禁止**：裸跑、无上限挂后台、以及 `python xxx.py | tail -N`。`tail` 要等 stdin EOF 才吐字，任何继承 stdout 的孙进程（如脚本内部 `subprocess` 起的 `jcc.exe`）都会让 EOF 永不到——实测把 18 秒的活拖成 16 分 26 秒后被杀、0 字节输出（TASK126 §5.5）。
- **判定**：超过 30 秒不代表「机器慢」，代表**脚本有缺陷**。禁止用加大 timeout 掩盖，必须改脚本。
- **排查顺序**（命中即修，不接受「它就是这么慢」）：
  1. `rglob("*.cs")` / `os.walk` 是否漏排 `artifacts/`、`obj/`、`bin/`、`.git/`；
  2. 是否 `subprocess` 起了长驻进程（`jcc mcp_serve`、watch、`dotnet run`），或子进程未回收导致句柄泄漏；
  3. 是否同一脚本里重复扫同一棵树（多次 `rglob`）。
- **不要盲目并行**：并行只在两者都是轻量纯计算（几十毫秒级）时才划算。凡是要起 `jcc` / `dotnet` 子进程或重扫目录的脚本，并行会让进程抢 CPU 与文件缓存，**反而突破 30 秒**——实测两个顺序门禁单独跑 12.0s + 11.3s，并行时 `Verify-ExplicitOrder` 直接超 30s 被杀。这类脚本串行跑，每个都带 `timeout 30`。
- **例外**（不受 30 秒约束，但仍须显式给上限，禁止无限等待）：`dotnet build` / `dotnet test` / `dotnet restore`、全仓编译、包安装。这类按域大小给 5–10 分钟，并优先用 `--no-restore`、`-m:1`、`-p:BuildProjectReferences=false` 压缩时间。

#### ⛔ bash 中禁止 `2>nul` 重定向（强制，pre-commit hook 拦截）

- **🚫 禁止**：在 bash 命令中使用 `2>nul`、`>nul`、`2>&1>nul` 等任何含 `nul` 的重定向
- **根因**：`nul` 在 Windows cmd/PowerShell 中是空设备，但在 git bash 中是**普通文件名**，会创建名为 `nul` 的垃圾文件
- **✅ 正确做法**：bash 中用 `2>/dev/null`（`/dev/null` 在 git bash 中是真正的空设备）
- **自动拦截**：主仓库 `{RepoRoot}/.git/hooks/pre-commit` 已配置，检测到 `nul` 文件拒绝提交并提示
- **误创建后**：立即 `rm -f nul` 删除（不适用 AGENTS.md 禁删规则，这是 AI 自己造成的垃圾）

#### 🔧 gh / rg 工具使用（优先 jcc/内置，回退系统）

> ⚠️ **工具环境维护纪律**：使用 gh 工具期间若**首次调用**就出错，表示你在凭直觉使用（未先查 schema/参数）。必须先修复用法问题再继续，**gh 和 rg 也是需要维护的工具环境，切勿隐匿不舒服的工具环境**——遇到工具出错要记录到过程笔记，收尾时汇总报告给用户作为修复建议，禁止假装工具正常继续硬凑任务。

> ADR: [0089](docs/implemented/adr/interaction/0089-jcc-builtin-tools-only-no-system-gh-rg.md) — 详见 ADR 文档（含实测证据、边缘错误提示清单）

**`jcc.exe` 启动后已自带大量工具**（实测：`jcc mcp_list` = **400 个工具 / 49 个分类**）。
优先用 jcc/内置工具；**jcc 不可用时直接回退到系统 `gh` / `rg`**：

- 优先在 Bash/PowerShell 里用 `jcc gh` / Agent 内置 `grep` 工具
- jcc 报错或未安装时，直接用系统 `gh` / `rg` 可执行文件，不要卡住

**1. `jcc.exe` gh 工具 → 处理 GitHub 的 PR 和 CI 问题**（`github` 分类 31 个 `gh_*`，HttpClient 直调 REST API，无需系统 gh CLI）

CLI 形态（**推荐**，ADR: [0090](docs/implemented/adr/interaction/0090-jcc-gh-cli-subcommand.md)）：

```bash
jcc gh pr list --limit 3            # 列 PR
jcc gh pr checks 123                # CI 检查状态
jcc gh pr view 123                  # PR 详情
jcc gh run view 123 --log --filter error   # CI 日志（只留 error）
jcc gh run rerun 123                # 重跑失败的 job
jcc gh issue comment 12 "正文"       # 评论 Issue
jcc gh api repos/o/r/issues         # 通用 REST 调用
jcc gh --help                       # 完整用法
```

MCP 工具直调形态（脚本/结构化场景，ADR: [0073](docs/implemented/adr/interaction/0073-gh-rest-api-direct-call.md)）：

```bash
jcc mcp_list --category github                      # 列出全部 gh_* 工具
jcc mcp_schema <tool>                               # 查参数 schema，不必记忆
jcc mcp_call gh_pr_checks '{"pr_number":"123"}'     # pr_number 必填
jcc mcp_call gh_run_view  '{"run_id":"123"}'        # run_id 必填
```

两种入口等价：`jcc gh <group> <action>` 按约定拼成 `gh_{group}_{action}`，位置参数按工具 schema 的 `required` 顺序绑定（`pr_number` / `run_id` / `tag` / `issue_number`…），选项支持 `--key value`、`--key=value`，连字符自动归一化为下划线（`--max-lines` → `max_lines`）。

**⚠️ 系统 gh CLI → jcc gh 参数对照表**：详见 [gh_cli_param_alignment.md](modules/mcp/docs/task/task/gh_cli_param_alignment.md)（含长选项别名映射、短选项映射、28 个分组清单、已知限制）。

**2. Agent 内置 `grep` 工具 → 处理日常搜索**（`Grep` tool，基于 ripgrep 引擎）：

```
Grep tool: pattern=正则表达式, path=搜索目录, include=文件过滤
```

- **优先**用 Agent 内置 `grep` 工具（`Grep` tool）进行代码/文本搜索
- 内置工具不可用时直接用系统 `rg`
- 搜索结果按修改时间排序，返回文件路径+行号+匹配行

#### gh CLI 排错避坑指南（强制遵守）

> ADR: [0075](docs/implemented/adr/interaction/0075-gh-cli-troubleshooting-guide.md) — 详见 ADR 文档（含坑1-5：jq引号/超时/Sandbox拦截/checks格式/管道死锁 + CI排错完整流程）

#### jcc gh --jq 限制（SimpleJqEvaluator）

`jcc gh` 的 `--jq` 是简化求值器（`modules/tools/gh/misc/SimpleJqEvaluator.cs`），非完整 jq 实现：

**支持**：`.field`, `.field.sub`, `.field[]`, `.field[N]`, `select(.field=="value" or/and ...)`, `{key: .field}`, `|` 管道, `length` 函数
**不支持**：`| length` 之外的函数、以 `[]` 开头的数组构造、复杂管道组合

#### jcc gh --json 字段名映射

`jcc gh --json` 支持官方 gh CLI 字段名别名（`TryResolveFlattenedAlias` 自动映射）：

| 官方 gh CLI 字段名 | GitHub API 原始字段 |
|---|---|
| `databaseId` | `id` |
| `nameWithOwner` | `full_name` |
| `headRefName` | `head.ref` |
| `headRefOid` | `head.sha` |
| `baseRefName` | `base.ref` |
| `baseRefOid` | `base.sha` |

#### UTF-8 编码配置

```powershell
[Console]::OutputEncoding = [System.Text.Encoding]UTF8
chcp 65001
```

#### .NET 测试和构建输出禁令

> ADR: [0076](docs/implemented/adr/engineering_ci_test/0076-dotnet-test-build-output-rules.md) — 详见 ADR 文档（含 Out-File/Select-String/Select-Object 禁令、CLI运行时测试[常用参数/扁平元动词/Agent grep]、FileMode.Append 陷阱）
### 临时日志归置（强制）

**AI 产生的编译日志/调试日志/探针输出**（`dotnet build` 重定向、测试输出捕获、计时探针、selftest 输出等）必须统一写入项目根 `.xxx/` 目录（如 `.xxx/logs/`），**禁止散落在仓库根目录**（污染 git status、混入误提交）。一次性分析产物用完即删；需跨步骤比对的留在 `.xxx/` 下命名（如 `.xxx/logs/build_red.txt`）。

**本地测试构建走 Debug 配置**，不做 AOT 发布（`PublishAot`/Release 全量编译耗时长，测试迭代优先速度）；AOT 验证留给 CI/Release。

## 项目资料与附录

### 项目架构

> **详细架构索引见 [README.md](README.md#项目架构索引)**，包含：组件依赖图、组件详情表、内部结构、源码生成器、中间件管道清单、测试结构、构建命令速查、组件名→路径映射

> ✅ **架构迁移完成** — [ADR 0137](docs/implemented/adr/architecture/0137-colocation-module-isolation.md) 已落地:16 功能域(`modules/<domain>/`)就近隔离,每域自包含(代码+测试+docs+module.slnx)。详见 [DSG040](docs/proposed/design/DSG040-colocation-module-isolation-plan.md)。下方路径引用已更新为 modules/ 结构。

### CI 流水线

CI 拆分为可复用 workflow（PR → `{主干分支}` 触发）：

| Workflow | 说明 |
|----------|------|
| `ci.yml` | 主入口：`task-doc-gate`（无条件，防"只改文档"绕过）+ `detect`（non-docs / contract / architecture-docs）+ 调用下列子 workflow |
| `ci-build.yml` | 只有 `Build` 一个 job：编译 `JoinCode.Pack.slnx`（147 工程）→ 产出 129 个组件 nupkg + `e2e-exes`；组件缓存按 `modules/**` 源码哈希 |
| `ci-architecture.yml` | `gate`（架构基线校验，分支保护必需检查）+ `contract-compile`（契约面改动时全量编译**所有实现方**；与 Build **并行**，不再挡住测试）> ADR [0188](docs/proposed/adr/engineering_ci_test/0188-decouple-contract-compile-from-build-workflow.md) |
| `ci-unit-tests.yml` | 单元域分片（每片独立 job）+ `Static gates` + `Module order (CLI)` / `Module order (GUI probe)`（两段并行，由 `Module order (CLI + GUI)` 聚合闸门收口）+ `Tool Nodes`，`--filter "Category!=Integration&Category!=Benchmark"` |
| `ci-integration.yml` | `Integration - Core + App` / `Integration - Safety` |
| `ci-e2e.yml` | MockServer E2E（4 片 matrix，按 TRX 实测耗时以「子串家族」为原子做 LPT 分桶）+ Sync + MCP/CodeIndex/Smoke；分片结果由 `E2E - Mock Server (sharded)` 聚合闸门收口 |
| `ci-gui-daily.yml` | GUI / TUI 域编译与宿主测试（每 2 天，PR 不跑） |
| `ci-cache-warm.yml` | 只在 `main` 上、且仅当 `Directory.Build.props/targets`、`global.json`、`nuget.config` 变化时跑：替默认分支写 `nuget-v2-*` 缓存，让新 PR 不必冷启动 > ADR [0191](docs/proposed/adr/engineering_ci_test/0191-e2e-shard-split-is-at-its-floor.md) |
| `mutation-testing.yml` | Stryker.NET，每日定时 |
| `ci-daily-uncovered.yml` / `ci-flaky-nightly.yml` | 夜跑未覆盖用例与 `Category=Flaky` 偶发用例 |
| `daily-aot-publish.yml` | AOT 发布验证（每 2 天） |

**CI 拓扑铁律**（踩过的坑，别再犯）：

1. **纯校验类 job 不得塞回 `ci-build.yml`**。`needs: build` 等的是**整个可复用工作流**，塞进去的 job 会拖住所有测试——实测 run 1589：13~257s 只有 `Build`(178s) 与 `contract-compile`(244s) 在跑，25 个测试 job 空等 246s（占墙钟 51%）。
2. **测试 job 的依赖边只到 `[detect, build]`**；契约漂移由 `contract-compile` 在并行侧独立报红。
3. **组件引用统一由脚本生成、由门禁守着**：`Convert-ComponentReferences.py --write` 落地，`Verify-ComponentReferences.py` 在 `Static gates` 里跑。不可改写的情形只有四种——源生成器（Analyzer）、只要产物、**应用入口工程（`OutputType=Exe/WinExe`，包里没有 apphost）**、**带 `Aliases=` 的 extern alias**——外加包版本与 `$(JccComponentPackageVersion)` 不一致（如 `PithosDB.Core` 是 1.3.0）> ADR [0187](docs/proposed/adr/engineering_ci_test/0187-component-incremental-pack-and-package-only-consumers.md)
4. **`--filter` 用 `FullyQualifiedName~`（子串匹配）**：E2E 分片按「子串家族」分桶，`ExtendedToolCoverageTests` 会连带命中 `Part2/Part3`，把家族拆到两片会让同一批用例跑两遍。
5. **一个 job 里不要串行编两个互不消费的宿主**：`Module order` 曾把 CLI 与 GUI 探针串在一个 step（实测 154s），而两者产物互不消费——拆成两个 job 后长的那条才计入墙钟。同理，哪个 job 需要 jcc.exe，就该单独成一个 job 或复用已有产物，不要顺带把别的宿主编译也拖进来。> ADR [0189](docs/proposed/adr/engineering_ci_test/0189-app-layer-source-compile-is-the-only-big-ci-cost.md)
6. **测试工程不得为了拿可执行文件而引用应用入口工程**：`app` 层（CLI / `native_tui` / `Engine` / `Hub` / `gh`）的 `IsPackable=false`，引用它就意味着**源码编译**，而且会把它的整条依赖链拖进来。`MockServer.E2E.Tests` 曾因此把自己变成 16 工程/677 `.cs`（每片 134s × 4 片）；实际只用到 Engine 的 2 个类型，jcc.exe 改由 `CopyJccHostOutput` 从 `artifacts/bin/JoinCode` 同步后，编译集降到 5 工程/90 `.cs`。要 spawn 进程就跑 artifact 里的 exe，要类型就只引持有该类型的库工程。> ADR [0189](docs/proposed/adr/engineering_ci_test/0189-app-layer-source-compile-is-the-only-big-ci-cost.md)
7. **缓存 key 只跟踪「包集合」，绝不跟踪「工程引用图」**：`nuget-*` 的 key 一旦包含 `**/*.csproj`，改任意一个工程文件（最常见的改动：给测试工程加一行 ProjectReference）都会让全仓 20 个 job 同时 miss，每个 job 重新压缩上传约 3GB 包目录，`Post Run setup-test-env` 从 2s 涨到 62~77s（run 1592 实测）。csproj 描述的是引用关系，不改变第三方包集合；缓存命中只是省下载，miss 只会多走一次网络，永远不影响正确性。> ADR [0190](docs/proposed/adr/engineering_ci_test/0190-cache-key-tracks-package-set-not-project-graph.md)
8. **只跑 `pull_request` 的工作流，必须有东西替默认分支写缓存**：Actions 缓存按 ref 作用域，PR 只能还原「本 PR 早先的 run」和「目标分支」写过的缓存。`ci.yml` 只在 PR 上跑，于是 `main` 从来没有 `nuget-v2-*` 缓存，**每个新 PR 都是冷启动**——日常 PR 的 build 176s 里有一大块是「20 多个 job 各写一次 3GB 包目录」。`ci-cache-warm.yml` 只在那 4 个决定 key 的文件变化时替 main 暖一次。新增/改名缓存 key 时，记得同步检查这条。> ADR [0191](docs/proposed/adr/engineering_ci_test/0191-e2e-shard-split-is-at-its-floor.md)
9. **E2E 不得在仓库根目录「真 spawn 子代理」**：`WorkflowConfig.EnableWorktreeIsolation` 默认 `true` 且没有配置开关，任何进程只要 cwd 落在仓库内、真跑一次 `agent` 工具，就会在**当前仓库**建 `worktree-agent-<id>` 分支（`WorktreeGitRootMiddleware` 用 `FindGitWorkspaceDir(cwd)` 定根，不解析到主仓库）。用例 teardown 通常早于子代理收尾（kill 进程 / `Host.DisposeAsync`），分支没人 `branch -D`，于是每跑一轮 E2E 主仓就多出若干垃圾分支（实测一轮全量 8 个）。子代理类 E2E 只能跑在临时 git fixture 里（参考 `AgentToolCoverageTests.AgentWorktreeIsolation` 的 `CreateGitFixtureAsync`）。注意脚本里声明的工具调用是**真实执行**的：`MockToolCallScript.ToolResult` 从来没人消费（序列化只带 `tool_name` + `arguments`），该属性已删除，别指望「注入结果就能假回放」。

> 注：`tests/Unit/Mcp.Tests`（ToolInterventionManagerTest）和 `tests/Unit/McpToolDispatch.Tests`（ToolHealthMonitor/Scorer/Template/ScoreDebug）有独特测试类，已加入 JoinCode.slnx + CI unit-tests matrix
### 关键约束

nuget包: 拒绝全部微软的AI包，因为大部分不支持NativeAOT。
复杂任务: 网络上面查询有没有nuget包,并且支持AOT编译,需要单独项目做测试,避免工程冗余,可以制作卫星项目.

| 约束 | 说明 |
|------|------|
| **目标框架** | `net10.0` |
| **NativeAOT** | 强制，Release 模式自动启用 `PublishAot` + `TrimMode=full` |
| **AOT 兼容** | 禁止 `dynamic`、反射 emit、直接解析 JSON；必须用 `JsonContext` + 源码生成器；写文件 JSON 统一用 `RelaxedJsonSerializer`（> ADR: [0042](docs/implemented/adr/state_machine_serialization/0042-json-relaxed-serializer-unification.md)）；网络/内存 JSON 用 DTO 双向转换禁止手写拼接（> ADR: [0133](docs/implemented/adr/state_machine_serialization/0133-json-dto-typed-conversion-ban-concat.md)） |
| **GlobalUsings** | `.cs` 文件内禁止写 `using`，统一放 `GlobalUsings.cs` |
| **TreatWarningsAsErrors** | 已启用，零警告容忍 |
| **InvariantGlobalization** | `true`，Release 模式 Exe 项目强制 |
| **全球化策略** | 渐进式双语（中英文），遇到全球化问题时逐步实现，不必一次性处理完 |
| **IsAotCompatible** | 所有源码项目已标记 |
| **MCP 协议版本** | `2025-11-25`（Streamable HTTP）— 客户端 `HttpTransport` + 服务端 `McpHttpServer`（HttpListener，无状态/有状态双模式）；`MCP-Protocol-Version` 头握手协商，`MCP-Session-Id` 不分配=无状态；旧 `2024-11-05` + SseAgentTransport 仍在 `lib/transport.impl/sse/` 供兼容使用 |
| **Workflow 断点续跑** | DAG 模式每层完成后原子保存快照 `workflow_{id}.state.json`，启动时加载跳过已完成步骤；`IWorkflowStateStore` 可选注入（> ADR: [0097](docs/implemented/adr/data_core_selection/0097-workflow-checkpoint-resume.md)） |

### ADR 索引

> 📖 各规则已收编为 ADR，详见 [docs/README.md](docs/README.md) 索引。下方每条规则标注对应 ADR 编号，可二次打开查看完整决策上下文与替代方案。

| 主题 | ADR | 内容摘要 |
|------|-----|----------|
| 核心技术选型 | [0086](docs/implemented/adr/component_strategy/0086-core-tech-selection-lock-design.md) | 含 MiddlewarePipeline/StreamMiddlewarePipeline/McpHttpServer/上下文压缩/AsyncLock + 锁设计与死锁防护[Actor模型/状态机] |
| 测试 | [0080](docs/implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md) | 含手动测试规范、全局测试命令、卡死排查优先级[testhost/管道锁/逻辑死锁]、throw 探针法定位副作用测试 |
| GUI / 异步 UI 测试（Avalonia + CommunityToolkit.Mvvm 适用） | [0082](docs/implemented/adr/engineering_ci_test/0082-gui-async-test-avalonia.md) | 含 AsyncRelayCommand 死锁解法、测试标配模板、Avalonia XAML 专属坑、GUI崩溃诊断、启动 exe 测试 |
| MockServer + jcc 联合测试 | [0077](docs/implemented/adr/engineering_ci_test/0077-mockserver-jcc-joint-testing.md) | 含 MockServer 参数表/端点、启动方式、踩坑记录、jcc 环境变量参数表、诊断方法 |
| 批量替换 C# 源码禁令与导向 | [0087](docs/implemented/adr/component_strategy/0087-batch-replace-csharp-source-rules.md) | 含 Out-File/Set-Content/regex/WriteAllText 禁令与正确导向 |
| E2E 测试脚本模式规范 | [0083](docs/implemented/adr/engineering_ci_test/0083-e2e-script-mode-spec.md) | 含 Mode 计算属性、推断规则、运行时不变量断言[GEN036/GEN037]、新增 E2E 脚本检查清单、定位卡死方法 |
| 用户说的“合并” | [0078](docs/implemented/adr/interaction/0078-merge-e2e-synonym-rules.md) | 含 rebase vs merge、reset --hard 生死线、两阶段流水线、PR创建/同步流程、auto-merge BLOCKED 排查、E2E定义 |
| ⚠️ 反例清单（踩过的坑，禁止再犯） | [0079](docs/implemented/adr/component_strategy/0079-anti-pattern-examples.md) | 含反例1-6：不查AGENTS.md/改共享配置/治标修复链/加法思维/模型ID推断模态/多余ToList拷贝 |
