# 0271. JCC 统一协议：jcc.yaml 单一真相驱动帮助/补全/配置/对象交换

> 根因：每个 exe 的命令、参数、配置、对象此前各说各话——CLI 参数靠 `[CliOption]` 特性枚举、子命令靠 `[SubCommandInfo]`、帮助另由生成器拼文案、配置说明散落在配置类与 feature_flags、对象标识只存在于进程内实体表。同一件事（比如某个参数的摘要、某配置项默认值）有多份副本，改一处漏一处；外部 agent 也没有统一入口发现和补全任意 exe。
> 触发条件：新增或修改任意 exe 的命令/参数/配置项/对象类型，或新增 `--jcc-schema` / `--jcc-complete` / `--jcc-config` / `--jcc-object` / `--help` 出口，或修改 `resources/protocol/*.yaml` 与 `JccProtocol` 模型时适用。
> 有效期：2028-01-02（到期复审；条件变化即重估）

- 状态：accepted（2027-01-02）
- 关联：[ADR 0241](../architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0042](../state_machine_serialization/0042-json-relaxed-serializer-unification.md) · [ADR 0194](../engineering_ci_test/0194-test-only-key-points-policy.md) · [TASK424](../../task/TASK424-JCC统一协议-分期施工总账.md)

## 1. 决策

### D1 每 exe 一份 `resources/protocol/<exe>.yaml` 是唯一真相

- YAML 是作者（人或 AI）唯一编辑处；构建期由源码生成器 `JccProtocol.Generator` 读取（AdditionalFiles）。
- 生成器做两件事：① 校验（失败 = 编译失败，诊断 `JCCPxxx` 带 YAML 行号）；② 生成 C# 内嵌 JSON 常量（`JccProtocolDocument.ProtocolText`）与绑定代码。
- 运行时只认内嵌 JSON，经 STJ 源生成上下文反序列化为 `JccProtocol`；**零运行时 YAML 解析、零反射**。
- 禁止在 C# 中手写第二份命令/参数/配置摘要：需要对外描述的事实只能进 YAML。

### D2 一个运行时模型 `JccProtocol`

- 位于 L0 `JoinCode.Abstractions.Protocol`：`ExeDescriptor` / `CommandNode`（递归 `subCommands`）/ `Parameter` / `DynamicSource` / `Constraint` / `Example` / `CodingMap`（`layers` + `entries`）/ `ObjectRegistry`（`types`）。
- 对象注册条目命名 `RegistryType`，跨边界类型 id 用强类型 `RegistryTypeId`——避免与实体层 `JoinCode.Abstractions.Entity.ObjectType` 枚举冲突。
- 类型/约束种类用强类型枚举，版本/命令行用既有值对象（`ProtocolVersion` / `SemanticVersion` / `CommandLine`），线上 JSON 保持协议约定的 camelCase。

### D3 所有出口只从 `JccProtocol` 投影

- `--jcc-schema`（原始模型 + `--path` 子树 + `--depth` 层深）、`--jcc-complete`、`--jcc-config`、`--jcc-object`、`--help`（Text / Markdown / Man）均为同一模型的视图。
- 禁止为单一出口再写一套描述或补全规则；出口之间的差异只允许是「投影方式」差异。

### D4 构建期校验即门禁

- 规则至少包含：YAML 语法；必填/未知字段；每个命令至少一个 example；枚举值全小写；`ObjectRef` 与 `parser: objectIds` 的 `objectTypeId` 必须存在于 `registry.types`；禁止 anchor/alias；同级重名；约束只能引用本命令参数。
- 校验失败直接编译失败，诊断文本带 `jcc.yaml` 行号——不等到运行时才发现。

### D5 边界对象只传 objectId

- exe 内部实体表保持强类型；跨进程边界只传 `objectId`；协议 `registry` 只描述类型与字段、不共享 C# 类型定义。
- `--list` 只返回 ID + 摘要，完整字段按 ID 按需解析；错误 ID 返回明确错误且不泄漏内部结构。

### D6 行为开关分级 + 二值验收

- `JccProtocol` 为总开关，每期一个子开关（parent = `JccProtocol`），默认值登记 `resources/config/feature_flags/flags.yaml`。
- 开关关闭时行为与改造前逐字一致；每期提交「关 → 开」两次原样真机输出（ADR 0243）。

## 2. 替代方案

- **继续用 C# 特性声明 schema**：运行时虽可零反射（生成器读特性），但描述只能写在 C# 里，AI 无法直接产物 YAML，且多出口仍需各自生成；与「YAML 唯一真相」冲突 —— 不采用。
- **运行时解析内嵌 YAML**：每个 exe 每次启动多一份 YAML 解析与依赖 —— 违反零运行时 YAML 与 AOT 精简 —— 不采用。
- **独立 JSON Schema 文件校验 YAML（外部工具）**：多一条构建链、诊断无法直达编译器行号 —— 改为生成器内校验，诊断走 Roslyn。
- **边界传序列化对象**：双方共享 DTO、反复序列化大对象、类型耦合 —— 不采用（D5）。

## 3. 影响面

- 新增 L0 契约程序集与生成器项目；新增 `resources/protocol/<exe>.yaml`。
- 各期切换出口时同步删除旧来源（`[CliOption]`、`[SubCommandInfo]`、生成帮助类、手写补全规则），不留双真相。
- 施工分期与四列验收见 [TASK424](../../task/TASK424-JCC统一协议-分期施工总账.md)。
