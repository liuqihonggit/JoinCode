# 0247. 元记忆固定预算（字符）注入与写入契约

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：记忆实现存在多套互不连通的路径——`MemorySection` 只按 `<cwd>/MEMORY.md` → `<cwd>/.jcc/MEMORY.md` 双路径无上限全文注入，LLM 没有写主记忆的正式入口，通用 `write`/`edit` 等文件工具可任意改写记忆路径；结果"每回合注入的记忆"与"AI 可写的记忆"不一致，既可能无限膨胀挤占上下文，也没法在写入时硬性约束预算。
> 触发条件：实现或修改元记忆（`.jcc/MEMORY.md`）的读取注入、`memory_meta_write` 写工具、写入防御链 `guard-meta-memory`、`MetaMemory` 开关族与 `MetaMemory.MaxChars` 参数时适用；不适用于 memdir JSON 记忆库、团队记忆、daily log 与 search history。
> 有效期：2027-12-24（到期按 0241 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](0241-jcca-project-style-regulation.md) · [ADR 0243](0243-governance-elasticity-and-binary-verification.md) · [ADR 0185](../engineering_ci_test/0185-defense-in-depth-acceptance-method.md)

- 状态：accepted（2026-12-24）
- 日期：2026-12-24
- 决策者：项目负责人

## 1. 决策

### D1 唯一规范路径与预算口径

- 规范路径唯一：`{cwd}/{AppDataFolder}/MEMORY.md`（默认 `.jcc/MEMORY.md`），由抽象层 `MetaMemoryContract.ResolvePath` 计算；读取、写入、防绕过三处共用该契约，不允许各自拼路径。
- 预算唯一：Unicode 标量字符数，参数 `MetaMemory.MaxChars`（默认 `40000`，对齐 WorkBuddy 项目记忆索引+标题上限；emoji 按 1 个字符计），通过 `MetaMemoryContract.GetMaxChars()`（唯一消费 `FeatureFlagCatalog.GetInt("MetaMemory.MaxChars")`）读取；字符统计统一 `MetaMemoryContract.CountChars`。
- 截断唯一：读取侧超限按 Unicode 字符边界截断到预算内（不切断多字节字符/代理对），由 `MetaMemoryContract.TruncateToCharBudget` 实现；写侧不截断、直接失败。
- 路径判定唯一：`MetaMemoryContract.IsMetaMemoryPath` 规范化比较（Windows 忽略大小写），供写入防御链使用。

### D2 每回合注入（读侧）

- 注入位置复用既有 `memory` 动态段（`PromptSection(Name="memory", IsDynamic=true)`）：系统提示词由 `SystemPromptMiddleware` 按静态前缀 `project_rules`（AGENTS.md，order 27）与动态后缀（`memory`，order 64）分区装配，动态后缀在 AGENTS.md 之后、每回合重建，天然满足"每回合注入且排在 AGENTS.md 更后"。
- 开关开启（`MetaMemory` + `MetaMemoryInject`）时：
  - 只读规范路径 `.jcc/MEMORY.md`，不再回退工作目录根 `MEMORY.md`；
  - 输出 `<memory path=".jcc/MEMORY.md" used_chars="N" max_chars="40000" over_budget="false|true">正文</memory>`，文件缺失或空白输出 `[暂无元记忆]`；
  - 超限时注入截断后的正文，并在标签后附加 `[元记忆超出固定预算：实际 N 字符 > 上限 40000 字符，注入内容已截断到预算内；请精简后用写入工具整篇重写。]`；
  - 录制引导替换为 `meta_recording`（写工具开启时提示 `memory_meta_write`、上限、超限失败语义与禁止通用文件工具）或 `meta_recording_readonly`（写工具关闭时提示只读注入）。
- 开关关闭时保持既有行为不变：双路径无上限读取 + 旧 `recording` 段落，用于回退与关闭→开启二值验收。

### D3 LLM 专用写入口（写侧）

- 工具契约：host 工具 `memory_meta_write`（类别 `Memory` / system 组，`SecurityClass("safe-write", AutoAllowed=true, PlanAllowed=false, AskAllowed=true)`，`tool_permissions` 归 `ask`，CLI 策略 `effect: ask`），参数 `content: string`（整篇替换内容；使用整篇覆盖而非增量替换，让 AI 必须感知总预算并避免替换类工具绕过长度计算）。
- 服务接口（Vault，`Core.Memdir`，注册于 `resources/composition/services/memdir.yaml`）：

```csharp
public interface IMetaMemoryService {
    int MaxChars { get; }
    string FilePath { get; }
    Task<MetaMemorySnapshot> ReadSnapshotAsync(CancellationToken ct = default);
    Task<MetaMemoryWriteResult> WriteAsync(string content, CancellationToken ct = default);
}
```

- 写时硬校验：`CharCount(content) > MaxChars` 时返回 `MetaMemoryWriteResult(false, ...)`，错误文本包含提交字符数、上限、超出字符数、当前文件占用与"精简后整篇重发 `memory_meta_write`"的指引；不创建目录、不触碰原文件。
- 预算内：确保 `.jcc` 目录存在后以 UTF-8 无 BOM 原子写 `content` 到规范路径，返回 `已写入 N/M 字符`；下一回合注入立即生效。
- 开关：`MetaMemory` 与 `MetaMemoryWriteTool` 均开启才可写；任一关闭时工具返回"未启用"错误且不落盘（元记忆呈只读注入）。

### D4 通用文件工具防绕过（写入防御链）

- 在 `write-defense-chain` 增加命名步骤 `guard-meta-memory`（profile 优先级 650，位于 `resolve-sandbox`/`check-team-mem-secrets` 之后、`validate-settings-edit` 与 `require-read-before-write` 之前），由 `resources/guard/write_defense.yml` 的手术步骤声明，覆盖：`file-write`、`file-edit`、`file-edit-regex`、`file-insert-lines`、`file-delete-lines`、`file-batch-edit`、`file-patch`、`file-delete`。
- 命中规范元记忆路径且开关开启（`MetaMemory` + `MetaMemoryWriteGuard`）时返回 `execution_failed`，诊断码 `MetaMemoryWriteRejected`，提示只能使用 `memory_meta_write`（并带当前上限）；其他路径不受影响；开关关闭时放行（保留回退与二值对比）。
- 节点装配：`WriteDefenseService.GuardMetaMemory` + `GuardMetaMemory` 步骤表项 + `resources/composition/nodes/guard.yaml` 新增 `write-defense-chain:guard-meta-memory` 绑定工厂 `WriteGuardMetaMemoryStepNodeFactory`；`WriteDefenseService` 强制注入 `IFileSystem` 以解析当前工作目录，禁止裸调 `Directory.GetCurrentDirectory`。

### D5 多级开关与参数

| 开关 | 父级 | 环境变量 | 默认 | fail_safe | 语义 |
|---|---|---|---|---|---|
| `MetaMemory` | — | `JCC_META_MEMORY` | `true`（ADR 0248 起默认开启） | `true` | 总开关；关闭保持既有记忆读取与文件工具语义 |
| `MetaMemoryInject` | `MetaMemory` | `JCC_META_MEMORY_INJECT` | `true` | `true` | 每回合注入字符预算元记忆与预算头/超限提示；关闭回退旧双路径读取 |
| `MetaMemoryWriteTool` | `MetaMemory` | `JCC_META_MEMORY_WRITE_TOOL` | `true` | `true` | 启用 `memory_meta_write`；关闭时工具拒绝写入 |
| `MetaMemoryWriteGuard` | `MetaMemory` | `JCC_META_MEMORY_WRITE_GUARD` | `true` | `true` | 写入防御链拦截通用文件工具改写元记忆路径；关闭放行 |

参数：`MetaMemory.MaxChars`（int，默认 `40000`，环境变量 `JCC_PARAM_META_MEMORY_MAX_CHARS`，登记在 `resources/config/feature_flags/params-storage.yaml`）。

启动诊断：`SessionInitStep` 启动时打印 `[META-MEMORY] master=... inject=... writeTool=... guard=... maxChars=...`，便于真机开关取证。

### D6 验收与门禁

- 关→开二值真机验收：`jcc prompt --section memory`（注入与超限截断）、`jcc mcp_call memory_meta_write`（开关、预算内写入、超限拒写、子开关、参数覆盖、写后下一回合注入）、`jcc mcp_call write|edit`（通用文件工具被 `guard-meta-memory` 拒绝且文件不变、其他文件不受影响）；证据与输出见 TASK361 与 TASK360。
- 静态门禁：`Verify-FeatureFlagCatalog.py`（开关层级/参数消费点）、`Verify-PromptYamlConsistency.py`、`Verify-ToolSurface.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolParamNames.py`、`Verify-PartCatalog.py`、`Verify-NodeFactoryCoverage.py`、`Verify-NodeConsistency.py`、`Verify-ToolNodes.ps1 -DeclarationsOnly` 全部通过。

## 2. 边界与未纳入项

- 本契约只收口"项目常驻元记忆 `.jcc/MEMORY.md`"这一条闭环；WorkBuddy 式的跨项目全局记忆 20,000 字符共享预算与 Dream 主题目录 2,500 字符分层尚未实现（Dream 当前直接合并写入 `.jcc/MEMORY.md`）。memdir JSON 记忆库、`MemoryRecallMiddleware`、`/memory`、`AgentMemoryService` 仍按各自契约运行。
- 不修改 `MemorySection` 中 daily log、search history、when_to_access、trusting_recall 的既有内容与顺序；元记忆仅替换正文块与录制引导块。
- 通用文件工具之外的真实 shell 重定向不在本防御链覆盖范围内（防御链只约束模型文件工具，不约束 OS 级任意进程）。

## 3. 替代方案与否决理由

- 直接沿用 2K 字节：约 680 个汉字，项目结论与踩坑条件很快写满，AI 被迫频繁删除仍有价值的条目；对齐 WorkBuddy 项目记忆索引+标题的 40,000 字符预算，并继续用写入纪律约束只记不可推导结论。
- 直接把 40,000 字符正文全部当作上下文注入：WorkBuddy 的 40,000 字符是"索引与标题"预算，正文按需读；本仓当前先以 40,000 字符作为项目常驻元记忆上限，内容纪律仍要求精炼，后续分层再引入主题文件按需读取。
- 让 `write`/`edit` 内部预计算"写后大小"再决定拒绝：`edit`（精确替换/正则/插行/补丁）有多种语法，逐个模拟代价高且容易与真实写入结果偏差；改为"通用写路径一律拒绝 + 专用整篇覆盖工具硬校验"更简单、可验证、无旁路。
- 把元记忆塞进 memdir JSON 记忆库：memdir 是条目化存储 + 检索模型，与"固定字符纯文本全文注入"的预算刚性语义不符，且检索链路依赖 `MemoryRecallMiddleware`；保持普通文件 + 独立契约可在不改动 memdir 的前提下先落地。
- 新增独立 `meta_memory` 动态段：会引入第二套段落排序与装配风险；复用 `memory` 动态段已保证位于 AGENTS.md 之后且每回合重建，改动面最小。