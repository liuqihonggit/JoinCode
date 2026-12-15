# 0211 — 删除容量事实、路径截断告知与两阶段确认纵深防御

- 状态：proposed
- 日期：2026-12-14
- 复核（2026-12-16）：§2.4 的“hash 匹配即放行”已被 TASK265 / ADR 0214 取代（hash 只防漂移）；§2.3 的 `IWrittenPathRegistry` 未实现；当前实现以 ADR 0213/0214 为准。
- 决策者：用户（2026-12-14 明确三点诉求）+ AI
- 关联：[ADR 0047](../../../implemented/adr/security_concurrency/0047-unified-danger-level-classification.md)（五级分级）、[ADR 0113](../../../implemented/adr/data_core_selection/0113-mtp-perturbation-bash-defense.md)（argv hash 二次确认）、[ADR 0139](../../../implemented/adr/security_concurrency/0139-permission-pipeline-path-boundary-shortcircuit.md)（管道短路）、[ADR 0168](../../../implemented/adr/security_concurrency/0168-cli-tool-central-authorization-and-parameter-policy.md)（参数策略）、[ADR 0171](../../../implemented/adr/security_concurrency/0171-permission-allow-once-execution-ticket.md)（单次执行票据）、[ADR 0196](../../../implemented/adr/security_concurrency/0196-security-critical-fail-closed.md)（安全 fail-closed）、[ADR 0207](../../../implemented/adr/engineering_ci_test/0207-ai-guided-diagnostics-contract.md)（AI 引导式诊断契约）、[ADR 0095](../../../implemented/adr/script_path_validation/0095-unified-path-normalizer.md)（路径归一化）

## 1. 背景

### 1.1 事故事实（外部案例，2026-12-14 用户提供截图）

某 AI 工具在 03:27 打包 Unity 时，传给 `Start-Process` 的 `-survivorBuildOutput F:\ai game 2\...` 未加内层引号，被空格截断为 `F:\ai`，产物实际落在 `F:\ai\20261211-032743-198-Windows`。03:28 该 AI 移走子目录后，**未检查父目录 `F:\ai` 是否原本就存在、是否非空**，误判为新建空目录，执行：

```
Remove-Item -Recurse -Force "F:\ai" -ErrorAction SilentlyContinue
```

结果绕过回收站递归删除整个 `F:\ai`，F: 盘剩余空间从约 20GB 变为 117.07GB。事后自述："本该只删自己建出来的那一个子目录，绝不该对父目录执行 `Remove-Item -Recurse -Force`"。

### 1.2 根因分层

| 层 | 错误 | 现有拦截是否可见 |
|---|---|---|
| 触发 | 路径未加内层引号 → 空格截断（`F:\ai game 2\...` → `F:\ai`） | ❌ 全仓无截断检测；`StrictParseNode` 只查未闭合引号，不查"路径后接裸词" |
| 放大 | AI 对父目录的存在性/非空性做了错误假设 | ❌ `DeletionRiskHandlerBase` 只回显路径字符串，不回显客观容量事实 |
| 执行 | `Remove-Item -Recurse -Force` | ⚠️ 仅 `Execution`（红灯）级：Auto 拒绝 / Ask 确认，**Bypass 放行、Unattended 自动执行** |
| 兜底 | 无回收站、无用户二次确认 | ❌ 删除无"高风险容量"专闸 |

关键判断：**AI 的"这是空目录"是心智错误，不是语法错误**。追问"是否确定？"只会被同一错误世界模型再次确认；唯一能击穿它的是注入客观事实——**该目录 97GB / 12,483 个文件**。这正是用户第 2 点诉求的价值。

### 1.3 现状代码证据

| 事实 | 位置 |
|---|---|
| `Remove-Item` = `file_deletion` / `execution` | `resources/guard/danger_commands.yml:397` |
| 递归强制组合：非根目录 → `Execution`，**仅 `/`、`C:\`、`C:/` 升 `Dangerous`** | `modules/guard/guard_danger_classification/CommandDangerClassifier.cs:590-617` |
| Bypass 分支只挡 `Dangerous`，其余放行并立即 `return` | `modules/guard/guard_permission/tool_handlers/safety/middlewares/DangerousCommandProtectionMiddleware.cs:49-65` |
| Unattended 红灯删除自动执行 + 审计，不弹确认 | 同上 `:226-231`、`:349-364` |
| Shell 防御链的 `DangerousCommandNode` 同样只挡 `Dangerous` | `modules/guard/guard_hooks/execution/interception/defense/DangerousCommandNode.cs` |
| 拒绝消息只含路径字符串 + "建议移到 .xxx/" | `modules/guard/guard_permission/tool_handlers/safety/handlers/DeletionRiskHandlerBase.cs` |
| `ArgvHashNode` 已实现 argv hash 二次确认，但默认关闭且只由 MTP 扰动触发 | `ShellExecutionConfig.cs:59`、`BashDefenseService.RequireArgvHash`、`ShellCommandInterceptionMiddleware` |
| `IFileSystem` 已具备 `EnumerateFiles` / `GetFileLength` / `DirectoryExists` | `modules/abstractions/abstractions_primitives_interfaces/src/IFileSystem.cs:135-162` |
| 全仓无"最近写入路径"登记表、无容量计算服务、无截断检测 | 源码检索无命中 |

## 2. 决策

引入**删除事实层**（事实计算与决策分离），并把它接入现有权限管道与 Bash 防御链，形成三道新闸：

```
AI 发出删除命令
  ↓ ① 事实层 IDeletionFactsProvider：算容量 / 判截断 / 查祖先关系（只读，不改判定）
  ↓ ② 两阶段确认 DeletionTwoPhaseConfirmNode：高危删除须原样重发 + argv hash
  ↓ ③ 容量硬闸 SizeHardGate：≥ 0.5G 全模式拒绝，要求问用户并停止本轮
  ↓ 原权限管道 / BashDefense 链继续（旧的五级分级、路径守卫、单次票据全部保留）
```

### 2.1 单一数据源：`DeletionFacts` + `IDeletionFactsProvider`

新增不可变 DTO（AOT 友好，无反射/无动态）：

```
DeletionFacts {
  string         TargetPath
  long           TotalBytes            // 目录递归累加 / 文件自身长度
  int            FileCount
  int            DirectoryCount
  bool           IsLowerBound          // 扫描预算耗尽，TotalBytes 仅为下界
  bool           TargetExists
  bool           IsNonEmpty
  PathExistsStatus Status               // Found / NotFound / AccessDenied / Unknown
  TruncationVerdict Truncation          // NotSuspected / Suspected / CannotDetermine
  bool           IsAncestorOfSessionCreatedPath
  string         Summary               // 人/AI 均可读："97.1 GiB / 12,483 文件 / 816 子目录"
}
```

- 实现放在 `guard_hooks`，**只依赖 `IFileSystem`**（不引 DI 容器、不引 LLM）。
- 计算规则：文件取 `GetFileLength`；目录逐层 `EnumerateFiles` / `EnumerateDirectories` 累加；跳过 `ReparsePoint`（junction/symlink）防环与防越界计数；路径先用 `PathNormalizer.Normalize` 归一化（ADR 0095），相对路径按命令工作目录解析。
- **扫描预算**：`JCC_DELETION_SCAN_MAX_FILES`（默认 200,000）与 `JCC_DELETION_SCAN_BUDGET_MS`（默认 1500ms）双上限；任一触顶即停止并置 `IsLowerBound=true`，消息显示 `≥ 下界`。这是"实际容量"与"可用性"的折中：下界仍足以越过 0.5G 硬闸。
- **fail-closed**（ADR 0196）：`AccessDenied` / `Unknown` → `IsUnverifiable=true` 且**按超阈值处理**（视为不可核验的大删除，走确认/硬闸）；`NotFound` → 大小 0，正常放行（无可删之物）；通配符目标无法核验 → `Unknown`。
- 同一删除命令在一次判定中**只算一次**；`CommandRiskContext` 增加 `DeletionFacts? Facts` 字段承载结果，供各消息构建器消费（对齐 ADR 0139"唯一数据源"）。当前切片先由 shell 防御链 `DeletionConfirmNode` 消费，权限管道接入列入下一切片。

### 2.2 事实注入消息（用户第 1、2 点：三思 + 路径是否截断）

`DeletionRiskHandlerBase.BuildRejectionMessage` / `BuildConfirmationMessage` 在 Facts 非空时，追加固定结构的事实块（对齐 ADR 0207"诊断必须含根因 + 可执行替换 + 封死替代路径"）：

```
删除目标事实（系统实测，非推测）：
- 路径：F:\ai  ← 你认为是"刚建的空目录"
- 容量：97.1 GiB / 12,483 文件 / 816 子目录
- 是否非空：是
- 路径截断：疑似 —— 命令中出现 path-like token 后接裸词（F:\ai game 2\...）
- 祖先关系：该路径是本次会话已写入路径 F:\ai\20261211-... 的祖先
三思而后行：请逐字回显你要删除的目标与理由，确认它不是父目录/既有数据。
✅ 正确做法：只删本次创建的子目录，或 Move-Item 到 .xxx/
❌ 禁止：换用 rmdir/cmd /c/拆成多次小删除来绕过本拦截
```

事实块由 `IDeletionFactsProvider` 生成，消息构建器只做拼接；禁止在消息层重新计算（避免第二套真相）。

### 2.3 路径截断检测（嫌疑信号，触发二阶段确认）

> **2026-12-14 用户修正（覆盖下文原设计）**：用户明确要求「任何嫌疑都要触发先提示容量，再二度确认」。因此截断/递归/非空/祖先/容量任一命中，都**触发 §2.4 二阶段确认**（先回显容量事实，再要求原样重发 + hash），而不再是「仅事实注入、不拒绝」。原设计「软提示不硬拒」被本条覆盖。
>
> 保留的边界：二阶段确认本身不等于硬拒——第一轮只拒绝并回显事实 + 确认码，AI 原样重发且 hash 匹配即放行；真正不可覆盖的硬拒仅 §2.5 容量硬闸。这样既满足「任何嫌疑先提示容量 + 二度确认」，又不至于让 `rm -rf ./build` 误报直接拒死（避免用户关防护，ADR 0113 教训）。

`TruncationVerdict` 由只读规则判定，作为二阶段确认的触发信号之一（原设计为纯事实注入）：

1. argv 中出现 path-like token（`[A-Za-z]:[\\/]`、`^[\\/]`、`^\.[\\/]`）后紧跟非 flag、非 shell 操作符的裸词，且原始串中该路径后为**未加引号的空格**；
2. 被引号包裹的整段参数内部，含未加引号的带空格路径（`-ArgumentList "… F:\ai game 2\ …"` 这类内外引号失配）；
3. 目标路径 `NotFound` 但同层存在名称含空格的兄弟目录 → `CannotDetermine` + 提示核实。

`IWrittenPathRegistry`（会话级 DI scoped，新增窄接口）记录 `write` / `edit` / `move` 工具及已识别的构建输出目录所触及的路径；删除时判定 `IsAncestorOfSessionCreatedPath`。该登记表**仅供事实注入，不单独拒绝**；实现分两步：先接文件工具类，再接 shell 构建命令。

### 2.4 两阶段确认（用户第 1 点"再调用多一次工具"）

新增 `DeletionTwoPhaseConfirmNode`，插入 `BashDefenseService` 链（`dangerous-command` 之后、`argv-hash` 之前），新增 `GuardConfirmMode.DeletionConfirm` 以在审计中区分触发源：

- 触发条件（满足任一，**用户 2026-12-14 明确「任何嫌疑都触发」**）：`Facts.IsNonEmpty` / `Facts.TotalBytes > JCC_DELETION_CAUTION_BYTES`（默认 1 MiB）/ `Facts.IsLowerBound` / `Truncation != NotSuspected`（含 `CannotDetermine`，fail-closed）/ `IsAncestorOfSessionCreatedPath=true` / `Facts.IsUnverifiable`；
  - `Recurse + Force` 本身不单独触发：空目录 `rm -rf ./build` 按验收表放行，避免误报让用户关防护（用户 §2.3 修正的边界）；
  - 一条命令含多个删除目标时逐个统计并合并，禁止只看 `ReferencedPaths.FirstOrDefault()`；
- 第一轮：返回拒绝，含 §2.2 事实块 + `ArgvHashNode.ComputeArgvHash` 算出的 `#xxxxxx`，要求 AI **原样重发命令并附带 hash**；
- 第二轮：`ConfirmedCommand` 与当前命令逐字相等且 hash 匹配才放行到后续权限管道；任一不符 → 拒绝并提示完整重生成（不在错误串上局部修补，ADR 0113 约束 1/5）；
- 与 ADR 0171 的关系：本节点在 shell 防御链，**不受单次执行票据短路**；Ask 模式用户确认后的 retry 仍需满足本节点的 hash 要求。二者是串联而非替代。

### 2.5 容量硬闸（用户第 3 点：0.5G 必须问用户）

在 `DangerousCommandProtectionMiddleware` 的 **Bypass 早退之前**与 `HandleDeleteOperationAsync` 的 Unattended 自动批准之前各插入同一服务调用 `SizeHardGate.Evaluate(facts)`：

- 阈值 `JCC_DELETION_WARN_BYTES` 默认 `536870912`（512 MiB，即用户所说 0.5G 的二进制口径）；`IsLowerBound=true` 且下界已超阈值同样命中；
- 命中 → `ToolPermissionCheckResult.Rejected`，**全模式（Plan/Auto/Ask/Bypass/Unattended）一律拒绝**，不弹确认框、不留"强制允许"入口；
- 消息模板（封死替代路径）：

```
⛔ 主动请求用户：本次删除容量 97.1 GiB（≥ 0.5G 阈值），不得由 AI 自行决定。
请停止这一轮对话，把上面的事实原样报告给用户，等用户明确指示后再执行。
❌ 不得：拆分成多次小删除、换用其他删除工具/别名、切换 Bypass、改用脚本或解释器删除。
```

- `SizeHardGate` 是**纯函数式策略**（输入 `DeletionFacts` + 阈值 → verdict），与 shell 侧 `DeletionSizeGuardNode` 共用，保证 shell 与非 shell 删除判定完全一致；
- 未命中但 `Suspected` / 祖先命中 → 走 §2.4 两阶段确认（软升级），不直接拒。

### 2.6 开关与配置（AGENTS §3.2-10）

| 项 | 环境变量 | 默认 | 语义 |
|---|---|---|---|
| 总开关 | `JCC_DELETION_CONFIRM` | 启用（显式 false 才关） | fail-safe：拼错值不关防护 |
| 硬阈 | `JCC_DELETION_WARN_BYTES` | 536870912 | 下一切片（容量硬闸） |
| 两阶段软阈 | `JCC_DELETION_CAUTION_BYTES` | 1048576 | 低于此值且无其他信号则跳过 |
| 扫描上限 | `JCC_DELETION_SCAN_MAX_FILES` | 200000 | 触顶置 `IsLowerBound` |
| 扫描时限 | `JCC_DELETION_SCAN_BUDGET_MS` | 1500 | 触顶置 `IsLowerBound` |

`JccFeatureFlag` 枚举新增 `DeletionConfirm`，同步 XML 注释与 `IsEnabled` 分支；启动诊断打印开关与阈值。当前切片开关只控制 `DeletionConfirmNode` 的拦截动作；关闭时不做容量扫描（避免为已关闭的防护付出 IO），审计/权限管道消费与"无论开关都算容量"在下一切片统一。

### 2.7 `IFileSystem` 与消费点

- 计算：`IDeletionFactsProvider`（`guard_hooks`）→ `IFileSystem`。
- Shell 消费：`DeletionConfirmNode`（算事实 + 两阶段确认）注册进 `bash-defense-chain` profile 消费点（ADR 0113 的 node 化链，不改调用方拼链代码）。`DeletionFactsNode` / `DeletionSizeGuardNode` / `IWrittenPathRegistry` 为下一切片。
- 权限管道消费：`DangerousCommandProtectionMiddleware`（Bypass 前 + delete detector 分支）、`DeletionRiskHandlerBase`（消息拼接）— 下一切片。
- 事实回显：成功删除的工具结果追加一行容量诊断（新增 shell 结果中间件；若实施成本过高则降为审计日志 + 失败/确认路径回显，在 TASK 中定）— 下一切片。
- 服务装配：唯一真相仍是 `resources/composition/services/*.yaml`（ADR 0180），不新增 `[Register]` 声明。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|
| 任何删除计算容量并得到 `DeletionFacts` | `IDeletionFactsProvider` + `DeletionFactsProvider`（`guard_hooks`） | Shell 防御链 | ✅ | ✅ 单测 `DeletionFactsProvider` 递归累计 |
| 事实注入拒绝/确认消息（含截断结论） | `DeletionConfirmNode` 事实块 | 删除确认第一轮拒绝 | ✅ | ✅ `NonEmptyDelete_FirstRound` 断言路径/非空/截断 |
| 任何嫌疑触发两阶段确认（原样重发 + hash） | `DeletionConfirmNode` + `ArgvHashNode` | `bash-defense-chain:deletion-confirm` (priority 150) | ✅ | ✅ 17/17 单测 + 端到端防御链拦截 |
| ≥0.5G 容量硬闸全模式拒绝 | 本切片未实施（下一切片） | Bypass/Unattended 收口 | ☐ | ☐ |
| 截断嫌疑识别为触发信号 | `DeletionFactsProvider.DetectTruncation` | 事实块 + 触发 | ✅ | ✅ `TruncatedPath_Suspected` + `ChangedCommand` 拒绝 |
| 祖先删除识别 | `IWrittenPathRegistry` 未实施，DTO 字段预留 | — | ☐ | ☐ |
| 开关与阈值可关可配 | `JccFeatureFlag.DeletionConfirm` + 4 个 env | `--dump-nodes` / 判定 | ✅ | ✅ `FeatureDisabled_ShouldPass` + dump 命中节点 |
| 误报控制：`rm -rf ./build` 空目录不被拦 | 事实组合（非空/容量/截断） | 真机单测 | ✅ | ✅ `EmptyDirSmallFile_NoSuspicions_ShouldPass` |
| fail-closed：容量不可核验按有嫌疑处理 | `Status=Unknown/AccessDenied` + `CannotDetermine` | `HasSuspicions` | ✅ | ✅ 无目标删除 `BuildNoTargetFacts` 触发 |
| 域内编译 + 跨域契约全仓编译 | `Build-AllDomains.ps1 -Changed` | CI | ✅ | ✅ 239 项目全绿 |
| 真机 DI 装配：节点在防御链生效 | `--dump-nodes --json` | 运行时 | ✅ | ✅ 命中 deletion-confirm / DeletionConfirmNode / DeletionFactsProvider |

**本切片范围**（用户 2026-12-14「做一个确认删除文件工具，任何嫌疑触发先提示容量再二度确认」）：已交付 shell 删除命令的二阶段确认 node + 容量事实层，接入 `bash-defense-chain`。
**下一切片待办**：① ≥0.5G 容量硬闸（Bypass/Unattended 收口）② `IWrittenPathRegistry` 祖先检测 ③ `file_delete` MCP 工具侧接入（当前仅 shell 路径）④ 成功删除结果回显容量诊断。

真机验收命令与真实输出（2026-12-14）：
- `dotnet build ... -Changed`：通过 239 个项目，用时 02:00.37；
- `dotnet test Guard.Hooks.Tests --filter DeletionConfirmNodeTests`：`失败: 0，通过: 10，总计: 10`；
- `jcc --dump-nodes --json`：`deletion-confirm` priority=150，位于 git-push-ci-guard(200) 与 argv-hash(100) 之间；节点与两个服务均命中。

注：`composition_tests` 全量 1466 项中 2 项失败（`DoctorCommandTest` / `StatusCommandTest`），系工作区预存的 `DoctorCommand.cs` 3 行删除改动所致，与本 ADR 无关；其余 1464 项通过。

## 4. 被视为但放弃的替代方案

- **只把 Execution 升成 Dangerous**：`rm -rf ./build` 等合法开发操作会被全模式拒绝，噪音远超收益；且无法表达"容量"这一连续量。放弃。
- **只在消息里加"请三思"文字**：AI 会用同一错误世界模型自我确认，无客观事实可击穿；违反 ADR 0207"能拼出替换就必须拼"。放弃。
- **用文件系统快照 / 回收站替代容量事实**：改动面波及所有 IO 与存储层，且与"告知 AI 事实"是不同目标；回收站已由 `.xxx/` 归档策略覆盖（ADR 0008）。放弃。
- **把两阶段确认做成权限层的 `PendingConfirmation`**：会被 ADR 0171 的单次票据短路，且 Ask 弹窗在 Unattended 无宿主；改走 shell 防御链 node，与权限确认串联。放弃。
- **精确递归统计不设上限**：97GB 目录全量 `GetFileLength` 可能数秒至数十秒，堵住对话；用双预算 + 下界表达，既给出可核验事实又不卡死。放弃。
- **AI Judge 判定删除是否过大**（ADR 0163）：LLM 判断连续容量不如加法可靠，且 2.5s 超时预算下不可信；AI Judge 只处理灰区语义，容量是确定性事实，留给规则。放弃。

## 5. 后果

### 正面
- AI 看到的是**实测容量 + 截断结论 + 祖先关系**三个客观事实，而非自我推测；截图事故中的致命假设会被直接证伪。
- 补上 Bypass / Unattended 两个现有洞：大删除不因模式而放行。
- 复用 `ArgvHashNode` / `IFileSystem` / `PathNormalizer` / node 化链，无第二套权限引擎、无第二套文件系统真相。
- 事实与决策分离：后续可加新的事实信号（如 VCS 工作区状态）而不改判定逻辑。

### 负面 / 风险
- 每次删除都做一次容量扫描，低容量删除引入可观延迟；用 `IFileSystem` 抽象 + 预算上限控制，但仍需在真机量化 p95（ADR 0186 分层预算）。
- `IWrittenPathRegistry` 需要跨工具记录写入路径，覆盖面不足时会漏报祖先关系；此时仍有容量事实与硬闸兜底。
- "≥0.5G 全模式拒绝且不可覆盖"会阻断个别合法大目录清理；刻意选择保守（用户明确"宁可停止这一轮对话"），并提供显式提示让用户手动执行。
- NativeAOT 下需避免反射序列化 `DeletionFacts`；用手工结构或 JsonContext DTO。

<!-- 本 ADR 部分实施（切片一：事实层 + 两阶段确认已落地并验收；容量硬闸、祖先登记、权限管道消费为下一切片）。整体仍保持 proposed，待全部切片完成按 ADR 0193 迁移至 implemented。 -->
