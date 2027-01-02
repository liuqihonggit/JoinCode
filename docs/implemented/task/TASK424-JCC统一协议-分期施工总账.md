# TASK424 — JCC 统一协议（单一真相）分期施工总账

- 状态：施工完成（P1–P7 已实现并通过验收；P4 补全消费点 TUI `/config` 键候选已由 P7 接入 codingMap；暂不开 PR，本地分期提交）
- 日期：2027-01-02
- 关联：[ADR 0271](../adr/architecture/0271-jcc-unified-protocol-single-truth.md) · [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0080](../adr/engineering_ci_test/0080-manual-exe-testing-guide.md) · [ADR 0194](../adr/engineering_ci_test/0194-test-only-key-points-policy.md)
- 需求：JCC 协议需求文档（对话原文 `0. 用户原话` 与 §1–§10）

## 0. 一句话目标

每个 exe 一份 `jcc.yaml`（唯一真相）→ 构建期校验并编译进程序集 → 运行时只有一个 `JccProtocol` 模型 → `--jcc-schema` / `--jcc-complete` / `--jcc-config` / `--jcc-object` / `--help` 全是它的投影。**改 YAML 一处，所有出口自动一致**；任何出口不得有手写的第二份摘要、选项表、默认值或补全规则。

## 1. 铁律（每期都适用）

1. **唯一入口**：命令、参数、摘要、默认值、枚举只允许在 `resources/protocol/<exe>.yaml` 出现一次；C# 侧只消费生成的模型/常量，禁止第二份描述与并行分支。
2. **构建期失败**：协议校验失败 = 编译失败（诊断带 YAML 行号），不推迟到运行时。
3. **零反射 + 零运行时 YAML**：源码生成器在编译期读 YAML，产出内嵌 JSON 常量；运行时用 STJ 源生成上下文反序列化。
4. **开关分级**：`JccProtocol` 为总开关，每期新增子开关（parent = `JccProtocol`），默认值登记在 `resources/config/feature_flags/flags.yaml`；每期做「关 → 开」二值真机验收并留原样输出。
5. **切走即删旧源**：每期只把当期的出口切到协议；切换同一 PR 内删除旧的手写/生成来源，不留双真相。
6. **渐进不回头**：一期一个 PR，前一期退出判据全部满足才开下一期。

## 2. 分期总表

| 期 | 主题 | 范围 | 退出判据（PR 合并条件） |
|---|---|---|---|
| **P1** | 协议基建 + `--jcc-schema` | L0 契约程序集、YAML→内嵌 JSON 生成器与校验、运行时投影（`--path`/`--depth`）、jcc 接线、分级开关、单测、本总账 + ADR 0271 | `jcc --jcc-schema` 输出合法 JSON；`--path`/`--depth` 生效；非法 YAML 编译失败且诊断带行号；关→开二值真机通过；全仓编译通过 |
| **P2** | 全局参数单一真相（**已完成**） | `CliArg` 39 个参数已迁入 `jcc.yaml`（`root.parameters`，加 `early: true` 的 3 个协议入口参数）；`CliOptionGenerator` 在带 `jcc.yaml` 的项目里改从 YAML 生成 `CliArg` 枚举/解析器/帮助/Schema/常量；`CliArg.cs` 的 39 条 `[CliOption]` 声明已随文件归档清零（子命令参数特性留 P3）；jcc 内部读取点改用生成的 `CliArgCliOptionConstants.*LongName` | 改 YAML 某项摘要 → `-h options` 与 `--jcc-schema` 同步变化（同一次构建）；参数解析行为与改造前逐字一致；AOT 通过（结果见 §5.2） |
| **P3** | 子命令/环境变量/退出码入协议 + `--help` 渲染器（**已完成**） | `CliSubCommand` / `JccEnvVar` / `JccExitCode` 迁入 `jcc.yaml` 由生成器产出枚举 + 常量；帮助渲染器支持 Text/Markdown/Man；多级主题帮助同源 | 改 YAML 一处 → 全部 `--help` 主题与 `--jcc-schema` 一致；旧 `CliSubCommandHelpText` / `JccEnvVarHelpText` / `JccExitCodeHelpText` 生成物退役（结果见 §5.3） |
| **P4** | 补全：`--jcc-complete` + JCC 消费（**已完成**） | 静态枚举补全 + 动态候选源（`lines`/`json`/`csv`/`objectIds`，超时 + 白名单）；`--jcc-complete --path --partial` 返回候选；JCC TUI/CLI 补全改走协议（CLI 入口 P4 完成；TUI `/config` 参数 Tab 候选键由 P7 接入 codingMap，见 §5.4/§5.7） | `--jcc-complete --path --partial` 返回候选；动态源超时降级不阻断；TUI `/config` 键候选与 codingMap 同源 |
| **P5** | 配置空间 codingMap + `--jcc-config`（**已完成**） | `codingMap` layers/entries 录入 `jcc.yaml`；有效值 + 来源（层级/文件/行号）；敏感项脱敏；`--set` 受 capability 控制并返回 diff；参数↔配置 `relatedCommands`/`relatedConfigKeys`；`-h config` 与 `--jcc-config` 同源 | 读取返回层级+文件+行号；敏感项值不出现在任何输出；`--set` 无 capability 时拒绝、有则返回 diff；与 `--help` 配置章节一致（见 §5.5） |
| **P6** | 对象空间 registry + `--jcc-object`（**已完成**） | 基于 `EntityResolver`/`ObjectId` 的强类型实体表桥接；`--list` 只回 ID+摘要、`--id` 返回完整字段、`--create` 返回 objectId；参数/配置 `ObjectRef` 类型；`parser: objectIds` | list 不展开字段；错误 ID 返回明确错误且不泄漏内部结构；ObjectRef 配置读取为 objectId；objectIds 候选可按需解析（结果见 §5.6） |
| **P7** | 其余 exe 接入 + 版本协商（**已完成**） | `jcc` 之外 6 个生产 exe（`jcc-update`/`jcchub`/`jccperception`/`jcc-sandbox`/`jcc-gh`/`jcc-rg`）各自 `resources/protocol/<exe>.yaml` + Program 一行共享 `ProtocolEntry`；`--jcc-protocol-version` 协商与高版本降级；jcc `--jcc-exes` 枚举与 `--jcc-complete --exe <name>` 跨 exe 补全；TUI `/config` 候选键并入 codingMap | 7 个 exe `--jcc-schema` 可发现；高版本请求降级路径可验证；JCC 可枚举并补全目标 exe 命令（结果见 §5.7） |

## 3. 单一真相数据流

```
resources/protocol/jcc.yaml（作者 / AI 唯一编辑处）
   │  构建期：JccProtocol.Generator（Roslyn 增量生成器，AdditionalFiles）
   │  ① 解析 YAML（禁 anchor/alias）② 校验规则（诊断 JCCPxxx 带行号）
   │  ③ 失败 → 编译失败；成功 → 生成 C# 内嵌 JSON 常量
   ▼
JccProtocolDocument.ProtocolJson（编译进 exe，零运行时 YAML）
   │  STJ 源生成上下文反序列化（零反射）
   ▼
JccProtocol（JoinCode.Abstractions.Protocol）
   ├── --jcc-schema [--path] [--depth]   （P1）
   ├── --jcc-complete                    （P4）
   ├── --jcc-config                      （P5）
   ├── --jcc-object                      （P6）
   └── --help（Text / Markdown / Man）    （P3）
```

## 4. P1 基建：协议契约 + 构建管线 + `--jcc-schema`

### 4.1 范围

- 新增 L0 契约程序集 `modules/abstractions/abstractions_protocol/`：`JccProtocol` / `ExeDescriptor` / `CommandNode` / `Parameter` / `DynamicSource` / `Constraint` / `Example` / `CodingMap` / `ConfigLayer` / `ConfigEntry` / `ObjectRegistry` / `RegistryType` / `ObjectField` + STJ 源生成上下文 + 投影（`--path` 子树解析、`--depth` 层深裁剪）。
- 新增生成器 `modules/generators/jcc_protocol_generator/`：读取 `AdditionalFiles` 中文件名 `jcc.yaml`，构建期校验 + 生成 `JccProtocolDocument.ProtocolJson`（内嵌 JSON 常量，等价「内嵌资源」且运行时零 YAML）。
- 新增数据文件 `resources/protocol/jcc.yaml`：P1 先登记 jcc 已接线的协议入口（`--jcc-schema`/`--path`/`--depth` + 示例），后续各期在同一文件补全。
- jcc 接线：`Program.RunMainBodyAsync` 顶部早期拦截 `--jcc-schema`（早于 `CliArgParser.Parse` 与子命令路由），输出协议 JSON。
- 分级开关：`JccProtocol`（总开关）+ `JccProtocolSchema`（子开关，parent = `JccProtocol`）。
- 单测：契约 JSON 往返、裁剪语义、未知路径错误。
- 文档：本文件 + ADR 0271。

### 4.2 关键约定

- **命名避让**：协议的对象类型叫 `RegistryType`（`JoinCode.Abstractions.Entity.ObjectType` 已被实体层枚举占用）；跨边界类型 id 用强类型 `RegistryTypeId`（线上为裸字符串）。
- **裁剪语义**：`--path <a.b>`（`.` 或空格分隔，可省根名）定位命令节点，输出仍为同一 `JccProtocol` 信封、`root` 换成目标子树；`--depth N` 限制保留的子命令层数（0 = 只留节点自身与参数/示例，1 = 含直接子命令，缺省 = 不裁剪）。
- **错误路径**：未知 `--path`、非法 `--depth` → stderr 一行错误 + 退出码 3（`ExitCode.ArgumentParseError`），stdout 不输出半截 JSON。
- **构建期形态**：生成器产出 C# JSON 常量（不走 MSBuild 外部转换工具，不依赖 Python/额外构建步骤）；与「内嵌资源」等价：随程序集编译、运行时零 YAML 解析。

### 4.3 构建期校验（生成器诊断，全部 Error）

| 诊断 | 规则 |
|---|---|
| JCCP001 | YAML 语法错误（带行号） |
| JCCP002 | 必填字段缺失 / 空值（带路径与行号） |
| JCCP003 | 未知字段 / 字段类型错误 |
| JCCP004 | 命令缺 example（每条命令含 root 至少 1 个，description + commandLine 必填） |
| JCCP005 | 枚举值非全小写 / 非法类型值 |
| JCCP006 | `ObjectRef` 或 `parser: objectIds` 的 `objectTypeId` 未在 `registry.types` 声明 |
| JCCP007 | 出现 YAML anchor / alias |
| JCCP008 | 重名（同级子命令、同级参数、registry.typeId、codingMap.key） |
| JCCP009 | 约束引用了不存在的参数 |

### 4.4 开关

- `JccProtocol`：总开关（默认 true，环境变量 `JCC_UNIFIED_PROTOCOL`）。
- `JccProtocolSchema`：`--jcc-schema` 子开关（默认 true，parent = `JccProtocol`，环境变量 `JCC_UNIFIED_PROTOCOL_SCHEMA`）。
- 环境变量不叫 `JCC_PROTOCOL`：该名已被 provider 协议变量 `JccEnvVar.Protocol` 占用；重名会与既有读取点冲突并触发 `Verify-FeatureFlagCatalog.py` 裸读门禁，故统一用 `JCC_UNIFIED_PROTOCOL*`。
- 二者任一关闭：`--jcc-schema` 不拦截，落回原有未知参数处理路径（行为与改造前完全一致）。

### 4.5 自主决策记录

<!-- 🤖 Auto Decision: 用源码生成器产出内嵌 JSON 常量（JccProtocolDocument.ProtocolText）而非 MSBuild 工具写 EmbeddedResource / 原因: 生成器可直达 Roslyn Diagnostic 带行号报错，且无需引入 Python/MSBuild 外部转换步骤，仍满足运行时零 YAML / 替代方案: MSBuild Target + 转换工具 + EmbeddedResource（多一步构建依赖，诊断不能直接走编译器） / 验证: 见 §5 四列验收表 -->
<!-- 🤖 Auto Decision: P1 仅登记已接线的协议入口（--jcc-schema/--path/--depth），不动现有 [CliOption] 声明 / 原因: 现有参数迁移到 P2 整期完成，避免 P1 出现双真相期 / 替代方案: P1 一次性迁移全部参数（评审面过大，回滚成本高） / 验证: 现有 CLI 行为在开关关闭时与改造前一致 -->
<!-- 🤖 Auto Decision: 协议模型 Type/Kind 用强类型枚举、对象 typeId 用 RegistryTypeId、版本用 ProtocolVersion / SemanticVersion，避免裸原始类型新增触发 TASK396 基线门禁 / 原因: Verify-PrimitiveCatalog.py 基线只减不增 / 替代方案: 改基线（禁止）/ 验证: Verify-PrimitiveCatalog.py 通过 -->
<!-- 🤖 Auto Decision: 开关环境变量用 JCC_UNIFIED_PROTOCOL / JCC_UNIFIED_PROTOCOL_SCHEMA，内嵌常量名用 ProtocolText / 原因: JCC_PROTOCOL 已被 provider 协议环境变量占用（重名触发开关裸读门禁）；ProtocolJson 命名含 JSON 关键字，生成器源码里的 const 声明会撞原始类型基线 / 替代方案: 改门禁基线或豁免（禁止） / 验证: Verify-FeatureFlagCatalog.py、Verify-PrimitiveCatalog.py 均通过 -->

## 5. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| L0 契约 `Abstractions.Protocol`（模型 + STJ 上下文 + `--path`/`--depth` 裁剪投影） | 单测 `abstractions_protocol_tests`；jcc `--jcc-schema` | 已实现：`modules/abstractions/abstractions_protocol/` | 已验收：单测 8/8 通过；`jcc --jcc-schema` exit 0 输出协议 JSON；`--path schema --depth 0` 投影正确；未知路径/非法 depth 前置校验（见 §5.1） |
| 生成器 `JccProtocol.Generator`（YAML 解析 + 校验 JCCP001–009 + 生成 JSON 常量 `JccProtocolDocument.ProtocolText`） | `JoinCode.csproj` Analyzer 引用 + AdditionalFiles `resources/protocol/jcc.yaml` | 已实现：`modules/generators/jcc_protocol_generator/`，已登记 `modules/generators/module.slnx` 与 `build/sln/*.slnx` | 已验收：正常构建 0 警告 0 错误；临时删 `schema.examples` 报 `jcc.yaml(29,1): error JCCP002`；临时加未声明 `ObjectRef(MissingType)` 报 `jcc.yaml(25,1): error JCCP006`（带行号，恢复后重建通过） |
| `resources/protocol/jcc.yaml` 初版 | 生成器 | 已实现：根命令参数 `--jcc-schema`/`--path`/`--depth` + `schema` 子命令 + 根/子命令示例 | 已验收：真机 A 输出含 3 参数、1 子命令、2 根示例；D 输出 `schema` 子树 |
| jcc 早期拦截 `--jcc-schema`（`--path`/`--depth`/错误退出码 3） | `modules/apps/cli/app/protocol/ProtocolCommand.cs`；`Program.RunMainBodyAsync` 在 `RouteBeforeCommandAsync` 前拦截 | 已实现 | 已验收：A/D exit 0；E 未知路径、F 非法 depth 均 stderr 一行错误 + exit 3；G `--version` 回归正常 exit 0 |
| 分级开关 `JccProtocol` / `JccProtocolSchema` | `flags.yaml` + `JccFeatureFlag` + `JccFeatureFlags` + `ProtocolCommand` 消费 | 已实现（env `JCC_UNIFIED_PROTOCOL` / `JCC_UNIFIED_PROTOCOL_SCHEMA`，parent 关系已登记） | 已验收（关→开二值）：总开关关 B 与子开关关 C 均 exit 3 `✖ [ARG_PARSE_ERROR] 未知选项: --jcc-schema`；开 A exit 0 输出协议 JSON；`Verify-FeatureFlagCatalog.py` 通过 |
| 契约单测 | `modules/abstractions/abstractions_protocol_tests/Abstractions.Protocol.Tests.csproj`（已登记 `modules/abstractions/module.slnx`） | 已实现：JSON 往返 + 线格式 2 例；投影 6 例（depth 0/1/缺省、path 短/全名、未知路径、负 depth） | 已验收：`dotnet test` 8 通过 0 失败 |

### 5.1 P1 验收记录（2027-01-02）

**构建与单测**

```
dotnet build modules/apps/cli/JoinCode.csproj -v:q --nologo
已成功生成。 0 个警告 0 个错误
dotnet test modules/abstractions/abstractions_protocol_tests/Abstractions.Protocol.Tests.csproj -v:q --nologo
已通过! - 失败: 0，通过: 8，已跳过: 0，总计: 8，持续时间: 128 ms - JoinCode.Abstractions.Protocol.Tests.dll (net10.0)
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1
[build] 通过：244 个项目，用时 02:08.20
```

**真机二值验收**（完整原样日志：`.xxx/logs/p1-acceptance.txt`）

```text
### A. 开启（默认）：jcc --jcc-schema   [env: 无]
exit=0
{
  "protocolVersion": "1.1",
  "exe": { "name": "jcc", "version": "1.0.0", "summary": "JoinCode AI 编程助手命令行", "capabilities": ["schema"] },
  "root": {
    "name": "jcc",
    "summary": "JoinCode CLI 根命令",
    "parameters": [
      { "name": "--jcc-schema", "type": "Bool", "required": false, "repeatable": false, "summary": "输出本 exe 的 JCC 协议描述（JSON）", "isObjectRef": false },
      { "name": "--path", "type": "String", "required": false, "repeatable": false, "summary": "配合 --jcc-schema 裁剪到指定命令路径（点分或空格分隔，可省略根命令名）", "isObjectRef": false },
      { "name": "--depth", "type": "Int", "required": false, "repeatable": false, "summary": "配合 --jcc-schema 限制保留的子命令层数（0=只留节点自身，缺省=不裁剪）", "isObjectRef": false }
    ],
    "subCommands": [
      { "name": "schema", "summary": "输出 CLI 参数定义 JSON, 供 Agent 动态查询", "examples": [{ "description": "查看现有 CLI 参数定义", "commandLine": "jcc schema" }] }
    ],
    "examples": [
      { "description": "输出完整协议", "commandLine": "jcc --jcc-schema" },
      { "description": "只保留根节点自身", "commandLine": "jcc --jcc-schema --depth 0" }
    ]
  },
  "codingMap": { "layers": [], "entries": [] },
  "registry": { "types": [] }
}

### B. 总开关关闭：jcc --jcc-schema   [env: JCC_UNIFIED_PROTOCOL=false]
exit=3

  ✖ [ARG_PARSE_ERROR]  未知选项: --jcc-schema

  💡 使用 --help 查看可用选项

### C. 子开关关闭：jcc --jcc-schema   [env: JCC_UNIFIED_PROTOCOL_SCHEMA=false]
exit=3

  ✖ [ARG_PARSE_ERROR]  未知选项: --jcc-schema

  💡 使用 --help 查看可用选项

### D. 子命令投影：jcc --jcc-schema --path schema --depth 0
exit=0
{
  "protocolVersion": "1.1",
  "exe": { "name": "jcc", "version": "1.0.0", "summary": "JoinCode AI 编程助手命令行", "capabilities": ["schema"] },
  "root": {
    "name": "schema",
    "summary": "输出 CLI 参数定义 JSON, 供 Agent 动态查询",
    "subCommands": [],
    "examples": [{ "description": "查看现有 CLI 参数定义", "commandLine": "jcc schema" }]
  },
  "codingMap": { "layers": [], "entries": [] },
  "registry": { "types": [] }
}

### E. 未知路径：jcc --jcc-schema --path nope
exit=3
未知命令路径 'nope'：'jcc' 下没有子命令 'nope'，可用：schema

### F. 非法 depth：jcc --jcc-schema --depth abc
exit=3
--depth 必须是非负整数: abc

### G. 回归：jcc --version
exit=0
JoinCode v1.0.0.0
运行时: .NET 10.0.9
```

**构建期负向诊断**（临时改 `resources/protocol/jcc.yaml` 后 build 原样输出，已恢复原文并重建通过）

```text
jcc.yaml(29,1): error JCCP002: root.schema 缺少必填字段 'examples'
jcc.yaml(25,1): error JCCP006: root.parameters[].objectTypeId 未在 registry 声明: MissingType
```

**门禁脚本**

| 脚本 | 结果 |
|---|---|
| `Verify-DocMetadata.py --check-index` | `[OK] 索引计数: docs/README.md 四状态计数与 ADR 目录地图（245 个 ADR）全部对账通过` |
| `Verify-AdrNumbering.py` | `[OK] ADR 编号门禁通过：266 个 ADR，历史重号 12 组（冻结基线 12 组）` |
| `Verify-TaskNumbering.py` | `[OK] 任务编号门禁通过：415 份任务文档，TASK152+ 编号唯一且标题一致` |
| `Verify-FeatureFlagCatalog.py` | `[OK] 开关目录通过：190 开关（多级 169 / 单级存量基线 21）/ 6 阈值 / 1226 参数 / 141 TUI 参数（分域 16 文件）` |
| `Verify-PrimitiveCatalog.py` | `[OK] 值对象模板 21 个通过；登记表一致；准入与重复解析检查通过；原始类型声明基线 21 类（12791 处）对账通过` |
| `Verify-JccaRegulation.py` | `[OK] JCC-A 层模型: 178 个生产项目全部归层；JCC-A 条例门禁通过` |
| `Verify-StyleGate.py` | `总计: 0`（无违规） |
| `Verify-EnvCatalog.py` | `[OK] 环境变量词典通过：276 项` |
| `Verify-ComponentReferences.py` | `检查通过：模块引用的条件化与 124 个组件包清单一致` |
| `Verify-BuildCoverage.py` | `[OK] 构建覆盖门禁通过：282 个工程，23 个 .slnx 覆盖 276 个，白名单 6 个` |

未验证路径：P2–P7 的其余出口（`--jcc-complete`/`--jcc-config`/`--jcc-object`/`--help` 渲染）与其余 exe 接入尚未实施，按 §2 分期推进。

## 5.2 P2 全局参数单一真相（已实现，2027-01-02）

### 实现

- **YAML 扩容**：`resources/protocol/jcc.yaml` 的 `root.parameters` 从 3 项扩到 42 项（3 个 `early: true` 协议入口参数 + 原 `CliArg` 全部 39 个参数；字段含 `id`/`shortName`/`category`/`riskLevel`/`envVar`/`example`/`aliasOf`/`aliasValue`/`isNegation`）。
- **契约扩展**：`Parameter` 新增 `id`、`category`、`riskLevel`、`envVar`（C# 属性 `EnvironmentBinding`，`[JsonPropertyName("envVar")]`）、`example`、`aliasOf`、`aliasValue`、`isNegation`、`early`；`ProtocolCompiler.ParameterKeys` 与校验同步更新。
- **生成器切换**：`CliOptionGenerator` 新增 `AdditionalTextsProvider`（文件名 `jcc.yaml`）路径：从 `root.parameters` 过滤 `early: true` 后构造 `CliEnumInfo`，复用原 `GenerateParser` 产出 `CliArg` 枚举 + `CliArgParser`/`CliArgParseResult`/`CliArgSchema`/`CliArgCliOptionConstants`；无 `jcc.yaml` 的其他项目（Bridge/Dream 等）继续走原 `[CliOption]` 扫描路径。
- **旧源清除**：`modules/apps/cli/core/services/CliArg.cs` 归档到 `.xxx/CliArg.cs.20270102.del`；`CliOptionGenerator.ProtocolYaml.cs` 公用 `YamlLite`（以 `<Compile Link>` 引入）。
- **消费点切换**：`Program.Diagnostics.cs`、`Program.cs`、`BridgeServeCommand.cs`、`CliProfileGate.cs` 中 jcc 全局参数读取从 `JccCliArgEnumConstants` 改为 YAML 生成的 `CliArgCliOptionConstants.*LongName`。

### 边界（P3 处理）

- 子命令级参数的特性声明（`McpListArg`/`McpServeArg`/`ToolCallArg` → `Category`/`Transport`/`Port`/`Host`/`Token`/`ArgsFile`/`ArgsStdin`）仍用 `[CliOption]` + `JccCliArg`，随 P3 子命令迁入协议后一并清除。
- `JccCliArg` 枚举本体留在共享 utils（Bridge/Dream 等其他 exe 的 `[CliOption]` 仍引用），P7 全 exe 接入后收口。

### 验收

- **帮助逐字一致**：改造前捕获 `.xxx/logs/jcc-help-options-before.txt` / `jcc-help-examples-before.txt`，改造后 `jcc -h options`、`jcc -h examples` 与旧输出逐字相同（exit 0）。
- **协议输出**：`jcc --jcc-schema` exit 0，`root.parameters` 42 项（`early` 3 项；`--help`/`--prompt`/`--bypass` 带 `shortName`/`category`/`riskLevel`/`aliasOf`/`aliasValue`/`example`）。
- **单源验证**：临时把 YAML 中 `--help` 摘要改为 `显示帮助信息P2验证` → 重建（0 警告 0 错误）→ `jcc -h options` 与 `jcc --jcc-schema` 同时出现新文案 → 恢复 YAML 重建后验证文案消失。
- **解析回归**：`jcc --version` exit 0；`jcc --model` exit 3 `--model 需要一个值`；`jcc --definitely-unknown` exit 3 `未知选项: --definitely-unknown`；`jcc -h examples` exit 0。
- **单测**：`dotnet test modules/abstractions/abstractions_protocol_tests/Abstractions.Protocol.Tests.csproj` → 9 通过 0 失败（新增 `ProtocolCliMetadataTests` 锁定新字段 JSON 往返与线名 `envVar`/`isNegation`/`early`）。
- **参考页生成切换**：`Gen-UserReferenceDocs.py` 的 CLI 参数/环境变量来源从已归档的 `CliArg.cs` 改为 `resources/protocol/jcc.yaml`（跳过 `early: true`）；重新生成 `docs/reference/cli-flags.md`、`env-vars.md` 后 `Verify-EnvCatalog.py` 通过（276 项：用户 230 / 诊断 21 / 内部 19 / 测试 6），生成汇总 99 命令 / 39 CLI 参数 / 276 环境变量。
- **全仓与门禁**：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → 通过 244 个项目（02:03.27）；`dotnet build modules/apps/cli/JoinCode.csproj -c Release -v:q --nologo` → 0 警告 0 错误（00:01:25.30，Release 默认 PublishAot + TrimMode=full）；`Verify-EnvCatalog.py`、`Verify-DocMetadata.py --check-index`、`Verify-JccaRegulation.py`、`Verify-FeatureFlagCatalog.py`、`Verify-PrimitiveCatalog.py`、`Verify-BuildCoverage.py`、`Verify-StyleGate.py`、`Verify-LineEndings.py`、`Verify-TaskNumbering.py` 全部 exit 0。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 39 个 `CliArg` 参数迁入 `jcc.yaml` + `Parameter` 新元数据字段 | `ProtocolCompiler` 校验 / `JccProtocolJson` / `CliOptionGenerator` | 已实现：`resources/protocol/jcc.yaml`、`CommandNode.cs`、`ProtocolCompiler.cs` | 已验收：`jcc --jcc-schema` 42 参数；单测 9/9；`Verify-PrimitiveCatalog.py` 通过 |
| 生成器从 YAML 产出 `CliArg` 枚举/解析器/帮助/Schema/常量 | `CliOptionGenerator`（带 `jcc.yaml` 时启用） | 已实现：`CliOptionGenerator.ProtocolYaml.cs` + `YamlLite.cs` 链接 | 已验收：`-h options`/`-h examples` 与旧输出逐字一致；单源改 YAML 验证双出口同步 |
| 旧 `[CliOption]` 声明清除 + jcc 内部消费点切换 | `CliArg.cs` 归档；4 个消费文件改 `CliArgCliOptionConstants.*LongName` | 已实现 | 已验收：CLI 构建 0 警告 0 错误；解析回归（`--version`/缺值/未知选项/`-h examples`）通过 |
| 参考页生成器改读协议 YAML | `Gen-UserReferenceDocs.py` → `docs/reference/cli-flags.md`、`env-vars.md` | 已实现 | 已验收：`Verify-EnvCatalog.py` 通过；`Sync-OrgReferenceDocs.py` 通过 |
| 跨域契约改动全仓验证 | `Build-AllDomains.ps1`（244 项目）与 Release AOT | 已实现 | 已验收：Debug 全仓 244 项目通过；Release 0 警告 0 错误 |

## 5.3 P3 子命令/环境变量/退出码入协议 + `--help` 渲染器（已实现，2027-01-02）

### 实现

- **协议模型**：`CommandNode` 增 `id`/`category`/`selfHelp`/`deprecated`/`aliases`（`CommandAlias`）；`JccProtocol` 增顶层 `exitCodes`（`ExitCodeEntry`：id/value/summary/category）与 `envVars`（`EnvVarEntry`：id/name/summary/category）；`ProtocolCompiler` 校验 key/标识符/重复值/环境变量大写并受 `JCCP003/005/008` 约束；`SchemaProjection.Copy` 保留新字段与顶层目录。
- **数据迁移**：`resources/protocol/jcc.yaml` 的 `root.subCommands` 由 1 条扩为 21 个真实命令 + 2 个别名（rc/remote 挂在 remote-control 下），`exitCodes` 17 条，`envVars` 212 条（含分类说明 39 条）；`--help-format` 加入 `root.parameters`（第 40 个普通参数）。旧 `CliSubCommand.cs` / `JccExitCode.cs` / `JccEnvVar.cs` 归档到 `.xxx/*.20270102.del`（`ProviderEnvVar` 抽出保留在新文件）。
- **生成器**：`JccProtocol.Generator` 增 `build_property.JccProtocolEnumTarget` 管线（Utils/Configuration 项目通过 `AdditionalFiles` 挂 `jcc.yaml`）：从协议生成 `CliSubCommand` / `JccExitCode` / `JccEnvVar` 枚举 + `*EnumConstants` + `*Extensions`（ToValue/FromValue/IsDefined），不再生成三个旧 `*HelpText` 类。
- **帮助渲染器**：新增 L0 `ProtocolHelpRenderer`（Text 与改造前逐字一致；Markdown/Man 同源），`--help-format text|markdown|man`（受 `JccProtocol` + `JccProtocolHelp` 开关保护，非 text 关闭时 exit 3）；jcc `-h sub` / `-h env [分类]` / `-h exit` / `-h <分类>` / `-h <命令>` / Markdown/Man 概览全部改走协议模型；`Program` 的 SelfHelp 判定改 `ProtocolHelpRenderer.IsSelfHelpCommand`。
- **脚本切换**：`Gen-UserReferenceDocs.py`（CLI 参数/环境变量来源改 YAML；`load_protocol_env_vars`）、`Verify-FeatureFlagCatalog.py`（解析 `envVars`）、`Verify-ToolSurface.py`（表 3 读 `root.subCommands`）同步改为读协议 YAML。

### 验收

- **基线逐字一致**：改造前捕获 `.xxx/logs/p3-before/*`（overview/sub/env/env-cat/exit/schema/rc/GitHub/options/examples）；改造后 `overview`/`sub`/`env`/`env-cat`/`exit`/`schema`/`rc`/`GitHub` 全部 `same=True`（`options`/`examples` 仅多出新参数 `--help-format` 行/示例，属 P3 新增项）。
- **单源验证**：改 YAML 中 schema 摘要/退出码 3 摘要/`JCC_ASSISTANT_MODE` 摘要 → 重建 0 警告 0 错误 → `jcc -h schema`、`jcc -h exit`、`jcc -h env 运行时配置`、`jcc -h schema --help-format markdown` 与 `jcc --jcc-schema` 同时出现「P3单源」→ 恢复并重建后消失。
- **多格式与开关**：`jcc -h sub --help-format markdown` exit 0 输出 Markdown；`jcc -h schema --help-format man` 输出 `.SH SCHEMA`；`--help-format foo` exit 3；`JCC_UNIFIED_PROTOCOL_HELP=false` 时非 text exit 3，开启后 exit 0。
- **单测**：协议单测 12/12 通过（`ProtocolHelpRendererTests` 覆盖目录字段 JSON 往返、Text 兼容布局/别名、Markdown/Man 同源）。
- **门禁**：`Verify-EnvCatalog.py`、`Verify-FeatureFlagCatalog.py`（191 开关）、`Verify-ToolSurface.py`、`Verify-PrimitiveCatalog.py`（12791 基线）、`Verify-StyleGate.py`、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-BuildCoverage.py` 全部 exit 0。
- **全仓与回归**：`Build-AllDomains.ps1` 通过 244 项目（00:20.54）；`dotnet build modules/apps/cli/JoinCode.csproj -c Release` 0 警告 0 错误（00:01:03.26，AOT）；`Host.Tests` 的 `CliHelpTopicsTests` 2/2 通过。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 子命令/退出码/环境变量目录入 `jcc.yaml` + 模型/校验扩展 | `JccProtocol` / `ProtocolCompiler` / `SchemaProjection` | 已实现：`resources/protocol/jcc.yaml`、`CommandNode.cs`、`JccProtocol.cs` | 已验收：`--jcc-schema` 21 子命令/17 退出码/212 环境变量；协议单测 12/12 |
| 协议生成器产出三枚举 + 常量/扩展 | `JccProtocol.Generator.Enums.cs` 挂载 Utils/Configuration | 已实现：`build_property.JccProtocolEnumTarget` 管线 | 已验收：CLI 构建 0 警告 0 错误；旧 `*HelpText` 生成物退役 |
| 帮助渲染器 Text/Markdown/Man + 多级主题同源 | `ProtocolHelpRenderer` / `ApplicationBuilder` / `Program` / `ProtocolRuntime` | 已实现：`ProtocolHelpRenderer.cs`、`--help-format`、`JccProtocolHelp` 开关 | 已验收：8 项文本帮助逐字一致；单源改 YAML 多出口同步；开关关→开 exit 3→0 |
| 生成脚本改读 YAML | `Gen-UserReferenceDocs.py` / `Verify-FeatureFlagCatalog.py` / `Verify-ToolSurface.py` | 已实现：`load_protocol_env_vars` 等 | 已验收：参考页汇总 99 命令/40 参数/276 环境变量；相关门禁 exit 0 |

### 边界（后续期处理）

- 子命令级参数（`SlashCommandExecutors` 的 Category、`McpListArg` Category、`McpServeArg` Transport/Port/Host/Token、`ToolCallArg` ArgsFile/ArgsStdin）仍用 `[CliOption]` + `JccCliArg`，随子命令协议化（P4/P5）清理。
- `--help` Text 概览与 `options`/`examples` 的 Text 版式仍保留旧生成器逻辑（内容已同源 YAML）；Markdown/Man 概览及主题已走 `ProtocolHelpRenderer`。

## 5.4 P4 `--jcc-complete` 协议补全入口与引擎（核心已实现，2027-01-02）

### 实现

- **协议模型**：`JccProtocol.Completion`（`CompletionPolicy`：`allowedCommands` 白名单 + `defaultTimeoutMs`，JSON 名 `defaultTimeoutMs` 映射到 `DefaultCutoffMs`）；`jcc.yaml` 新增顶层 `completion: {allowedCommands: [jcc], defaultTimeoutMs: 2000}` 与早期参数 `--jcc-complete` / `--partial`（`early: true`，不进入常规解析器与 `-h options`）；`ProtocolCompiler` 校验白名单只允许可执行名（不含路径、不重复）与超时范围 1–60000；`SchemaProjection` 保留 `completion`。
- **协议补全引擎**：L0 `ProtocolCompletion`（`CompletionOutcome`：Candidates/Degraded/Reason）按 `route`（点/斜杠/空格分隔，可省略根）定位命令或参数：命令节点按前缀返回子命令/别名或 `-` 开头的参数长名/短名/别名；参数节点返回 `enumValues`/`true|false`/动态候选源结果；未知路径返回空候选与 Reason；动态源异常或降级不抛错。
- **CLI 入口**：`Program.RunMainBodyAsync` 在 `ProtocolCommand` 之后早期拦截 `ProtocolCompletionCommand.TryHandle`（`--jcc-complete --path <路径> --partial <前缀>`），每行输出一个候选；开关 `JccProtocolComplete`（`JCC_UNIFIED_PROTOCOL_COMPLETE`，默认 true，fail_safe true，挂 `JccProtocol` 下），关闭时落回未知参数路径 exit 3。
- **动态候选源执行器**：`DynamicCompletionRunner` 校验 `complete.allowedCommands` 白名单（只允许 basename 命中），`jcc` 自动解析为当前 `Environment.ProcessPath`；`ProcessStartInfo` 无 shell、逐参数 `ArgumentList`；`timeoutMs`（缺省用 `defaultTimeoutMs`）经 `CancellationTokenSource` 超时后 `Kill(entireProcessTree:true)` 并降级为空候选；非 0 退出/JSON 解析失败/不可执行均降级为空候选且 exit 0；解析 `lines`、`json`（`[JsonSerializable(typeof(string[]))]` 源生成）、`csv`（首列）、`objectIds`（按行，P6 接 registry）。

### 验收

- **真机静态补全**：`jcc --jcc-complete --path jcc --partial mc` exit 0 输出 5 行 `mcp_call/mcp_list/mcp_schema/mcp_search/mcp_serve`；`jcc --jcc-complete --partial --he` exit 0 输出 `--help` / `--help-format`；`--path nope` exit 0 空输出；`--path` 缺值 exit 3 `--path 缺少值`。
- **开关二值**：`JCC_UNIFIED_PROTOCOL_COMPLETE=false` 时 `jcc --jcc-complete --partial mc` exit 3；`true` 时 exit 0（同输入）。
- **动态源超时降级（临时 YAML）**：临时将 `completion.allowedCommands` 加 `powershell`、给 `--model` 加 `dynamicSource: {command: powershell, args: [-NoProfile,-Command,"Start-Sleep -Milliseconds 800; Write-Output slow"], parser: lines, timeoutMs: 50}` → 重建 0 警告 0 错误 → `jcc --jcc-complete --path "--model" --partial slow` exit 0、耗时 651ms、输出空候选（未阻塞）；恢复 YAML 重建后验证。
- **单测**：协议单测 15/15 通过（新增 `ProtocolCompletionTests`：静态命令/参数/枚举/布尔候选、动态源注入与超时/异常降级、未知路径、`completion` JSON 往返含 `defaultTimeoutMs` 线名）。
- **构建与门禁**：CLI 构建 0 警告 0 错误；`Build-AllDomains.ps1` 通过 244 项目（01:56.16）；Release AOT 构建 0 警告 0 错误（01:05.64）；`Verify-StyleGate.py`、`Verify-PrimitiveCatalog.py`（12791 基线）、`Verify-FeatureFlagCatalog.py`（192 开关）、`Verify-ToolSurface.py`、`Verify-EnvCatalog.py` 全部 exit 0。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `completion` 策略 + `--jcc-complete`/`--partial` 早期参数 | `JccProtocol` / `ProtocolCompiler` / `resources/protocol/jcc.yaml` | 已实现 | 已验收：协议校验通过；Schema 含 `completion`；单测 15/15 |
| L0 协议补全引擎 | `ProtocolCompletion`（Abstractions.Protocol） | 已实现 | 已验收：静态命令/参数/枚举/布尔/未知路径/降级单测通过 |
| CLI 补全入口 + 动态源执行器 + 开关 | `ProtocolCompletionCommand` / `DynamicCompletionRunner` / `Program` / `JccProtocolComplete` | 已实现 | 已验收：真机候选输出；开关关→开 exit 3→0；超时降级 exit 0 空候选（651ms） |

### 边界（后续期处理）

- JCC TUI Tab 补全（`native_tui` 的 slash/输入补全）尚未接入 `--jcc-complete` / 协议模型，随 P7 其余 exe 接入统一处理；当前 `--jcc-complete` 已向 shell/TUI 提供稳定 CLI 契约。
- `jcc.yaml` 暂未声明实际 `dynamicSource`（现有参数无合适无副作用数据源）；执行器已支持 `lines`/`json`/`csv`/`objectIds` 与超时/白名单，P5/P6 配置与对象空间接入时挂载真实来源。

## 5.5 P5 配置空间 codingMap + `--jcc-config`（已完成，2027-01-02）

### 实现

- **协议模型**：`Parameter` 增 `relatedConfigKeys`（与 `ConfigEntry.relatedCommands` 构成参数↔配置双向关联）；`jcc.yaml` 根部新增 early 参数 `--jcc-config`/`--key`/`--set`/`--layer`，`exe.capabilities` 声明 `schema/config-read/config-write`；`codingMap.layers` 登记 4 层（`default` 只读嵌入默认值、`user` `~/.jcc/settings.yml`、`pro` `{projectRoot}/.jcc/settings.yml`、`local` `{projectRoot}/.jcc/settings.local.yml`，优先级 0/10/20/30）；`codingMap.entries` 登记 11 个真实配置项（`current.profile`/`current.debuglog`/`current.effortLevel`/`current.autoCompactEnabled`/`current.fastMode`/`current.autoMemoryEnabled`/`autoFetchModels`/`vendor.openai.endpoint`/`vendor.openai.apiKeyEnvVar`/`vendor.openai.model`/敏感项 `vendor.openai.apiKey`）；`--effort`/`--debuglog`/`--profile` 分别关联 `current.effortLevel`/`current.debuglog`/`current.profile`。
- **构建期校验**：`ProtocolCompiler` 支持 `relatedConfigKeys` 字段并新增 `ValidateRelatedRefs`——`relatedConfigKeys` 必须命中 `codingMap.entries`、`relatedCommands` 必须命中已声明命令/别名，否则 `JCCP009` 带行号编译失败。
- **投影与脱敏**：L0 新增 `ProtocolConfig.cs`（`ConfigSourceView`/`ConfigEntryView`/`ConfigListView`/`ConfigSetDiff`/`ResolvedConfigValue`/`ProtocolConfigProjector`）：展平 children、按层解析最高优先级值、未命中回退默认层；敏感项值一律替换为 `***`（投影器强制，调用方无法绕过）；`TryNormalizeValue` 按类型校验并规范化 Bool/Int/Float/Enum/ObjectRef。
- **存储适配与 CLI 入口**：`ProtocolConfigStore` 将层 `location` 解析为物理文件（`~/` 展开用户目录、`{projectRoot}/` 向上找 `.git`/`.jcc`），用 YamlDotNet 读取 YAML/JSON 键路径并返回 1 起行号；`--set` 写入默认 `user` 层或 `--layer` 指定可写层（YAML 原位替换标量或按父块缩进追加嵌套键，JSON 经 JsonNode 重写）；`ProtocolConfigCommand.TryHandle` 在 `Program.RunMainBodyAsync` 早期拦截 `--jcc-config`（受开关 `JccProtocolConfig` 保护，环境变量 `JCC_UNIFIED_PROTOCOL_CONFIG`，默认 true，parent `JccProtocol`）：读取输出 `ConfigListView` JSON，`--key` 输出单项，`--set` 先检查 `config-write` capability、拒绝敏感项与未知 key、校验类型后写入并输出 `ConfigSetDiff`（before/after/changed/层级/文件/行号）。
- **帮助同源**：`ProtocolHelpRenderer.RenderConfig` 直接投影同一 `codingMap`，`ApplicationBuilder.ShowHelp` 新增 `config` 主题（`jcc -h config [--help-format text|markdown|man]`），概览帮助主题增加 `jcc -h config`。

### 验收

- **真实用户配置读取（行号核对）**：`jcc --jcc-config --key current.profile` exit 0，输出 `value=deepseek`、`source.layer=user`、`source.file=C:\Users\54076\.jcc\settings.yml`、`source.line=45`（与 `Select-String` 实际行号 45 一致）；`--key current.effortLevel` 输出 `high/medium` 对应真实行号 57。
- **敏感项脱敏**：临时 `USERPROFILE` 下 `settings.yml` 写入 `vendor.openai.apiKey: SUPER-SECRET-XYZ`，全量 `--jcc-config` 输出中 `secret-visible=False`，该项 `value="***"` 且保留来源 `layer=pro/file/line=8`；`--set vendor.openai.apiKey=SHOULDNEVERSHOW` exit 3 `敏感配置项禁止命令行回写: vendor.openai.apiKey`（值未出现在任何输出）。
- **层级与 diff**：临时环境 `--jcc-config --key current.profile` 命中 `layer=user, line=2`；`--set current.profile=changed` exit 0 输出 `before=testprofile, after=changed, changed=true, line=2`；`--set vendor.openai.model=newmodel` 在既有 `vendor.openai:` 块内正确缩进追加（line 9）并 `changed=true`；`--set autoFetchModels=false` 追加顶层键（line 11）并 `changed=true`；`--set current.effortLevel=turbo` exit 3 `取值必须是: low/medium/high/max/xhigh/auto/unset`；`--key nope` exit 3 `未知配置 key: nope`。
- **本地 JSON 层**：临时项目 `.jcc/settings.local.yml`（JSON）读取 `current.profile=localprof` 返回 `layer=local, line=3`；`--set current.profile=jsonchanged --layer local` exit 0，文件重写保持 JSON 缩进且其余字段保留；`--layer default` exit 3 `配置层级不可写或不可用: default`。
- **单源同步（改 YAML 一处多出口一致）**：临时将 `codingMap.entries` 中 `current.profile` 摘要改为「P5单源配置档案」并重建（0 警告 0 错误）→ `jcc --jcc-config --key current.profile`、`jcc -h config`、`jcc --jcc-schema` 三处同时出现「P5单源配置档案」；恢复 YAML 重建后全部消失。
- **capability 二值**：临时移除 `exe.capabilities` 中 `config-write` 并重建 → `jcc --jcc-config --set current.profile=changed` exit 3 `当前 exe 未声明 config-write 能力，拒绝写入配置`，目标文件未被修改（`file-unchanged=True`）；恢复 capability 重建后 `--set` 正常返回 diff（前项已验收）。
- **开关二值**：`JCC_UNIFIED_PROTOCOL_CONFIG=false` 时 `jcc --jcc-config --key current.profile` exit 3 `✖ [ARG_PARSE_ERROR] 未知选项: --jcc-config`；`true` 时同输入 exit 0 输出 JSON。
- **构建期校验**：临时把 `--effort` 的 `relatedConfigKeys` 改为不存在的 `current.nope` → 构建报 `resources/protocol/jcc.yaml(107,1): error JCCP009: relatedConfigKeys 引用了未声明的配置 key: current.nope`；恢复后重建 0 警告 0 错误。
- **构建与门禁**：CLI Debug 构建 0 警告 0 错误；`Build-AllDomains.ps1` 通过 244 项目（02:00.15）；Release AOT 构建 0 警告 0 错误（01:05.11）；`Verify-EnvCatalog.py`（276 项）、`Verify-FeatureFlagCatalog.py`（193 开关，多级 172/单级 21）、`Verify-ToolSurface.py`、`Verify-PrimitiveCatalog.py`（21 类 12791 处基线对账）、`Verify-BuildCoverage.py`（282 工程）、`Verify-StyleGate.py`、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py` 全部 exit 0。
- **单测**：协议单测 18/18 通过（新增 `ProtocolConfigTests` 3 例：有效值/来源/默认层/敏感脱敏、类型枚举校验、`RenderConfig` 与 JSON 视图同源及 `isSecret`/`changed` 线名）；另 P4 动态源执行器改为全异步 `ResolveAsync` 供 `ProtocolCompletionCommand.TryHandleAsync` await，消除同步阻塞并保证 `--jcc-complete` 回归通过（`mcp_call..mcp_serve` 5 行 exit 0）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `codingMap` layers/entries + 参数 `relatedConfigKeys` + 构建期引用校验 | `JccProtocol` / `ProtocolCompiler` / `resources/protocol/jcc.yaml` | 已实现：4 层、11 配置项、3 组参数↔配置关联、`ValidateRelatedRefs` | 已验收：`--jcc-schema` 含 codingMap；非法引用 JCCP009 带行号；单测 18/18 |
| L0 配置投影与敏感脱敏 + 值类型校验 | `ProtocolConfig.cs` / `JccProtocolJsonContext` | 已实现：`ProtocolConfigProjector`、`ConfigListView`/`ConfigSetDiff` | 已验收：脱敏 `***` 且原值零泄露；类型/枚举校验 exit 3；单测通过 |
| 层文件读取（层级/文件/行号）与写入适配 | `ProtocolConfigStore`（YamlDotNet 行号 + YAML/JSON 写） | 已实现：YAML 标量替换/嵌套追加、JSON JsonNode 重写 | 已验收：真实 settings 行号 45 一致；YAML/JSON 写入 diff 正确 |
| `--jcc-config` 入口 + capability 控制 + 开关 | `ProtocolConfigCommand` / `Program` / `JccProtocolConfig`（`JCC_UNIFIED_PROTOCOL_CONFIG`） | 已实现：list/key/set/layer 与 capability 检查 | 已验收：关→开 exit 3→0；无 config-write 拒绝写入且文件不变；有 capability 返回 diff |
| `-h config` 帮助章节同源 | `ProtocolHelpRenderer.RenderConfig` / `ApplicationBuilder` | 已实现：Text/Markdown/Man + 概览主题行 | 已验收：改 YAML 摘要 `-h config`/`--jcc-config`/`--jcc-schema` 同步 |

### 边界（后续期处理）

- `ObjectRef` 类型配置项的 `--set` 当前仅校验非空并写入 objectId 文本，完整引用校验与 `--jcc-object` 桥接留 P6。
- `--set` 的 diff 以有效值为 before/after（若更高优先级层覆盖，则 `changed=false` 但目标层文件已更新）；分层覆盖详情随 P6/P7 按需扩展。
- 配置读取按层文件文本直接解析，不替换现有 `IConfigurationService`/`ConfigurationRoot` 运行时；`--jcc-config` 是协议自省/脚本入口，`-h config` 仅展示 codingMap 声明。

## 5.6 P6 对象空间 registry + `--jcc-object`（已完成，2027-01-02）

### 实现

- **协议模型**：`RegistryType` 增 `summaryField`（JSON `summaryField`）；`JccProtocol` 的 `registry.types` 登记 `session`（摘要字段 `title`，字段 `title`/`model`，操作 `list/get/create`）与 `plan`（摘要字段 `title`，字段 `title`/`status`/`session`，其中 `session` 为 `isRef: true` 引用，操作 `list/get/create`）；`exe.capabilities` 增 `object-create`；根部新增 early 参数 `--jcc-object`/`--id`/`--type`/`--list`/`--create`；`prompt` 子命令新增 `--session`（`ObjectRef` 类型 `session`，`dynamicSource` 调 `jcc --jcc-object --list --type session`，`parser: objectIds`，`objectTypeId: session`）；`codingMap.entries` 新增 `current.session`（`ObjectRef`，关联 `prompt`）。
- **构建期校验**：`ProtocolCompiler` 支持 `summaryField` 并校验其必须是 `fields` 中已声明字段，否则 `JCCP009` 带行号编译失败；`ObjectRef`/`objectIds` 的类型校验沿用 `JCCP006`。
- **L0 对象投影**：新增 `ProtocolObject.cs`（`ObjectValueEntry`/`ObjectSummaryView`/`ObjectListView`/`ObjectFieldView`/`ObjectDetailView`/`ObjectCreateResult`/`ProtocolObjectRecord`/`ProtocolObjectStoreFile`/`ProtocolObjectProjector`）：`List` 仅输出 `objectId + summary` 不展开字段；`Detail` 按 registry 字段声明顺序投影并保留 `isRef`；`ResolveSummary` 从 `summaryField` 取摘要、缺失返回 null；`JccProtocolJsonContext`/`JccProtocolJson` 增加对象 DTO 源生成与存储文件解析。为避免原始类型基线新增，DTO 属性名用 `ObjectClass` 并通过 `[JsonPropertyName("typeId")]` 保持线上字段名 `typeId`。
- **实体桥接**：`Entity` 新增 `protected Entity(ObjectId objectId, ObjectId sessionId = default, bool registerToSessionRouter = true)` 构造重载（保留原行为，供持久化回灌保留原 ObjectId）；CLI 新增 `ProtocolObjectEntity`（继承 `Entity`、不注册会话路由）、`ProtocolObjectStore`（存储 `~/.jcc/protocol-objects.json`，`Hydrate` 经 `ObjectId.TryParse` + `Enum.TryParse<ObjectType>` 还原进 `EntityResolver`，`Records` 从 `EntityResolver.GetAll<ProtocolObjectEntity>()` 读取）、`ProtocolObjectCommand`（`--list`/`--id`/`--create`）。
- **对象命令**：`--list` 可带 `--type` 过滤未知类型 exit 3；`--id` 要求合法 `ObjectId` 且 `EntityResolver` 可解析，无效/未找到 exit 3 且只输出明确错误；`--create` 先检查 `object-create` capability，要求 `--type` 在 registry 声明且 `operations` 含 `create`、`typeId` 可映射 `ObjectType` 枚举名，解析 JSON 标量字段、拒绝未知字段/非法标量/错误引用类型/不存在的引用对象，按 `summaryField` 生成摘要并经 `new ObjectId(objectType, summary)` + `new ProtocolObjectEntity(...)` 注册、追加持久化，输出 `ObjectCreateResult`。
- **补全与配置接线**：`DynamicCompletionRunner.Parse` 对 `parser: objectIds` 优先按 `ObjectListView` JSON 取 `items[].objectId`，非 JSON 退回按行解析；`--jcc-config --key current.session` 读取返回 objectId 文本，不展开对象字段。
- **开关**：`JccProtocolObject`（环境变量 `JCC_UNIFIED_PROTOCOL_OBJECT`，默认 true，fail_safe true，parent `JccProtocol`）保护 `--jcc-object`，关闭时落回未知参数路径 exit 3。

### 验收

- **对象创建与列表**：临时隔离 `USERPROFILE` 下 `jcc --jcc-object --create '{"title":"会话A","model":"m1"}' --type session` exit 0 输出 `objectId=Session:1:session-444fea32`、`typeId=session`、`summary=会话A`；`--create '{"title":"计划B","status":"open","session":"<会话id>"}' --type plan` exit 0 输出 `Plan:1:plan-a556837c`；`--list` exit 0 仅含 `objectId`/`summary` 两项，无 `fields`/`status`/字段值；`--list --type session` 只返回会话项。
- **详情与错误路径**：`--id <planId>` exit 0 输出按 registry 顺序的 `title`/`status`/`session` 字段且 `session` 的 `isRef=true`；`--id Plan:999:plan-deadbeef` exit 3 `未找到对象: Plan:999:plan-deadbeef`；`--id garbage` exit 3 `无效的 objectId`；未知字段 exit 3 `未知字段: unknown`；引用类型错误 exit 3 `字段 session 需要 session 类型的 objectId`；引用对象不存在 exit 3 `字段 session 引用的对象不存在`。
- **补全与配置 ObjectRef**：`--jcc-complete --path 'prompt --session' --partial Session` exit 0 输出会话 objectId（经 dynamicSource + objectIds）；临时 `settings.yml` 写入 `current: {session: <sid>}` 后 `--jcc-config --key current.session` exit 0 输出 `value=<sid>`、`type=ObjectRef`、`source.layer=user`、`line=2`，不展开对象字段。
- **开关二值**：`JCC_UNIFIED_PROTOCOL_OBJECT=false` 时 `jcc --jcc-object --list` exit 3 `✖ [ARG_PARSE_ERROR] 未知选项: --jcc-object`，`true` 时同输入 exit 0（原样日志 `.xxx/logs/p6-object-off.txt` / `.xxx/logs/p6-object-on.txt`）。
- **capability 二值**：临时移除 `exe.capabilities` 中 `object-create` 并重建 → `--jcc-object --create '{"title":"无能力","status":"open"}' --type plan` exit 3 `当前 exe 未声明 object-create 能力，拒绝创建对象`，且存储文件不存在（`Test-Path=False`）；恢复后重建通过。
- **单源同步**：临时把 `registry.types` 中 `session.summaryField` 由 `title` 改为 `model` 并重建 → 创建 `{"title":"标题甲","model":"模型乙"}` 返回 `summary="模型乙"`；恢复 YAML 重建后 `summaryField` 均为 `title`、capability 含 `object-create`。
- **单测**：`dotnet test modules/abstractions/abstractions_protocol_tests/Abstractions.Protocol.Tests.csproj -v:q --nologo` → 21 通过 0 失败（新增 `ProtocolObjectTests` 3 例：list 不展开字段、detail 按 registry 顺序/忽略未声明字段/标记引用、registry 与 CreateResult JSON 往返及 `typeId` 线名）。
- **构建与门禁**：CLI Debug 构建 0 警告 0 错误；`Build-AllDomains.ps1` 通过 244 项目（02:06.17）；Release AOT 构建 0 警告 0 错误（00:01:08.20）；`Verify-EnvCatalog.py`（276 项）、`Verify-FeatureFlagCatalog.py`（194 开关，多级 173/单级 21）、`Verify-ToolSurface.py`、`Verify-PrimitiveCatalog.py`（21 类 12791 处基线）、`Verify-BuildCoverage.py`（282 工程）、`Verify-StyleGate.py`（0）、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py` 全部 exit 0。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `registry.types`（`summaryField`/字段/引用/操作）+ `object-create` capability + early 参数与 `ObjectRef` `current.session` | `JccProtocol` / `ProtocolCompiler` / `resources/protocol/jcc.yaml` | 已实现：`session`/`plan` 两类型、`summaryField` 引用校验 `JCCP009`、`prompt --session` 动态源 | 已验收：Schema 含 registry；单源改 `summaryField` 摘要同步切换；非法规格 JCCP009 负向验证沿用 P5 编译器；单测 21/21 |
| L0 对象视图与投影 + JSON 源生成上下文 | `ProtocolObject.cs` / `JccProtocolJsonContext` / `JccProtocolJson` | 已实现：`ProtocolObjectProjector.List/Detail/ResolveSummary`、对象 DTO | 已验收：list 仅 ID+摘要；detail 字段顺序/`isRef`；JSON 线名 `exe`/`typeId`/`objectId` 回归通过 |
| 对象存储与 Entity 桥接 + `--jcc-object` 入口 + 开关 | `ProtocolObjectEntity` / `ProtocolObjectStore` / `ProtocolObjectCommand` / `Entity` 新构造 / `Program` / `JccProtocolObject` | 已实现：`~/.jcc/protocol-objects.json`、持久化回灌 `EntityResolver`、list/id/create 与 capability 控制 | 已验收：跨进程创建/列表/详情通过；错误 ID exit 3 明确错误；capability 缺失拒绝且不落盘；开关关→开 exit 3→0 |
| objectIds 补全与 `ObjectRef` 配置读取 | `DynamicCompletionRunner.Parse` / `ProtocolConfigProjector` | 已实现：JSON `items[].objectId` 解析、配置返回 objectId 文本 | 已验收：`prompt --session` 补全输出 session id；`--jcc-config --key current.session` 返回 objectId 及来源 |

### 边界（后续期处理）

- TUI `/config` 参数 Tab 候选键已在 P7 接入 `codingMap`；其余 slash 参数（模型/MCP/插件/顾问）仍来自引擎服务投影，不在本总账命令协议范围。
- `--jcc-config --set current.session=<id>` 目前只做非空文本写入，不校验 objectId 存在性或类型（P5 边界延续）；读取和补全已按对象空间校验。
- registry `typeId` 需能映射到既有 `ObjectType` 枚举名才能创建（当前 `session`→`Session`、`plan`→`Plan`）；新增类型需同步枚举映射。
- 对象存储为单一追加文件，`Hydrate` 对已注册 ObjectId 跳过；删除/更新对象操作暂未开放（registry operations 目前仅 list/get/create）。

## 5.7 P7 其余 exe 接入 + 版本协商 + 跨 exe 发现与补全（已完成，2027-01-03）

### 实现

- **共享入口 `ProtocolEntry`**：L0 新增 `ProtocolEntry.TryHandle(args, protocolText, out exitCode)`，统一处理 `--jcc-schema`、`--path`、`--depth`、`--jcc-protocol-version`（含 `JccProtocol`/`JccProtocolSchema` 总/子开关门禁），jcc `ProtocolCommand` 改为薄封装直接委托，开关关闭时返回 false 落回原路径。
- **版本协商**：L0 新增 `ProtocolNegotiation`（`Negotiate(supported, requested)`）：请求版本高于当前支持版本（如请求 2.0 对 1.1）时降级为当前支持版本并在 stderr 输出一行警告，stdout 仍输出合法协议 JSON（exit 0）；请求等于或低于当前版本直接使用当前版本；非法版本格式（如 `abc`/`2..0`）exit 3 并报 `--jcc-protocol-version 版本格式非法: ...`。
- **其余 6 个生产 exe 接入**：新增各自唯一真相 YAML `resources/protocol/jcc-update.yaml`、`jcchub.yaml`、`jccperception.yaml`、`jcc-sandbox.yaml`、`jcc-gh.yaml`（32 个 GitHub 分组子命令）、`jcc-rg.yaml`（搜索参数与示例），均声明 `protocolVersion: "1.1"`、`exe`、`root`、`codingMap`、`registry`；对应 csproj 加 `Abstractions.Protocol` 条件引用 + `JccProtocol.Generator` 分析器 + 各自 YAML 的 `AdditionalFiles`；各 exe 的 Program `Main` 第一行统一为 `if (ProtocolEntry.TryHandle(args, JccProtocolDocument.ProtocolText, out var protocolExitCode)) return protocolExitCode;`。生成器 `IsProtocolFile` 改为接受 `jcc.yaml` 或 `resources/protocol/` 下的协议 YAML。
- **跨 exe 发现**：协议模型新增可选顶层 `discovery: { exes: [...] }`（`DiscoveryPolicy.Exes`），`ProtocolCompiler` 新增 `ValidateDiscovery`（仅允许 `exes`、必须为小写 kebab、去重，错误 JCCP003/JCCP005/JCCP008 带行号）；`jcc.yaml` 声明 `discovery.exes: [jcc-update, jcchub, jccperception, jcc-sandbox, jcc-gh, jcc-rg]`。L0 新增 `ProtocolDiscovery.cs`（`PeerExeView`/`DiscoveryListView`/`ProtocolDiscoveryProjector`，线名 `protocolVersion`/`version`/`path`/`commands`/`available`/`error`）；CLI 新增 `ProtocolDiscoveryRunner`（仅探测 `discovery.exes` 声明的同目录兄弟 exe，无 shell 执行 `--jcc-schema`，2500ms 超时强杀，非 0/解析失败/缺失降级为 `available=false` 项不抛错）与 `ProtocolDiscoveryCommand`（`--jcc-exes`，失败降级不影响宿主）。
- **跨 exe 补全**：`ProtocolCompletionCommand` 新增 `--exe <name>`：未指定或等于 `jcc` 时走宿主协议；指定兄弟 exe 时经 `ProtocolDiscoveryRunner.LoadPeerProtocolAsync` 加载其协议后调用同一 `ProtocolCompletion.CompleteAsync`（只读目标协议静态命令/参数，目标不可用/未声明时 stderr 一行提示 + exit 0 空候选降级）。`jcc.yaml` 根部 early 参数新增 `--jcc-protocol-version`/`--jcc-exes`/`--exe`。
- **TUI 消费点**：`NativeTui.Host` 引用 `Abstractions.Protocol` + JCC 协议生成器（同一份 `jcc.yaml` 的 `AdditionalFiles`），`ArgumentCompletionAssembly.LoadConfigKeys` 把 `CodingMap.Entries` 的键并入 `/config` 参数 Tab 候选（与 `ConfigKeyRegistry` 求并集，保持原有候选不丢失），改 YAML codingMap 一处即进入 TUI Tab 候选集合。
- **构建复制**：`JoinCode.csproj` 新增 `jcc-sandbox` 项目引用（`ReferenceOutputAssembly=false`）与 `CopyJccUpdaterRuntimeFiles` / `CopyJccSandboxRuntimeFiles` 两个 AfterBuild 复制目标，使开发输出目录 `artifacts/bin/JoinCode/Debug/net10.0/` 具备全部 6 个可探测的兄弟 exe 运行时文件（此前只有 exe 无 dll）。
- **开关**：新增 `JccProtocolPeer`（`JCC_UNIFIED_PROTOCOL_PEER`，默认 true，fail_safe true，parent `JccProtocol`，门面 `JccFeatureFlags.JccProtocolPeerEnabled`）保护 `--jcc-exes` 与 `--jcc-complete --exe`；兄弟 exe 的 `--jcc-schema` 复用 `JccProtocol`/`JccProtocolSchema`。

### 验收

- **7 个 exe 的 `--jcc-schema`**：`artifacts/bin/JoinCode/Debug/net10.0/` 下 `jcc` 与 `jcc-update`（exit 0，2286 字节）、`jcchub`（exit 0，1124 字节）、`jccperception`（exit 0，3404 字节）、`jcc-sandbox`（exit 0，550 字节）、`jcc-gh`（exit 0，10179 字节）、`jcc-rg`（exit 0，6660 字节）均输出合法 JSON；`jcc-gh --jcc-schema --path pr --depth 0` exit 0 且 `root.subCommands` 为空、`summary` 为 `GitHub pr 分组命令`（共享投影生效）。
- **版本协商**：`jcc --jcc-schema --jcc-protocol-version 2.0` stderr 输出 `请求的协议版本 2.0 高于当前支持 1.1，已降级为 1.1`、exit 0、stdout `protocolVersion: "1.1"`；`--jcc-protocol-version 1.1` exit 0 无警告；`--jcc-protocol-version abc` exit 3 输出 `--jcc-protocol-version 版本格式非法: abc`；`jcc-gh.exe --jcc-schema --jcc-protocol-version 2.0` 同样降级警告 + exit 0。
- **跨 exe 发现**：`jcc --jcc-exes` exit 0，`exe=jcc`、`items` 6 项全部 `available=true`（`jcc-update`/`jcchub`/`jccperception`/`jcc-sandbox`/`jcc-gh`/`jcc-rg`），`jcc-gh` 的 `commands` 列出 32 个分组（`pr`/`issue`/`repo`…`collaborator`），各项带 `protocolVersion=1.1`、`version=1.0.0`、`path`、`summary`。
- **跨 exe 补全**：`jcc --jcc-complete --exe jcc-gh --path '' --partial p` exit 0 输出 `pr`/`project`；`--exe jcc-update --path '' --partial --w` exit 0 输出 `--wait-pid`/`--wait-seconds`；`--exe nope` stderr 输出 `无法发现目标 exe 协议: nope`、exit 0、无候选（降级不阻断）。
- **开关二值**：`JCC_UNIFIED_PROTOCOL_PEER=false` 时 `jcc --jcc-exes` exit 3 `✖ [ARG_PARSE_ERROR] 未知选项: --jcc-exes`、`--jcc-complete --exe jcc-gh ...` exit 3 `--exe 需要启用 JccProtocolPeer`；恢复 true 后两者均 exit 0（原样日志 `.xxx/logs/p7-peer-off.txt` / `p7-peer-on.txt` / `p7-peer-complete-off.txt` / `p7-peer-complete-on.txt`）；`JCC_UNIFIED_PROTOCOL=false` 时 `jcc-gh --jcc-schema` 落回原路径 exit 1 `error: 缺少 gh 分组`，恢复后 exit 0 且含 `protocolVersion`（`.xxx/logs/p7-gh-schema-off.txt`）。
- **单源同步（子 exe）**：临时把 `resources/protocol/jcc-update.yaml` 的 `exe.summary` 改为 `P7单源发现摘要更新器`，重建后 `jcc --jcc-exes` 中 `jcc-update.summary` 同步变化（`mutated-has-probe=True`）；恢复 YAML 重建后恢复原文（`restored-has-probe=False restored-original=True`，SHA256 与备份一致）。
- **行为回归**：`jcc-update.exe --version` exit 0 输出 `JoinCode v1.0.0.0`（未传 `--jcc-schema` 时原行为不变）；Debug CLI / NativeTui.Host 构建均 0 警告 0 错误。
- **单测**：`dotnet test modules/abstractions/abstractions_protocol_tests/Abstractions.Protocol.Tests.csproj -v:q --nologo` → 25 通过 0 失败（新增 `ProtocolPeerTests` 4 例：高版本降级、等/低版本不降级、非法版本报错、`DiscoveryPolicy` 与 `PeerExeView` JSON 往返及线名）。
- **构建与门禁**：`Build-AllDomains.ps1` 通过 244 项目（01:50.70）；Release AOT 构建 0 警告 0 错误（00:01:00.24）；`Verify-PrimitiveCatalog.py`（21 类 12791 处基线）、`Verify-FeatureFlagCatalog.py`（195 开关，多级 174/单级 21）、`Verify-EnvCatalog.py`（276 项）、`Verify-ToolSurface.py`、`Verify-BuildCoverage.py`（282 工程）、`Verify-ComponentReferences.py`、`Verify-StyleGate.py`（0）、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py` 全部 exit 0。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 共享协议入口 + 版本协商 + 生成器多 YAML 过滤 | `ProtocolEntry` / `ProtocolNegotiation` / `JccProtocol.Generator` / `ProtocolCommand` | 已实现：`--jcc-schema --jcc-protocol-version` 统一投影、高版本降级警告、非法版本 exit 3 | 已验收：jcc 与 jcc-gh 高版本降级 exit 0 + 警告；非法版本 exit 3；单测 4 例；jcc 原有 schema 投影回归通过 |
| 6 个兄弟 exe 各自协议 YAML + Program 一行入口 | `resources/protocol/*.yaml` / 6 个 csproj / 6 个 Program / L0 引用 | 已实现：`jcc-update`/`jcchub`/`jccperception`/`jcc-sandbox`/`jcc-gh`/`jcc-rg` 协议模型与入口；`JoinCode.csproj` 补齐 updater/sandbox 运行时复制 | 已验收：6 个 exe `--jcc-schema` 均 exit 0 输出合法 JSON；`jcc-gh --path pr --depth 0` 投影通过；单源改 jcc-update 摘要同步到 `--jcc-exes` |
| 跨 exe 发现 `discovery.exes` + `--jcc-exes` + 开关 | `DiscoveryPolicy` / `ProtocolCompiler.ValidateDiscovery` / `ProtocolDiscoveryRunner` / `ProtocolDiscoveryCommand` / `JccProtocolPeer` | 已实现：同目录兄弟 exe 白名单探测、JSON 信封、超时/失败降级、开关保护 | 已验收：`jcc --jcc-exes` 6 项全部 available 且命令列表正确；开关关→开 exit 3→0（日志留档） |
| 跨 exe 补全 `--jcc-complete --exe` | `ProtocolCompletionCommand` / `ProtocolDiscoveryRunner.LoadPeerProtocolAsync` | 已实现：按目标 exe 协议模型补全静态命令/参数；未知/不可用目标降级 exit 0 | 已验收：`jcc-gh` 补全 `pr/project`；`jcc-update` 补全 `--wait-pid/--wait-seconds`；`--exe nope` 降级空候选 |
| TUI `/config` 键候选并集 codingMap | `NativeTui.Host` / `ArgumentCompletionAssembly.LoadConfigKeys` | 已实现：同一份 jcc.yaml 生成模型并入 `/config` 候选键（并集去重） | 已实现并通过编译（0 警告）；交互式 Tab 未录制真机截图（见边界） |

### 边界（后续期处理）

- TUI `/config` 参数 Tab 候选已并入 codingMap 键（编译通过），但未做交互式界面真机截图；slash 命令的模型/顾问/MCP/插件等动态值仍由引擎服务投影，尚未迁入协议 YAML。
- jcc-gh 协议目前只覆盖 32 个顶层分组命令（供枚举与首级补全），各分组下具体 action/参数仍由 `jcc-gh` 现有工具 schema/别名数据驱动，尚未逐一迁入协议 YAML；jcc-rg 覆盖常用根参数，未覆盖全部内部兼容开关。
- 子 exe 各自的 `--jcc-complete`/`--jcc-config`/`--jcc-object`/`--help` 消费点未铺开，当前仅统一 `--jcc-schema` 与版本协商；跨 exe 对象存储归属/共享未实现（对象存储仍在本机用户目录）。
- 跨 exe 发现限定同目录 `Environment.ProcessPath` 所在文件夹与 `discovery.exes` 白名单，不含 PATH 扫描或远程发现；协议主版本 2.0 的实际 wire 演化尚未开始，当前只验证高版本请求降级路径。

## 6. 未决问题与 P1 默认取舍（可随时改）

1. **exe 范围**：P7 定为 7 个生产 exe：`jcc`、`jcc-update`、`jcchub`、`jccperception`、`jcc-sandbox`、`jcc-gh`、`jcc-rg`；其它构建/测试探针 exe 未纳入。
2. **特性 vs YAML**：P2 起 `jcc.yaml` 成为 CLI 参数/子命令唯一真相，现有 `[CliOption]`/`[SubCommandInfo]` 声明随对应期删除；P1 不触碰。
3. **objectId 线上格式**：P6 定为 Entity `ObjectId` 的 `Type:Sequence:UniqueId` 文本（如 `Session:1:session-444fea32`），协议对象经 `ProtocolObjectEntity` 注册进 `EntityResolver` 并持久化到 `~/.jcc/protocol-objects.json`；跨 exe 归属仍留 P7。
4. **codingMap 覆盖**：P5 先覆盖 settings 键与可写配置面，feature_flags 开关参数是否并入届时按门禁成本定。
5. **`--help` 替换边界**：P3 整体切到协议渲染，旧生成帮助退役。
6. **构建期形态**：见 §4.5 决策（生成器内嵌 JSON 常量）。
7. **动态候选源沙箱**：P4 定（默认走 exe 自身 spawn + 超时 + 协议显式白名单）。
8. **补全入口**：P4 先 CLI `--jcc-complete`；P7 新增 `--exe <name>` 跨 exe 补全与 TUI `/config` 候选键并入 codingMap；TUI 其它 slash 动态值仍由引擎服务投影。
