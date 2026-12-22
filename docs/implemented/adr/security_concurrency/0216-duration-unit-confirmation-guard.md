# 0216 — 时长参数单位防错门卫：超阈值回显换算事实 + hash 二阶段确认

> 根因：AI 调用工具填写时长参数时存在单位混淆风险：参数以「秒」声明，AI 却把毫秒数值填进去（或反之），造成 1000 倍数量级错误。真实例子。
> 触发条件：涉及「时长参数单位防错门卫：超阈值回显换算事实 + hash 二阶段确认」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted
- 日期：2026-12-16
- 决策者：用户（2026-12-16：「AI 输入秒和毫秒的时候可能会出错，加防错门卫，超过 120s 要二次确认：你输入了 xx 秒，是 xxxx 毫秒，请回复 {xxHash}」）
- 关联：[ADR 0113/DeletionConfirmNode 的 ArgvHashNode](../../../proposed/adr/security_concurrency/0214-deletion-supervisor-ai-review.md)（复用 hash 范式）、[ADR 0171](./0171-permission-allow-once-execution-ticket.md)（单次票据）、[ADR 0047](./0047-unified-danger-level-classification.md)（分级确认）、[ADR 0168](./0168-cli-tool-central-authorization-and-parameter-policy.md)（CLI 参数策略）、[ADR 0196](./0196-security-critical-fail-closed.md)（fail-closed）
- 影响域：`guard`（门卫核心）、`mcp_tool_dispatch`（宿主中间件）、`abstractions_primitives_tools`（CLI local 接入）、`apps.cli`

## 1. 背景与问题

AI 调用工具填写时长参数时存在**单位混淆**风险：参数以「秒」声明，AI 却把毫秒数值填进去（或反之），造成 1000 倍数量级错误。真实例子：

- `Bash.timeout`（`resources/tools/base.yaml:107`，单位=秒，默认 120）：AI 想等 120 毫秒却填 `timeout=120`，被当成 120 秒。
- `sleep --duration_seconds`（`SystemCommands.cs:55`，单位=秒，上限 1800）：同样的秒/毫秒混淆。

这类错误不会触发 schema 校验（类型是合法整数）、不会触发权限系统（不是危险命令），现有防线全部放行。需要一个**跨越两条工具执行路径**的防错门卫。

关键架构事实（决定门卫落点）：

1. 工具调用分**两条路径**，任一漏挂都能被绕过：
   - 宿主路径：`PermissionAwareToolExecutor.ExecuteAsync` → `tool-execution-pipeline`（15 个中间件，声明于 `resources/composition/nodes/web.yaml`）。
   - CLI local 路径：`CliNodeRunner.RunLocalAsync`（`abstractions_primitives_tools`）**直接调 handler，绕过宿主中间件**；`sleep` 正走此路。
2. 项目已有成熟范式：`DeletionConfirmNode` + `ArgvHashNode`（TASK265）实现「回显客观事实 + SHA256 前 6 位确认码 + 二阶段逐字/hash 校验」。本 ADR 复用同一 hash 算法，不另起炉灶。

## 2. 决策

### 2.1 核心：新增共享门卫 `DurationConfirmGuard`（纯逻辑）

放 `guard/interception/defense`，是**唯一判定真相**；两条路径都调用它，保证同一参数得到同一结论。

- **声明式时长参数目录**：一张 FrozenDictionary，登记「工具键 → {参数名, 单位(Seconds|Milliseconds)}」。
  - `Bash.timeout` = Seconds；`sleep.duration_seconds` = Seconds；`sleep.tick_interval_seconds` = Seconds。
  - 新增长期参数只改这张表，不改门卫逻辑（加法友好、可扩展）。
- **判定输入**：`(工具键, 参数字典, 第二轮回传的 confirm_hash)`。
- **归一化**：把参数值按声明单位换算成**毫秒**与**秒**两个客观量，回显给用户/AI。
- **触发阈值**：换算后的秒数 > `DurationConfirmGuard.ConfirmAboveSeconds`（yaml 默认 **120**）时进入二阶段；未超阈值直接放行。
- **开关**：`JccFeatureFlags.DurationConfirmEnabled`，默认开；关闭时整个门卫 no-op（AGENTS §3.2-10）。

### 2.2 双向二阶段协议（复刻 DeletionConfirmNode 语义 + 取消支路）

**第一轮**（未带 `duration_confirm_hash`）：
- 门卫短路执行，返回带事实块与**双码**的拒绝消息：
  > 时长参数需要二阶段确认（第一轮）— 工具未执行。
  > 你输入了 `duration_seconds=120000`，即 120000 秒 = 120000000 毫秒。
  > 确认码：`A1B2C3`（纯 hex）— 确认按此值执行
  > 取消码：`!D4E5F6`（`!` 前缀）— 作废本次调用，工具不执行
  > ✅ 单位无误 / 确认执行：原样重发并附 `duration_confirm_hash=A1B2C3`
  > ✅ 发现填错 / 改主意：原样重发并附 `duration_confirm_hash=!D4E5F6` 取消本次，再自行重新发起
  > ❌ 禁止：改数值但沿用旧码 — 判为参数漂移并拒绝

**第二轮**（带 `duration_confirm_hash`）：按提供的码分派为两条支路，都可以安全地"不执行"：
- **确认支路**：提供的码 == `ComputeHash(工具键+参数名+原始值+单位)` → **放行**，执行工具。
- **取消支路**：提供的码 == `ComputeCancelHash(工具键+参数名+原始值+单位)` → **取消判定**，工具**不执行**，返回结构化取消回执；AI 据此自行重新发起其他时长或命令。取消是**受控的正常结局**，不是失败/故障。
- **漂移支路**：与两条支路的码都不匹配（含改数值、换单位、伪造）→ 继续拒绝并给出期望码提示。
- 三条支路都要求参数值与第一轮**逐字一致**（码本身已绑定原值，天然实现）；放行/取消都在交付 handler 前**消费掉** `duration_confirm_hash`（不误传给 schema）。
- 判定只在本次调用有效，不持久化、不跨调用复用（与 ADR 0171 单次票据同语义）。

> **为何取消码必须带 `!` 前缀且绑定原值**：① 前缀让两码值域不相交、零碰撞（若只用不同用途盐的 6 位 hash，仍有约 1/1600 万概率确认码==取消码，导致"取消被当成确认执行"）；② 若取消码是全局固定常量（如 `CANCEL`），AI 在后续任何一次调用里带上它就能作废那次调用——等于多开一条绕过口。取消码 hash 部分与确认码共用同一规范串（多一段 `cancel` 盐），保证换值后旧取消码立即失配。

### 2.3 hash 算法（复用 ArgvHashNode）

`ComputeHash = SHA256(规范串) 的前 6 位小写 hex`，规范串 = `工具键\0参数名\0原始值\0单位`；
`ComputeCancelHash = '!' + SHA256(规范串\0cancel) 的前 6 位小写 hex`。

- **前缀分流，值域不相交**：确认码是纯 6 位 hex（`a1b2c3`），取消码带 `!` 前缀（`!d4e5f6`）。`!` 非 hex 字符 → 两码首字符必不同 → **数学上零碰撞**，彻底消除"取消被误判为确认执行"的风险（曾评估过 6 位 hash 用途盐方案有约 1/1600 万碰撞概率）。第二轮回传码首字符即决定意图：无 `!` 走确认校验，有 `!` 走取消校验。
- 目的不是加密，而是**防意图反推**：AI 必须真的解析出参数值才能算出码，无法凭自然语言意图蒙混；MTP 扰动导致第二轮参数变化时码自动失配（取消码的 hash 部分仍绑定原值，防漂移不变）。
- 两个码都只用于**协议分派与防参数漂移**，**不是批准凭证**；是否执行仍取决于门卫判定与权限管线。
- 取消走 `ToolErrorType.Cancelled` + `ToolErrorCode.DurationConfirmCancelled`（CNL004，纳入 `IsExpectedOutcome`）：保留结构化回执给 AI 明确信号，但**不标 Span Error、不算崩溃快照红点**，与"用户取消"同级。

### 2.4 两条路径接入点

| 路径 | 接入点 | 方式 |
|------|--------|------|
| 宿主 | `DurationConfirmMiddleware`，插入 `tool-execution-pipeline`，位于 `ArgumentRepairMiddleware` 之后、`SchemaValidationMiddleware` 之前（先消费确认参数再校验 schema） | 中间件 `context.Result = 结构化回执` 短路：第一轮/漂移 → `SchemaValidation + SV005`；取消 → `Cancelled + CNL004`（不设 Span Error） |
| CLI local | `CliNodeRunner.RunLocalAsync` 调 handler 前调用同一 `DurationConfirmGuard`；命中第一轮返回带双码的非零退出 + 事实块，命中取消返回明确的"已取消、未执行"文案 | 与宿主共用门卫实例口径 |

两处都必须能读写「第二轮回传的 `duration_confirm_hash`」参数；CLI 侧通过 `--duration_confirm_hash` 传入。

### 2.5 fail-closed（对齐 ADR 0196）

- 参数目录无法解析、数值无法转成秒、hash 计算异常 → 按「需要确认」处理，不静默放行。
- 无确认器/无回传码 → 拒绝（不是放行）。
- 门卫只在 `Ask`/`Auto` 等 AI 自证模式生效的判定与权限模式解耦：本门卫是**输入正确性**防线，任何模式下超阈值都要求二阶段（Bypass 也不豁免，因为这是防 AI 输错、不是防越权）。

## 3. 备选方案（考虑过但放弃）

- **A. 只挂宿主中间件**：放弃——`sleep` 走 CLI local 路径，会整条漏掉，恰恰是最高频口子。
- **B. 改各工具 handler 内部各自校验**：放弃——每个工具重复一遍，目录无法统一，新增工具必漏；违反「唯一真相源」。
- **C. 复用 `RequireConfirmation` + 人类 Ask**：放弃——那是权限确认（等人点），本门卫是防 AI 单位输错（AI 自证回码），语义不同；且无人值守模式无宿主无法弹窗。
- **D. 用 danger level 分级拒绝**：放弃——时长输错不是危险命令，危险分级管不到；门卫是独立的「输入正确性」维度。
- **E. 只写提示词软约束**：用户已明确否决（选「工具层硬门禁」）——软约束无法阻止数量级错误真正执行。

## 4. 后果

**正面**：秒/毫秒数量级错误在执行前被拦截；两条路径口径统一；复用现有 hash 范式，无新算法；参数目录可扩展。

**负面 / 风险**：
- 二阶段增加一次工具往返（仅超 120s 时触发，正常路径零开销）。
- AI 若不回传 hash 会卡在第一轮——这是**期望行为**（防御性中断，逼迫重新审视单位）。
- 阈值默认值需随实际误报率校准，故走 yaml 可配。

## 5. 验收标准

1. `Bash.timeout=300`（>120）第一轮被拦、回显「300 秒 = 300000 毫秒」+ 6 位确认码；原样带码第二轮放行。
2. 改数值带旧码 → 拒绝（参数漂移）。
3. `Bash.timeout=60`（<120）直接放行，不触发门卫。
4. `sleep --duration_seconds 300` 经 CLI local 路径同样被拦、回显、确认后放行。
5. 门卫关闭时所有调用直接放行。
6. 真机 `jcc.exe` 输出上述事实块原样可核；slnx 编译 0/0，核心单测通过。
