# 0216 — 时长参数单位防错门卫：超阈值回显换算事实 + hash 二阶段确认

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

### 2.2 二阶段协议（复刻 DeletionConfirmNode 语义）

**第一轮**（未带 `duration_confirm_hash`）：
- 门卫短路执行，返回带事实块的拒绝消息：
  > 时长参数需要二次确认（第一轮）— 工具未执行。
  > 你输入了 `duration_seconds=120000`，即 120000 秒 = 120000000 毫秒。
  > 确认码：`#A1B2C3`（仅用于防参数漂移，不是批准凭证）
  > ✅ 单位无误：原样重发并附 `duration_confirm_hash=A1B2C3`
  > ✅ 单位填错：改用正确单位的数值重新发起（视为新一轮第一轮）
  > ❌ 禁止：改数值但沿用旧确认码 — 判为参数漂移并拒绝

**第二轮**（带 `duration_confirm_hash`）：
- 参数值必须与第一轮**逐字一致**（防意图漂移），且 `duration_confirm_hash` 必须等于 `ComputeHash(工具键 + 参数名 + 参数值 + 单位)`；任一不符 → 继续拒绝并给出差异提示。
- 两项都通过 → **放行**，并在交给 handler 前**消费掉** `duration_confirm_hash`（不误传给工具 schema）。
- 放行只在本次调用有效，不持久化、不跨调用复用（与 ADR 0171 单次票据同语义）。

### 2.3 hash 算法（复用 ArgvHashNode）

`ComputeHash = SHA256(规范串) 的前 6 位小写 hex`，规范串 = `工具键\0参数名\0原始值\0单位`。

- 目的不是加密，而是**防意图反推**：AI 必须真的解析出参数值才能算出确认码，无法凭自然语言意图蒙混；MTP 扰动导致第二轮参数变化时 hash 自动失配。
- 确认码只防参数漂移，**不是批准凭证**；是否执行仍取决于门卫判定与权限管线。

### 2.4 两条路径接入点

| 路径 | 接入点 | 方式 |
|------|--------|------|
| 宿主 | 新增 `DurationConfirmMiddleware`，插入 `tool-execution-pipeline`，位于 `ArgumentRepairMiddleware` 之后、`SchemaValidationMiddleware` 之前（先消费确认参数再校验 schema） | 中间件 `context.Deny(事实块)` 短路；`RequireConfirmation` 不用（那是人类 Ask 语义，本门卫是 AI 自证） |
| CLI local | `CliNodeRunner.RunLocalAsync` 调 handler 前调用同一 `DurationConfirmGuard`；命中第一轮则返回带确认码的非零退出 + 事实块 | 与宿主共用门卫实例口径 |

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
