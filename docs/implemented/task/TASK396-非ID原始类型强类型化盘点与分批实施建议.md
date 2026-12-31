# TASK396 — 非 ID 原始类型强类型化盘点与分批实施建议

- 状态：进行中（盘点与建议完成；B0 值对象基建已落地，B1–B3 待实施）
- 日期：2026-12-31
- 范围：`modules/**/*.cs`（7035 个 C# 文件，排除 `obj`/`bin`）
- 边界：**不含任何 `*Id` 强类型化**（属 TASK359 进行中的工作）；盘点阶段不改代码，B0 起在本任务内落地

## 0. 结论摘要

1. **最值得先做的是「有单位/格式/安全语义」的原始类型，而不是把所有 `string` 包装一遍**：路径、时间/时长、URL/端点、命令、版本、哈希六类优先，凭据紧随其后。
2. **项目已有强类型基础设施，但没有覆盖非 ID 类型**：`ids/` 下 80 个强类型 ID（67 个 `readonly record struct` + 13 个 `sealed record class`）+ JSON 转换器是现成模板；`JccEnvVar`/`ProviderEnvVar`/`HttpContentType`/`ModelMarker` 证明「闭集用枚举、复合语义用值对象」可行；`PathNormalizer`/`TimeParameterGuard`/`DurationConfirmGuard` 则是「运行时护栏替代编译期类型」的证据——这些护栏正是强类型应该前置的部分。
3. **量化规模**：`string` 字段 9959 个、参数 16442 个；路径类声明 3459 处（1053 个文件）、时间/时长 1296 处（615 个文件）、URL/端点 1008 处（325 个文件）、命令/可执行 901 处、字节大小 823 处、工具名 1037 处。
4. **状态字符串和 JSON 载荷不是「值对象」问题**：状态/阶段（742 字段 + 489 参数）应优先用现有 `[EnumValue]` 枚举生成器收口；JSON 载荷（107 字段 + 440 参数）应走 DTO + `RelaxedJsonSerializer`（ADR 0133），不要新造 struct。
5. **实施必须分批**：先建 `values/` 基础与原语（B0），再按 P0→P1→P2 逐类迁移；每批以「新类型单测 + 编译 0/0 + 消费点清单 + 真机关键路径 + 门禁基线只减不增」为退出判据，禁止一次性全仓替换。

---

## 1. 目标与判定准则

### 1.1 要解决的问题

当前项目的强类型化集中在 ID：`modules/abstractions/abstractions_primitives_shared/ids/` 已有 80 个强类型 ID（67 个 `readonly record struct` + 13 个 `sealed record class`），配套 `From/Parse/TryParse/Value/IsEmpty` 与 JSON 转换器（见 TASK359）。但同一套代码里仍存在大量「语义不同、类型相同」的原始声明，典型后果：

- 秒、毫秒、分钟同为 `int`，跨接口传递时只能靠字段名猜单位；
- `string filePath`、`string dir`、`string workingDirectory` 跨接口互换，相对/绝对路径与分隔符归一化散落十几份实现；
- `string version` 用 `string.Compare` 比较，`"1.10"` 排在 `"1.9"` 前面；
- `string sha256Hex` 的「64 位十六进制」校验在信任目录、更新器、缓存三处各写一遍；
- `string url` 在 SSRF 校验前只是文本，`file://`、`localhost`、错误 scheme 只能在运行期发现；
- 权限白名单/黑名单用 `string toolName` 比较，拼写错误不会编译失败。

强类型的目标不是「减少 string 数量」，而是把**值的合法前提**从运行期分散校验前移到构造点和编译期，让错传在编译期失败，让格式错误在进入业务前失败。

### 1.2 什么值得强类型化（六条判定）

同时满足以下两条以上，才进入候选：

1. **跨边界**：跨方法、接口、DTO、模块或进程传递（局部变量与单方法内私有参数不在此列）。
2. **有结构**：值域可枚举，或有明确格式（64 位 hex、语义版本、绝对 URL、分支名）。
3. **有量纲**：存在秒/毫秒/分钟、字节/字符/token、百分比 0-100/比率 0-1 等换算。
4. **有安全语义**：路径穿越、SSRF、命令注入、凭据泄漏、权限判断。
5. **有重复校验**：同一个校验/归一化逻辑被复制到 3 处以上。
6. **错传成本高**：裸类型错传后编译不报错、运行期难发现且后果明显（安全、数据损坏、静默降级）。

### 1.3 什么不该强类型化（六条排除）

1. **纯局部变量与闭包临时值**：没有跨边界价值，只是噪音。
2. **纯展示文本**：用户消息、提示词、日志正文、UI 标题、错误文案。
3. **已经是 enum 或已有值对象**：`JccEnvVar`、`ProviderEnvVar`、`HttpContentType`、`ModelMarker`、`PermissionMode`、`EffortLevel`、`PathCommand` 等不得重复造。
4. **普通计数/下标**：`Count`、`Index`、`Capacity` 除非有特殊语义（如 0-based 行号、1-65535 端口），否则不值得包装。
5. **JSON/YAML 线格式 DTO 字段**：线上契约保持原始类型；强类型只进入内部模型与业务方法，边界用 `.Value` / `From` 转换或 JsonConverter 保持线格式（TASK359 已验证该策略）。
6. **性能极敏感的热路径**：除非 `readonly record struct` 零分配且不引入装箱、不增加分支，否则先用运行时护栏/分析器兜底。

### 1.4 三种实现形态选型

| 形态 | 适用 | 项目内先例 |
|------|------|-----------|
| `enum` + `[EnumValue]` 生成器 | 值域封闭、需要与字符串/YAML 互转 | `JccEnvVar`、`ProviderEnvVar`、`HttpContentType`、`PermissionMode` |
| `readonly record struct` + `From/Parse/TryParse` + `JsonConverter` | 开放值域但有格式/单位/安全约束 | `ids/*.cs` 80 个 ID、`ModelMarker` |
| `sealed record class` | 有引用语义、需要 null 与空值区分、组合多个字段 | `ShellCommand`、`SandboxGateDecision` |

> 决策口诀：**闭集先枚举；开放但可格式化/计量 → struct；复合对象 → record/record struct。** 不要用 struct 模拟 enum，也不要用 enum 模拟开放集合（如工具名、模型名）。

### 1.5 类型化决策流程

```
发现原始类型声明
  │
  ├─ 只在本方法内使用？─────────────── 否 → 保持原样（局部/展示文本/热路径）
  │
  ├─ 值域封闭且项目已有枚举生成器？── 是 → 加 [EnumValue] 枚举，不造 struct
  │
  ├─ 有单位/量纲（时间、字节、比例、端口）？─ 是 → 值对象 + 显式单位工厂
  │
  ├─ 有格式/安全语义（路径、URL、哈希、版本、分支、凭据）？─ 是 → 值对象 + 构造校验
  │
  ├─ 只是普通计数/下标？────────────── 是 → 保持原样（行号除外，行号有 1-based/0-based 语义）
  │
  └─ 是 JSON 载荷？───────────────── 是 → DTO 化，不是值对象化
```

---

## 2. 现状基线

### 2.1 已有强类型设施

| 设施 | 位置 | 现状 | 对本任务的复用价值 |
|------|------|------|--------------------|
| 字符串 ID 值对象 | `modules/abstractions/abstractions_primitives_shared/ids/` | 80 个强类型 ID（67 个 `readonly record struct` + 13 个 `sealed record class`），含 `From/Parse/TryParse/Value/IsEmpty/IComparable<T>` 与 `*IdJsonConverter`（JSON 裸字符串） | **直接复制模板**：私有字段、`Empty`、空串归一化、无隐式 string 转换 |
| 枚举元数据生成器 | `modules/generators/enum_metadata_generator/` | `[EnumValue("...")]` 生成 `ToValue/FromValue` | 闭集状态/模式/协议首选 |
| 环境变量枚举 | `JccEnvVar`（371 行）、`ProviderEnvVar`（361 行起） | JCC 与供应商环境变量名已枚举化 | 自定义供应商 env var 仍为 string，只需 `EnvVarName` 格式类型，不重复建全量枚举 |
| HTTP 内容类型 | `HttpContentType` | `application/json` 等 4 个值已枚举 | Hub/Update/Web 等仍裸串的消费点应改用它 |
| 模型标记 | `ModelMarker`（`provider/modelId`） | 已有 `Create/TryCreate/TryParse`、空白/控制字符校验 | 模型名场景优先复用它；名称型 `ModelId` 若 TASK359 已覆盖则不再新建 |
| 路径归一化 | `PathNormalizer`（`Normalize`/`TrimTrailingSeparators`/`GetLeafName`/`EqualsOrdinal`/`EqualsIgnoreCase`） | 静态工具，string in/out；全仓仍有 17+ 处私有 `NormalizePath` | 值对象内部复用其归一化逻辑，消灭私有副本 |
| 时间参数护栏 | `TimeParameterGuard`（`DurationMs`/`Percent`） | 运行期回退 + 错误登记（TASK367） | 证明时间/百分比单位是已知痛点；强类型可把「合法值」前移 |
| 时长确认门卫 | `DurationConfirmGuard` + `DurationUnit` | 秒/毫秒单位目录 + 二次确认（ADR 0216） | `Duration` 类型可直接复用 `DurationUnit` 语义，减少重复 |
| 配置键单一清单 | `ConfigKeys` + `ConfigKeyRegistry` | 键名 const + 类型/描述/路径/选项集中登记 | `ConfigKey` 值对象只需包键名并复用注册表校验 |
| Shell 命令解析 | `ShellCommand`（`sealed record`） | 已解析 `RawCommand/CommandName/Arguments/ReferencedPaths` | 命令链应传 `ShellCommand`/`CommandLine`，而不是继续传裸 `string command` |

### 2.2 量化盘点

扫描口径：`modules/**/*.cs`，排除 `obj`/`bin`；字段/属性/参数声明按驼峰分词归类；括号内为「字段数 / 参数数 / 文件数」。参数统计含方法声明，数字用于量级排序，不宣称逐条精确。后缀统计为「声明处（含局部变量）」的正则计数，用于交叉验证。

| 类别 | 声明规模（字段/参数/文件） | 后缀统计 | 说明 |
|------|---------------------------|----------|------|
| 路径 | 995 / 2464 / 1053 | `StringPath` 2710 处 / 927 文件 | 全仓最大类别 |
| 时间/时长 | 769 / 527 / 615 | `*Ms` 657 / `*Seconds` 122 / `*Minutes` 20 | 三种单位并存 |
| 状态/阶段 | 742 / 489 / 572 | — | 多数应改 enum |
| 工具名 | 375 / 662 / 407 | — | 注册表/权限/路由键 |
| URL/端点 | 636 / 372 / 325 | `StringUrl` 444 / 202 | 安全相关 |
| 命令/可执行 | 164 / 737 / 346 | — | Shell/沙箱/删除守卫链 |
| 大小/容量 | 454 / 369 / 413 | `BytesSize` 468 / 250 | 字节与 token 混用 |
| 模型/供应商 | 270 / 452 / 229 | — | 优先 `ModelMarker`/枚举 |
| JSON/载荷 | 107 / 440 / 249 | — | 应 DTO 化 |
| 凭据 | 285 / 243 / 230 | — | 安全相关 |
| 比例/权重 | 313 / 127 / 225 | `PercentRatio` 83 / 61 | 0-100 与 0-1 混用 |
| 版本 | 150 / 45 / 116 | `StringVersion` 67 / 42 | 字符串比较风险 |
| 哈希/摘要 | 58 / 92 / 80 | `StringHash` 94 / 57 | 64 hex 校验重复 |
| Git 分支/提交 | 64 / 80 / 74 | `StringBranch` 50 / 33 | 分支名与 SHA 同型 |
| 行号/列号 | — | `IntLineColumn` 144 / 51 | 1-based 与 0-based 混用 |
| 端口 | 23 / 34 / 33 | `IntPort` 41 / 25 | 1-65535 校验分散 |
| MIME/内容类型 | 15 / 45 / 34 | — | 已有 `HttpContentType` 未普及 |
| 环境变量 | 55 / 27 / 49 | — | JCC/Provider 已枚举，自定义仍 string |
| 配置键 | 9 / 5 / 9 | — | 分类口径偏窄；`ConfigKeyRegistry` API 仍收 string |
| Token 计数 | 57 / 49 / 63 | — | 与字节混用 |

全仓 `string` 字段 9959 个、`string` 参数 16442 个；`DateTime` 字段/属性 427 处、`DateTimeOffset` 311 处（时间语义也不统一）。

### 2.3 盘点方法

- 扫描脚本：`.xxx/analysis/primitive_scan.py`（语义分类，输出 JSON）、`.xxx/analysis/suffix_scan.py`（后缀统计）。两者均为本机临时产物，不入库（`.xxx/` 已在 `.gitignore`）。
- 分域复核：抽象/宿主、工具/认知、服务/感知/存储/持久化、护栏/插件/LLM/组合四组，共复核 120 个具体落点；本文附录 B 只保留最有代表性的 45 条。
- 既有文档：TASK359（ID 强类型化模式与边界策略）、ADR 0133（JSON DTO）、ADR 0241（配置/开关/分层）、ADR 0216（时长确认）。

---

## 3. 候选总表（按优先级）

| 优先级 | 类别 | 建议类型 | 声明规模（字段/参数/文件） | 迁移成本 | 主要收益 |
|--------|------|----------|---------------------------|----------|----------|
| P0 | 时间/时长 | `Duration`（内部 `TimeSpan`，显式单位工厂） | 769 / 527 / 615 | 高 | 消灭秒/毫秒/分钟错传；已有护栏证明痛点 |
| P0 | 路径 | `FilePath` / `DirectoryPath`（可带绝对性标记） | 995 / 2464 / 1053 | 高 | 统一分隔符/相对绝对语义；压缩 17+ 份私有归一化 |
| P0 | URL/端点 | `HttpUrl` / `EndpointUrl`（scheme + host 校验） | 636 / 372 / 325 | 中高 | SSRF 前置；连接前失败而非运行中失败 |
| P0 | 命令/可执行 | `CommandLine` + 复用 `FilePath`/`ShellCommand` | 164 / 737 / 346 | 中 | 删除守卫/沙箱/超时杀进程链统一入口 |
| P0 | 版本 | `SemanticVersion` / `ProtocolVersion` | 150 / 45 / 116 | 低 | 字符串比较错误；协议协商可测 |
| P0 | 哈希/摘要 | `Sha256Hex`（另按需 `Md5Hex`） | 58 / 92 / 80 | 低 | 64 hex/大小写/算法统一 |
| P1 | 凭据 | `SecretString`（`ToString` 脱敏） | 285 / 243 / 230 | 中 | 防日志/异常泄漏；密钥集中取值 |
| P1 | 字节大小 | `ByteSize`（内部 `long` 字节） | 454 / 369 / 413 | 中 | int/long 混用与下界；与 token 区分 |
| P1 | 端口 | `PortNumber`（1-65535；0 表示自动分配单独语义） | 23 / 34 / 33 | 低 | 越界前置；host:port 拼接统一 |
| P1 | Git 分支/提交 | `GitBranchName` / `CommitSha` | 64 / 80 / 74 | 低中 | 分支名与 SHA 不再互传；短 SHA 显式 |
| P1 | 工具名 | `ToolName`（开放集合，注册表校验） | 375 / 662 / 407 | 中高 | 权限/路由/注册表键一致；拼写编译期可见 |
| P1 | 行号/范围 | `LineNumber`（1-based）/ `LineOffset`（0-based）/ `LineRange` | 144 / 51 | 中 | 消灭 ±1 错位；LSP 转换集中 |
| P1 | MIME/扩展名 | `MimeType` / `FileExtension` | 15 / 45 / 34 | 低 | 小写/去参数/去点统一 |
| P2 | 百分比/比率 | `Percent`（0-100）/ `Ratio`（0-1）/ `Confidence` | 313 / 127 / 225 | 中 | 100 倍量纲错误 |
| P2 | Token 计数 | `TokenCount` | 57 / 49 / 63 | 低中 | 与字节/字符区分 |
| P2 | 配置键 | `ConfigKey`（复用 `ConfigKeyRegistry`） | 9 / 5 / 9 | 中 | 键名断链；表外键显式标记 |
| P2 | 环境变量名 | `EnvVarName`（仅自定义供应商路径） | 55 / 27 / 49 | 低 | 格式校验；Jcc/Provider 枚举已覆盖大部分 |
| P2 | 状态/阶段 | **enum + `[EnumValue]`**（不是 struct） | 742 / 489 / 572 | 高 | 穷举与 switch 完整；消灭魔法串 |
| P2 | JSON 载荷 | **DTO + `RelaxedJsonSerializer`**（不是 struct） | 107 / 440 / 249 | 视情况 | 类型安全；已有 ADR 0133 |
| P2 | 时间语义 | 统一 `DateTimeOffset`（不新建 UtcInstant） | `DateTime` 427 / `DateTimeOffset` 311 | 中 | 时区/Kind 往返一致 |

---

## 4. P0 详解

### 4.1 时间/时长：`Duration`

**证据**

- `modules/abstractions/primitives/core_transport/BridgeConfig.cs:56,65,68,133`：同文件 `JwtExpirationSeconds`（3600）、`ApiTimeoutSeconds`（30）、`SessionTimeoutMinutes`（30）、`SessionTimeoutMs`（0）四个 `int`，秒/分钟/毫秒三单位混用。
- `modules/abstractions/abstractions_configuration/settings/CacheAndToolExecutionSettings.cs:10,35,45,178,188`：`ExpirationMinutes`、`ExecutionTimeoutSeconds`、`ToolCacheExpirationMinutes`、`TimeoutSeconds`、`RetryDelayMs` 同文件并存。
- `modules/services/perception_daemon/PerceptionDaemonOptions.cs:15-42`：`TickMs`、`IdleTimeoutMs`、`DefaultIntervalMs`、`MinIntervalMs`、`MaxIntervalMs`、`DefaultTtlMs`、`MinTtlMs`、`MaxTtlMs` 全部裸 `int`，默认值 `1800000`、`86400000` 无单位。
- `modules/abstractions/abstractions_primitives_models/src/models_io/ssh/SshSessionConfig.cs:8,27,30,36,39`：`Port` 与 `ConnectionTimeoutMs`/`KeepAliveIntervalMs`/`ReconnectDelayMs`/`MaxReconnectDelayMs` 同为 `int`，相邻构造易错位。
- 全仓 `*Ms` 657 处 / `*Seconds` 122 处 / `*Minutes` 20 处。

**建议类型**

```csharp
public readonly record struct Duration : IComparable<Duration> {
    public static Duration Zero => default;
    public TimeSpan Value { get; }
    public bool IsZero => Value == TimeSpan.Zero;
    public static Duration FromMilliseconds(long value) => new(TimeSpan.FromMilliseconds(value));
    public static Duration FromSeconds(double value) => new(TimeSpan.FromSeconds(value));
    public static Duration FromMinutes(double value) => new(TimeSpan.FromMinutes(value));
    public static Duration FromTimeSpan(TimeSpan value) => new(value);
    public long TotalMilliseconds => (long)Value.TotalMilliseconds;
    public double TotalSeconds => Value.TotalSeconds;
    public int CompareTo(Duration other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString("c");
}
```

- 内部唯一表示 `TimeSpan`（100ns 精度），对外只暴露显式单位工厂；**不提供** `implicit operator int` / `implicit operator TimeSpan`（TASK359 经验：隐式转换会让强类型失效）。
- 配置 DTO 保留 `int` 秒/毫秒字段以兼容现有 YAML；映射到内部模型时 `Duration.FromSeconds(...)` / `FromMilliseconds(...)`。若直接给 DTO 加 `Duration`，必须配 JsonConverter 并做契约测试。
- 与 `DurationUnit` 的关系：`DurationUnit` 继续作为「参数目录声明单位」的元数据；`Duration` 是运行时值。两者可组合（`DurationUnitConverter.ToDuration(value, unit)`），避免重复定义单位语义。

**迁移边界**：先迁配置模型 → 跨接口参数 → 内部实现；`Task.Delay(int)`/`CancellationTokenSource(int)` 等 BCL 调用点在最后一步显式 `.Value` 或 `.TotalMilliseconds`，不要给 BCL 造扩展隐式转换。

### 4.2 路径：`FilePath` / `DirectoryPath`

**证据**

- `modules/abstractions/abstractions_configuration/settings/SettingsEditValidator.cs:13,36,58`：`string filePath` 连续三个公开方法参数。
- `modules/services/bridge/core/context/BridgeCoreParams.cs:10`：`required string Dir`；`:16` `required string Branch`；`:25,111` `required string BaseUrl`——路径、分支、URL 三种语义同为 string。
- `modules/abstractions/abstractions_models/models_agent/agent/agent_core/AgentWorktreeSession.cs:16,21,31,41`：`OriginalCwd`、`WorktreePath`、`GitRootPath`、`BaseCommitSha` 同为 string。
- `modules/apps/updater/UpdaterOptions.cs:9,15,24`：`ZipPath`、`TargetDirectory` 等路径裸串。
- 全仓 `StringPath` 2710 处 / 927 文件；`PathNormalizer` 之外仍有 17+ 个私有 `NormalizePath`/`NormalizeProjectPath`（`TrustFolderManager.cs:90`、`InMemoryFileSystem.cs:573`、`PathPermissionChecker.cs:272`、`FileStateCache.cs:132`、`ThrottledFileService.cs:526`、`WorktreeCommands.cs:110`、`SessionResumeStep.cs:131` 等）。

**建议类型**

```csharp
public readonly record struct FilePath : IComparable<FilePath> {
    public static FilePath Empty => default;
    public string Value { get; }                  // 已做分隔符归一化、去尾分隔符
    public bool IsEmpty => Value.Length == 0;
    public bool IsAbsolute => Value.Length > 0 && Path.IsPathFullyQualified(Value);
    public static FilePath From(string? value);   // null/空 → Empty；宽松归一化
    public static FilePath Parse(string value);   // 非空；非法字符/空段拒绝
    public static bool TryParse(string? value, out FilePath result);
    public FilePath ResolveAgainst(DirectoryPath root); // 仅显式解析，不改变 IsAbsolute
    public int CompareTo(FilePath other) => string.CompareOrdinal(Value, other.Value);
    public override string ToString() => Value;
}
```

- `DirectoryPath` 同构，但语义用于目录；`FilePath` 与 `DirectoryPath` 不能互相隐式转换。
- **不做文件系统 IO**：构造不检查存在性/可写性（类型不应有 IO 副作用）；安全检查仍走 `IRealPathResolver`/`PathValidator`，但输入已是 `FilePath`，减少「这段 string 到底是路径吗」的重复判断。
- `PathNormalizer` 保留为静态工具，`FilePath.From` 内部复用它；逐步把 17+ 份私有 `NormalizePath` 收敛到同一实现。**依赖方向先决条件（B0）**：`PathNormalizer` 现在在 `abstractions_primitives_utils`，而该工程引用 `abstractions_primitives_shared`（utils→shared），shared 不能反向引用 utils；落地时把 `PathNormalizer` 下沉到 `abstractions_primitives_shared/shared/`（命名空间 `JoinCode.Abstractions.Utils` 不变），原 utils 文件归档到 `.xxx/`，不保留第二份实现。
- 先引入 `FilePath`/`DirectoryPath` 两个类型；等消费点稳定后再评估是否拆 `AbsolutePath`/`RelativePath`，避免第一版类型代数过重。

### 4.3 URL/端点：`HttpUrl` / `EndpointUrl`

**证据**

- `modules/abstractions/abstractions_entity/core_entity/tool_execution/WebFetchEntity.cs:9`：`string Url`（Web 抓取入口，SSRF 关键）。
- `modules/abstractions/abstractions_primitives_pipeline/src/hooks/core/HttpHook.cs:12`：`required string Url`。
- `modules/abstractions/abstractions_configuration/llm/HubConfigDefaultDto.cs:38`：`string Endpoint`；`modules/llm/core/adapters/chat/services/HubQueryService.cs:220`：`string Endpoint = "http://localhost:3457"`。
- `modules/mcp/mcp/auth/o_auth/McpOAuthOptions.cs:26,46`：`TokenUrl`、`TokenStoragePath`；`modules/guard/guard_oauth/OAuthOptions.cs:26,31,36,41`：`AuthorizeUrl/TokenUrl/RevocationUrl/RedirectUri`。
- `modules/services/bridge/client/BridgeApiOptions.cs:21,25`：`BaseUrl` 与 `ApiKey` 相邻同为 string；`modules/services/hub/server/AgentHubServer.Catalog.cs:95-96`：`FetchModelsForProviderAsync(string name, string endpoint, string protocol, string apiKey)` 四个相邻 string（URL/协议/凭据）。
- 全仓 `StringUrl` 444 处 / 202 文件；`new Uri(` / `Uri.TryCreate` 仅 113 处——大部分 URL 没有前置校验。

**建议类型**

```csharp
public readonly record struct HttpUrl : IComparable<HttpUrl> {
    public Uri Value { get; }
    public string Scheme => Value.Scheme;         // 仅 http/https
    public static HttpUrl Parse(string value);     // 绝对地址 + http/https；空/相对拒绝
    public static bool TryParse(string? value, out HttpUrl result);
    public override string ToString() => Value.AbsoluteUri;
}
```

- 需要支持 `ws/wss` 的 MCP/Bridge 场景，用 `EndpointUrl` 带允许 scheme 集合（`http/https/ws/wss`）；API 路由（如 `repos/{owner}/{repo}`）用 `ApiRoute`，不要塞进 `HttpUrl`。
- SSRF 规则（私网段、DNS 重绑定、重定向同源）不在类型内实现，仍在 `SsrfGuardRules`；但类型保证「语法上是一个绝对 http(s) URL」，安全层只需处理主机/策略。
- 配置 DTO 保留 string；内部模型/接口用 `HttpUrl`。`JccEndpoints` 常量可改为返回 `HttpUrl` 的静态属性（或 `const` 保留 + `HttpUrl.Parse` 边界），避免常量类继续输出裸串。

### 4.4 命令/可执行：`CommandLine` + `ShellCommand`

**证据**

- `modules/cognition/hands_shell/system_actuator/abstractions/SystemActuatorLaunchTarget.cs:5` 与 `SystemActuatorCommandContextState.cs:44`：两份 `string Command`，命令全文裸串贯穿启动链。
- `modules/cognition/hands_shell/shell/handlers/defense/PowerShellDeletionGuard.cs:24`：删除安全防线 `Validate(string command, string shellPath)`。
- `modules/cognition/hands_shell/shell/handlers/middleware/ShellSandboxPolicy.cs:33-39`：沙箱绕过判定 `Resolve(string command, ...)`。
- `modules/cognition/hands_core/tool_handlers/system_tools/utils/LongRunningTaskRegistry.cs:35-42`：`StartTaskAsync(string command, string originalTool, string? workingDirectory, int timeoutMinutes)`，内部 `timeoutMinutes * 60 * 1000` 手写换算。
- 已有 `ShellCommand`（`modules/abstractions/guard/security/shell/core/ShellCommand.cs`）具备 `Parse`/`SplitSubcommands`/`ReferencedPaths`，但大量调用方仍直接传 raw string。

**建议类型**

```csharp
public readonly record struct CommandLine {
    public static CommandLine Empty => default;
    public string Value { get; }                 // 原始命令文本，非空才有意义
    public bool IsEmpty => Value.Length == 0;
    public static CommandLine From(string? value); // null/空白 → Empty；保留原文
    public static CommandLine Parse(string value); // 非空、长度上限
    public ShellCommand ToShellCommand();          // 复用既有解析，不另写一套
    public override string ToString() => Value;
}
```

- `CommandLine`：非空、长度上限、保留原始文本；`ToShellCommand()` 复用现有解析；`IsEmpty` 明确。
- 可执行文件路径复用 `FilePath`（或新增轻量 `ExecutablePath` 包装 `FilePath`）；命令名可选 `CommandName`（首词，非空）。
- **强类型不替代安全判定**：删除守卫/沙箱仍必须对 `ShellCommand` 的分段/危险标志做判定；但类型统一后，任何新入口都无法直接绕过 `ShellCommand.Parse` 传裸串，减少「某条路径忘了解析」的漏洞面。
- 迁移优先级：`PowerShellDeletionGuard`、`ShellSandboxPolicy`、`SystemActuator*`、`LongRunningTaskRegistry` 先迁；工具对外 JSON 参数仍保留 string，进入 handler 后 `CommandLine.From` 包装。

### 4.5 版本：`SemanticVersion` / `ProtocolVersion`

**证据**

- `modules/apps/cli/pipe/bridge/BridgeConnectionNegotiator.cs:17-31,71-86`：`SupportedVersions` 是 `FrozenSet<string>`（`"1.0"/"1.1"/"2.0"`），另写 `VersionComparerComparer`：先 `Version.TryParse`，失败回退 `string.Compare`；命名与实现都暴露「没有统一版本类型」。
- `modules/abstractions/abstractions_primitives_shared/shared/UpdateManifest.cs:12,35,72`：`LatestVersion`、`Version`、`MinUpgradeFrom` 全是 string；`UpdateManifestEntry.Sha256` 也是 string。
- `modules/abstractions/transport_contracts/bridge/messages/BridgeMessage.cs:373,386`：`Version = "1.0.0"`；`BridgeServerMessage.cs:32`：`required string Version`；`BaseToolManifest.cs:9`：`Version = "1"`。
- `modules/abstractions/abstractions_models/models/models_code/skill/SkillDefinition.cs:17`：`string Version = "1.0"`。
- 全仓 `StringVersion` 67 处 / 42 文件；`Version.TryParse`/`Version.Parse` 仅 5 处——绝大多数版本号从未被结构化比较。

**建议类型**

```csharp
public readonly record struct SemanticVersion : IComparable<SemanticVersion> {
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public string? PreRelease { get; }
    public string? BuildMetadata { get; }
    public static SemanticVersion Parse(string value);      // 支持 1 / 1.2 / 1.2.3 / 1.2.3-beta.1
    public static bool TryParse(string? value, out SemanticVersion result);
    public int CompareTo(SemanticVersion other);             // 按段比较，预发布按 SemVer 规则
    public override string ToString();
}
```

- `ProtocolVersion` 可复用 `SemanticVersion` 或单独封装「受支持集合 + 协商」；不要在业务代码再写 `string.Compare`。
- `UpdateManifest`/`BridgeMessage` 等 JSON DTO 保留 string；内部更新检查、协商、插件加载用 `SemanticVersion`。若 DTO 加 `JsonConverter`，必须做线上格式契约测试（TASK359 的 `TypedIdJsonContractTests` 是模板）。
- `"1"` 这类只有主版本号的清单值要定义归一化规则（`1` → `1.0.0`），并在 `Parse` 文档中写死。

### 4.6 哈希/摘要：`Sha256Hex`

**证据**

- `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliToolPolicyTrustCatalog.cs:11,25,74-75`：`TrustEntry(string Hash, ...)`、`Verify(string policyId, string sha256Hex, ...)`，`Parse` 时手工校验 `hash.Length != 64 || !hash.All(Uri.IsHexDigit)`。
- `modules/abstractions/abstractions_primitives_shared/shared/UpdateManifest.cs:47,84`：`string Sha256`、`string? BundleSha256`（注释明确「小写十六进制」）。
- `modules/perception/code_index/chunk/ChunkInfo.cs:24`、`InMemoryIndexStore.cs:80`、`SyncFileEntry.cs:10`：`string ContentHash` 三处同名异义（文件内容/索引条目/同步文件）。
- `modules/guard/guard_hooks/execution/interception/defense/ArgvHashNode.cs:28,42`：`string ComputeArgvHash(...)`；`BashDefenseContext.cs:34`、`BashDefense.cs:53`：`string? providedHash`/`string? ArgvHash`，`TrimStart('#')` 与大小写处理散落。
- 全仓 `StringHash` 94 处 / 57 文件。

**建议类型**

```csharp
public readonly record struct Sha256Hex : IComparable<Sha256Hex> {
    public string Value { get; }                 // 固定小写 64 位 hex
    public static Sha256Hex Parse(string value); // 长度/字符集校验，统一小写
    public static bool TryParse(string? value, out Sha256Hex result);
    public static Sha256Hex FromBytes(ReadOnlySpan<byte> bytes);
    public int CompareTo(Sha256Hex other) => string.CompareOrdinal(Value, other.Value);
    public override string ToString() => Value;
}
```

- 按算法分开类型（`Md5Hex` 只在确实需要 MD5 的展示/缓存场景使用）；不要用一个 `ContentHash` 隐式表示所有算法。
- `ArgvHash` 是「SHA256 前 6 位」的展示/确认码，建议单独 `ArgvHash`（6 hex）而不是复用 `Sha256Hex`，避免长度语义混淆。
- JSON DTO 保留 string；`CliToolPolicyTrustCatalog` 等内部校验路径改为 `Sha256Hex.Parse`，删除重复的 length/hex 检查。

---

## 5. P1/P2 详解（简）

### 5.1 凭据：`SecretString`（P1）

- 证据：`modules/guard/guard_oauth/TokenStorage.cs:40-44`（`AccessToken`/`RefreshToken`/`TokenType` 全 string）；`OAuthOptions.cs:21`（`ClientSecret`）；`VendorProfile.cs:123`（`ApiKey`）；`SshSessionConfig.cs:15,18,21`（`PrivateKey`/`Passphrase`/`Password`）；`BridgeConfig.cs:53,59,62`（`JwtSecretKey`/`EncryptionKeyBase64`/`ApiKey`）。
- 建议：`SecretString` 私有字段、`Reveal()` 唯一取值、`ToString()` 返回 `"***"`、`IsEmpty`；JSON 转换器如需回写配置则写明文，但类型注释明确「禁止日志/异常输出」，并在 `ToString`/`DebuggerDisplay` 双重脱敏。
- 注意：这不是加密方案，只是防误泄漏；真正存储安全仍由 `SecretId`/凭据存储治理。迁移优先 OAuth/供应商配置/SSH，工具 JSON 入参保留 string。

### 5.2 字节大小：`ByteSize`（P1）

- 证据：`FileOperationConfig.cs:14,28,34,40`（`long MaxReadSize`、`int MaxWriteSize`、`int BufferSize`、`int BinaryDetectionBufferSize`，同文件 int/long 混用）；`DownloadOptions.cs:18,25,33,44,47`（5 个 long 全是字节）；`PithosOptions.cs:68,100`；`MemoryTruncator.cs:39`（`int MaxBytes`）。
- 建议：`readonly record struct ByteSize(long Bytes)`，`FromBytes/FromKilobytes/FromMegabytes`、`TotalBytes`、`CompareTo`、`ToString()` 格式化；统一 `long` 底层，禁止负值。
- 与 `TokenCount` 分开：token 不是字节，禁止互相隐式转换。

### 5.3 端口：`PortNumber`（P1）

- 证据：`SandboxConfig.cs:100,103`（`int HttpProxyPort`/`SocksProxyPort`）；`AgentHubServer.cs:23,26,48,49,58`（`TcpPort`、`Port`、`http://{host}:{port}` 拼接）；`BridgeServer.cs:28,57,75`；`PerceptionDaemonOptions.cs:6`。
- 建议：`PortNumber` 1-65535；`0` 表示自动分配时用 `PortNumber?`（null=自动）或显式 `PortNumber.Any`，文档写死语义，禁止裸 `0` 特殊值。
- 与 `HostName`/`HttpUrl` 组合时统一 `HostPort` 解析，解决 IPv6 与手拼 `host:port`。

### 5.4 Git 分支/提交：`GitBranchName` / `CommitSha`（P1）

- 证据：`WorktreeEntity.cs:11`（`string BranchName`）；`AgentWorktreeSession.cs:26,41`（`BranchName`、`BaseCommitSha`）；`BootstrapWorktreeModels.cs:11,14,31`；`MergeQueueModels.cs:10,26`；`AgentCompletedEventArgs.cs:28`/`AgentTaskNotification.cs:32`（`WorktreeBranch`）。
- 建议：`GitBranchName` 校验 Git ref 格式（禁止空白、`~^:?*[`、`..`、末尾 `.`/`/` 等）；`CommitSha` 允许 7-64 位 hex（短 SHA 可显式 `IsShort`），统一小写；两者不可互转。
- DTO 线格式保留 string；只改内部 Git/worktree 链路。

### 5.5 工具名：`ToolName`（P1）

- 证据：`LocalToolRegistry.cs:119,138,235,274`（`string toolName` 作为注册表字典键与 API）；`GhDispatcher.cs:4`（`FrozenDictionary<string, MethodInfo>`）；`SessionToolMap.cs:265`（`BuildToolName` 截断 `"bash:" + command[..50]`）；`HookInput.cs:5`、`PermissionRequest.cs:10`、`ToolCallRequest.cs:9`。
- 建议：`ToolName` 为开放集合 `readonly record struct`：非空、长度上限、字符集 `[A-Za-z0-9_.:-]`，Ordinal 比较；注册表/权限集合/路由用 `ToolName` 键；`*ToolNameEnumConstants` 继续作为生成来源，提供 `ToolName.FromConstant(...)` 或 implicit 禁止、显式 `ToolName.From`。
- 边界：MCP 工具参数仍收 string，进入 handler 后转换；插件工具名动态注册，`ToolName` 只做格式校验，不强制在静态枚举中。

### 5.6 行号/范围：`LineNumber` / `LineOffset` / `LineRange`（P1）

- 证据：`FileToolHandlers.Snip.cs:8`（`start_line` 注释 **0-based**）；`FileToolHandlers.Edit.cs:238-239`（`start_line`/`end_line` 注释 **1-based**）；`FileToolHandlers.Read.cs:9`（`int? offset` 注释 **1-based**）；`LspCommands.cs:267,271`（工具 1-based → LSP `line - 1`/`character - 1`）；`ILspService.cs:15,20,25,30`（`int line, int character`）；`ChunkMetadata.cs:16-24`（`StartLine`/`EndLine`/`ParentStartLine`/`ParentEndLine`）。
- 建议：`LineNumber` 构造 `>=1`；`LineOffset` 构造 `>=0`；`LineRange` 校验 `Start <= End` 且同基准；只提供显式 `ToOffset()`/`ToLineNumber()`，禁止隐式 int 转换。LSP 边界可单独 `LspPosition` 封装 0-based line/character，避免每个 handler 手写 ±1。
- 这是**已有 correctness 风险**，不是纯风格：同一文件族里 0-based 与 1-based 混用。

### 5.7 MIME/扩展名：`MimeType` / `FileExtension`（P1）

- 证据：`ToolContent.cs:25`（`string MimeType`）；`IMcpOutputStorage.cs:14`（`string mimeType`）；`LanguageInfo.cs:19`（`MimeType`）；`MimeTypeExtensionMapper.cs:13`（`GetExtension(string? mimeType)` 与扩展名互相推断）；`ImageResizer.cs:189`（`GetNormalizedMediaType(..., string extension)`）。
- 建议：`MimeType` 小写、剥离 `;charset=` 参数、校验 `type/subtype`；`FileExtension` 不含点、小写；两者提供映射表但不在类型内做 IO。已有 `HttpContentType` 是枚举，HTTP 头场景继续用它；`MimeType` 用于文件/工具内容等开放集合。

### 5.8 百分比/比率：`Percent` / `Ratio` / `Confidence`（P2）

- 证据：`PollConfig.cs:37`（`double JitterPercent` 注释 0.1=10%）；`CapacityWake.cs:33,37,72,76`（`int ScaleUpThreshold` 80）；`PithosOptions.cs:75`（`double BloomFilterFalsePositiveRate` 0.01）；`ParallelExecutionEngine.cs:259`（`double CompletionPercentage` 0-100）；`MemoryAgeInfo.cs:30,40`（`double HealthScore` 0-100）；`LayoutAuditModels.cs:30`（`double MismatchPercent` 0-100）。
- 建议：`Percent` 0-100、`Ratio` 0-1 两个不可互换的值对象；`Confidence` 可用 `Ratio` 的子集或单独类型，拒绝 NaN/Infinity。配置 DTO 可保留 double，但映射到内部模型时转换；`TimeParameterGuard.Percent` 的业务下限（1）不放进类型，类型只保证 0-100。
- 这是隐蔽的 100 倍错误来源，适合在时间/字节之后做。

### 5.9 Token 计数：`TokenCount`（P2）

- 证据：`TokenBudgetManager.cs:14,23`（`long Amount` 实际是 token 数）；`Goal.cs:16`（`int TokenBudget`）；`LlmExecutionSettings.cs:153`（`int MaxTokens`）；`TokenBudgetManager.cs:36`（`double Threshold` 0-1）。
- 建议：`TokenCount(long)` 非负；`TokenBudget` 可为 `TokenCount` + `TokenCount`（used/limit）组合；与 `ByteSize` 分开。优先级低于字节，因为涉及 LLM token 计费/预算的路径相对集中。

### 5.10 配置键：`ConfigKey`（P2）

- 证据：`ConfigKeyRegistry.cs:44,57,65,70,75,92` 全部 API 接受 `string key`；`ConfigKeys` 24 个 `const string`（`ConfigKeyRegistry.cs:420-468`）；`FeatureFlagCatalog.GetInt("...")` 等字面量仍散落（如 `DurationConfirmGuard.cs:119`、`FileOperationConfig.cs:59`）。
- 建议：`ConfigKey` 包装键名，`From/Parse` 校验点分路径格式；`ConfigKeyRegistry.Get/TryGet` 重载接受 `ConfigKey`；表外键保留 `IsRegistered=false`，不硬失败（现有行为）。迁移只覆盖内部 API，`config_get/config_set` 等工具参数仍收 string。低优先级但可显著降低拼写/断链。

### 5.11 环境变量名：`EnvVarName`（P2）

- 证据：`JccEnvVar`/`ProviderEnvVar` 已覆盖固定枚举；`VendorProfile.cs:19,62`、`ProfileSettings.cs:25`、`SearchProviderProfileSettings.cs:11,15` 仍有 `string ApiKeyEnvVar`/`EndpointEnvVar`（自定义供应商无法预知名称）。
- 建议：`EnvVarName` 校验 `[A-Za-z_][A-Za-z0-9_]*`、长度上限；只用于自定义配置字段；固定 JCC/Provider 变量继续用现成枚举，禁止重复枚举。

### 5.12 状态/阶段：用 enum，不是 struct（P2）

- 证据：`PermissionMode` 枚举已存在，但 `ToolPermissionFilter.cs:51`、`PermissionHookExecutor.cs:203`、`CoordinatorHandler.cs:31`、`HookInputFactory.cs:80` 仍以 `string? PermissionMode` 传；`CurrentSettings.cs:26,33,61,110,239` 有 `string? EffortLevel/CompactionMode/DefaultShell/OutputStyle`；`SessionEvent.cs:68` 的 `required string Type`（`user/message`/`tool/call`）；`McpServerSettings.cs:21`/`McpConfigFile.cs:14` 的 `string? Type`（`stdio` 等）。
- 建议：这是**枚举专项**，不是值对象批次：对每个闭集列出全部取值 → 加 `[EnumValue]` 枚举 → 配置 DTO 用 JsonConverter 保持线上字符串 → 删除 fallthrough 默认分支（未知值 fail-closed 或显式 Unknown）。优先 `PermissionMode`、`EffortLevel`、`McpTransportType`、`SessionEventType` 四组。
- 与 P0/P1 分开排期，避免「值对象清单」被状态枚举的巨量消费点拖垮。

### 5.13 JSON 载荷：DTO 化，不是 struct（P2）

- 证据：全仓 `string json/payload/body` 类字段 107、参数 440；项目已有 ADR 0133「网络/内存 JSON 用 DTO 双向转换」与 `RelaxedJsonSerializer`。
- 建议：不新增 JSON 值对象；把跨模块传递的 `string json` 改为具体 DTO，使用 `JsonContext` 源码生成 + `RelaxedJsonSerializer`。本清单只把它列为「相邻治理项」，不进入强类型值对象批次。

### 5.14 时间语义：统一 `DateTimeOffset`（P2）

- 证据：`DateTime` 字段/属性 427 处，`DateTimeOffset` 311 处；`StateDocuments.cs:18,34,36`、`Entity.cs:21,35,40`、`SwarmFormationModels.cs:108,152,154` 等持久化模型用 `DateTime`。
- 建议：不新建 `UtcInstant` 值对象（.NET 的 `DateTimeOffset` 已足够强类型）；先做**约定 + 分析器**：跨进程/持久化模型一律 `DateTimeOffset`，序列化用 ISO 8601；`DateTime` 仅限进程内单调计时外的本地显示。与 `Duration` 同批评审，避免重复时间抽象。

---

## 6. 目标类型设计规范

### 6.1 目录与归属

- 通用值对象：`modules/abstractions/abstractions_primitives_shared/values/`（与 `ids/` 并列；L0 契约层）。候选：`Duration`、`FilePath`、`DirectoryPath`、`HttpUrl`、`SemanticVersion`、`Sha256Hex`、`ByteSize`、`Percent`、`Ratio`、`LineNumber`、`LineOffset`、`LineRange`、`MimeType`、`FileExtension`、`ToolName`、`GitBranchName`、`CommitSha`、`TokenCount`。
- 领域专用：`PortNumber` 可放 `abstractions_primitives_http`；`ConfigKey`/`EnvVarName` 放 `abstractions_primitives_configuration`；`SecretString` 放 `abstractions_primitives_security`；`CommandLine` 放 `abstractions_primitives_shell` 或 `guard/security/shell`（按现有 `ShellCommand` 邻接）。
- **禁止跨层复制**：同一语义只允许一个类型；迁移中遇到同名类型先查 `values/`，不要新建同名异义类型（TASK359 的 `WorkflowId` 同名异义教训）。

### 6.2 值对象模板（以 `FilePath` 为例）

> 以下代码与 §4/§5 中的类型片段均为 **API 草案**，省略构造函数、转换器与部分实现细节；落地时按本节的硬性约定补全并加测试。

```csharp
namespace JoinCode.Abstractions.Values;

/// <summary>文件路径 — 跨接口传递的强类型路径；构造时归一化分隔符与尾分隔符，不执行文件系统 IO。</summary>
[JsonConverter(typeof(FilePathJsonConverter))]
public readonly record struct FilePath : IComparable<FilePath> {
    public static FilePath Empty => default;

    private readonly string? _value;

    public string Value => _value ?? string.Empty;
    public bool IsEmpty => _value is null;
    public bool IsAbsolute => _value is not null && Path.IsPathFullyQualified(_value);

    public static FilePath From(string? value) =>
        new(string.IsNullOrWhiteSpace(value) ? null : PathNormalizer.Normalize(value));

    public static FilePath Parse(string value) {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var normalized = PathNormalizer.Normalize(value);
        if (normalized.Length == 0) throw new ArgumentException("路径归一化后为空", nameof(value));
        return new FilePath(normalized);
    }

    public static bool TryParse(string? value, out FilePath result) {
        result = From(value);
        return !result.IsEmpty;
    }

    private FilePath(string? value) => _value = value;

    public int CompareTo(FilePath other) => string.CompareOrdinal(Value, other.Value);
    public override string ToString() => Value;
}
```

硬性约定（与 `ids/` 保持一致）：

1. `readonly record struct`；一个文件一个类型（转换器可同文件，遵循 ids 的既有样式）。
2. 私有字段/私有构造；只通过 `From`（宽松归一化）/`Parse`（严格）进入。
3. `Empty` 与 `default` 等价，`IsEmpty` 明确；null 与空串归一化规则写进 XML 注释。
4. **禁止 `implicit operator string` / `implicit operator T`**；需要原始值时显式 `.Value`。
5. 实现 `IComparable<T>` 仅当原字符串有排序语义；否则不实现，避免误用排序。
6. JSON 转换器保持线上格式（裸字符串/裸数字），并加 `TypedValueJsonContractTests` 风格的契约测试。
7. XML 注释写清「不做什么」（例如路径不做 IO、URL 不做 SSRF、Secret 不做加密）。

### 6.3 JSON/YAML/AOT 边界

- **JSON DTO 保留原始字段**：`UpdateManifest`、`BridgeMessage`、`GitHubApiDtos`、`*Dto` 等线上契约不直接替换类型；内部映射时转换。确需在 DTO 上使用值对象时，必须提供 `JsonConverter` + 两端契约测试（序列化输出与旧格式逐字节一致）。
- **YAML 配置**：`FeatureFlagCatalog` 读取的配置值先保持 `int`/`string`，映射层构造值对象；如给配置模型加值对象，需要 YamlDotNet `TypeConverter` 或自定义解析，且 `Verify-FeatureFlagCatalog.py` 的 key/type 校验同步。
- **AOT**：值对象不得使用反射、动态 JSON；JSON 转换器手写 `Utf8JsonReader/Writer`（ids 模板已是 AOT 安全）；若走 `JsonContext`，确保源码生成器注册。

### 6.4 设计与复杂度约束

- 一个值对象不超过 2 个字段；超过时先问「是不是两个类型/一个 record class」。`SemanticVersion` 这类标准复合值（Major/Minor/Patch/预发布/构建元数据）允许 3-5 个只读字段，但必须保持不可变与完整比较。
- 不把业务规则塞进类型：`HttpUrl` 不做 SSRF 名单、`FilePath` 不做存在性检查、`SecretString` 不做加密。
- 不在热路径每次 `Parse`：入口解析一次，内部传值对象；避免在循环内做 `Path.GetFullPath`/正则。
- 不新增「万能 StringValue」基类/接口：类型必须语义命名；禁止 `ValueObject<T>` 泛型包装（会退化成语义不明的强类型）。
- **`readonly record struct` 的 `default` 会绕过私有构造校验**：`Duration.Zero` 合法，但 `default(FilePath)`/`default(LineNumber)`/`default(PortNumber)` 是非法值。对没有自然空值的类型必须提供 `IsValid`/`IsEmpty` 并在消费入口校验，或改用 `sealed record class`；禁止把 `default` 当合法值传递。

### 6.5 反模式清单

| 反模式 | 后果 | 正确做法 |
|--------|------|----------|
| 给值对象加 `implicit operator string` | 编译期强类型失效，错传重新出现 | 显式 `.Value`/`From` |
| 所有 `string` 都包一层 `XxxString` | 代码噪音、review 负担、性能下降 | 按 §1.2 六条判定 |
| DTO 字段直接换强类型且无转换器 | JSON 线格式破坏、旧客户端/配置不兼容 | DTO 保留原类型，内部映射 |
| 同名异义类型（`ContentHash` 多种算法） | 跨模块误用、比较错误 | 按算法/语义命名 `Sha256Hex`/`Md5Hex` |
| 用 struct 模拟 enum | switch 不穷举、未知值静默 | 闭集用 enum + `[EnumValue]` |
| 在类型构造里做 IO/网络 | 不可测、性能不可控、异常语义混乱 | 类型只做纯校验；IO 在服务层 |

---

## 7. 分批实施计划

### 7.1 批次与退出判据

| 批次 | 内容 | 退出判据 | 状态 |
|------|------|----------|------|
| B0 基础设施 | 新建 `values/` 目录与模板；`FilePath`/`Duration`/`Sha256Hex` 三个样板类型 + JSON 契约测试；`Verify-PrimitiveCatalog.py` 初版与 `primitive-baseline.txt` | 样板类型单测全绿（合法/非法/JSON 往返/相等性）；全仓编译 0 警告 0 错误；门禁脚本可运行 | 待实施 |
| B1 P0 六类 | 时间、路径、URL、命令、版本、哈希；每类一个独立提交/PR，先类型 + 测试，再迁移消费点清单 | 每类：新类型测试通过；列出的消费点全部迁移；受影响域编译 + 跨域契约全量编译；关键命令真机输出与迁移前一致 | 待实施 |
| B2 P1 七类 | 凭据、字节、端口、Git、工具名、行号、MIME；同样逐类独立提交 | 同上；额外做 SecretString 的日志脱敏真机检查与 ToolName 权限白名单回归 | 待实施 |
| B3 P2 六类 | 百分比、Token、配置键、环境变量、状态枚举专项、JSON DTO 专项 | 同上；状态枚举专项按独立任务拆，不与值对象混批 | 待实施 |

> 每批只做一类类别，禁止「同一 PR 改 20 个类别」；每批完成后更新 `primitive-baseline.txt`（只减不增）。

### 7.2 单类迁移顺序（模板）

1. 新类型 + 单元测试（构造拒绝、`From` 归一化、`Parse` 严格、`TryParse` 失败、JSON 往返、比较/相等）。
2. 选 3-5 个代表消费点（高频 + 安全关键）迁移，编译并跑现有测试。
3. 批量迁移其余消费点（按扫描清单），每完成一个域编译一次。
4. 全量编译（跨域契约变更必须 `Build-AllDomains.ps1`）。
5. 真机验收：挑选每个类别对应的真实命令（如 `jcc` 启动、文件读取、更新检查、工具调用），对比迁移前后原样输出。
6. 更新基线/文档，提交（本任务不提交）。

### 7.3 门禁与防回归

- **分析器规则（推荐）**：在 `aot_safety_generator`（或独立 analyzer）新增规则：
  - 新增/修改的 public API 禁止 `string filePath`/`string path`/`string url`/`string version`/`string sha256` 等签名（存量用基线豁免，只减不增）；
  - 禁止 `int timeoutMs`/`int timeoutSeconds` 的新增跨接口参数；
  - 禁止在非 DTO 类型上使用 `string Version`/`string Hash`。
  - 规则编号按现有 `JCC4xxx` 分配表申请，不要硬编码未登记编号。
- **脚本门禁 `Verify-PrimitiveCatalog.py`**：
  1. 校验 `values/*.cs` 是否符合模板（`readonly record struct`、私有构造、`From/Parse/TryParse`、`Value`、`IsEmpty`、XML 注释）；
  2. 校验值对象登记表（YAML）与源码一致，类型名唯一；
  3. 扫描 `primitive-baseline.txt` 中的裸类型声明计数，新增文件/增长即失败（存量只减不增）。
- **禁止清单**：`implicit operator`（值对象）、DTO 无转换器直接换类型、跨层重复类型。
- **CI 接线**：先接 `ci-architecture.yml` 快 job；稳定后接 `pre-commit`（参考 TASK395 的本地钩子前移模式）。

### 7.4 验收证据

- 单元测试：每类至少 8-12 个用例（构造成功/失败、边界、JSON 往返、相等/比较、空值归一化）。
- 真机：路径类用 `jcc` 文件读写工具；时间类用带超时的命令（`sleep`/工具超时）；URL 类用 WebFetch/连接失败场景；版本/哈希用更新器/信任目录真机启动；凭据用日志输出检查脱敏。
- 对比：纯类型重构不改行为，真机输出应与迁移前一致；任何行为变化必须有开关并按 ADR 0241 第二十五条做关闭→开启二值对比。

---

## 8. 风险与开放问题

1. **改动面过大**：路径/时间各涉及上千声明，全面迁移会拖垮 review。缓解：只迁跨边界/安全关键消费点，局部变量和实现细节保留原始类型；先做基线门禁防新增。
2. **JSON/YAML 兼容**：DTO 直接换类型会破坏线上格式。缓解：DTO 保留原类型 + 内部映射；所有转换器加契约测试。
3. **隐式转换复发**：TASK359 已证明「加隐式转换求快」会让强类型失效。缓解：代码评审 + 分析器禁止 `implicit operator`。
4. **同义类型分裂**：`ContentHash`/`Sha256Hex`/`Hash`、`Duration`/`DurationMs`/`TimeSpan` 可能重复。缓解：先建类型登记表（YAML），命名唯一，迁移前查重。
5. **性能**：路径/URL 的 `Parse` 若在热路径重复调用会有开销。缓解：入口解析一次；readonly struct 零分配；性能敏感处用 `TryParse` + 缓存。
6. **过度包装**：状态字符串、JSON 载荷不适合值对象。缓解：§1.3 排除清单 + 类型选型口诀。
7. **`DateTime`/`DateTimeOffset` 统一**：涉及持久化格式，需迁移/兼容旧数据；建议独立专项，不在 P0 混做。
8. **工具名开放集合**：插件可注册任意工具名，`ToolName` 不能做成 enum；格式校验与注册表校验分层。
9. **`PortNumber` 的 0 语义**：自动分配端口与「非法端口」不能用同一个值表达；必须显式 `null`/`Any` 语义。
10. **`SecretString` 不是加密**：只防误日志；配置落盘加密/权限仍由凭据存储治理，不能因有类型就放松。

**开放问题（2026-12-31 按建议默认确认，照此施工）**：

- 路径类型首批只做 `FilePath`/`DirectoryPath`，不同时拆 `AbsolutePath`/`RelativePath`（稳定后再评估）。
- `Duration`：配置 DTO 保留原 `int` 字段，不直接换类型；`Duration` 自身 JsonConverter 用 ISO 8601 `"c"` 字符串（如 `00:01:30`），供内部模型序列化。
- `ToolName` 采用 Ordinal 严格匹配；别名在注册表层解决。
- 状态枚举专项与 JSON DTO 专项各自独立立 TASK，不并入值对象批次。

---

## 9. 四列验收表（本任务）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 原始类型扫描器（`.xxx/analysis/primitive_scan.py`、`suffix_scan.py`） | 本文 §2.2 / 附录 A 的量化数据 | 是 | 是（7035 个 C# 文件扫描完成，输出 JSON 可复现） |
| 候选分档与类型设计（§3-§6） | 后续 B0-B3 实施 | 是（建议稿） | 是（与扫描数据交叉核对；四组分域复核 120 个落点） |
| 分批计划与门禁建议（§7） | 后续任务排期 | 是（建议稿） | 不适用（代码实施不在本任务范围） |
| B0 值对象基建：`values/` 四个值对象 + 契约单测 + 登记表 + `Verify-PrimitiveCatalog.py` + `primitive-baseline.txt` + CI 接线（§10） | 值对象消费点由 B1–B3 迁移；`resources/jcca/primitive_catalog.yaml` 与 `ci-architecture.yml` 已接线 | 是 | 是（契约单测 23/23；全仓 241 工程 0 警告 0 错误；门禁 21 类基线对账通过） |
| B1 时间/时长 第一批：`TransportFallbackConfig` + `PerceptionDaemonOptions` 的超时/间隔 int 字段 → `Duration`（§11） | `McpTransportFallbackChain`、`TransportFallbackTelemetry`、`PerceptionDaemonHost`、`TransportFallbackConfigTests` | 是 | 是（`TransportFallbackConfigTests` 4/4；全仓 241 工程 0 警告 0 错误；基线 时间/时长 1296→1286 已回写） |
| B1 时间/时长 第二批：`LongRunningTaskRegistry` 续期接口 → `Duration`（§11） | `TimeoutRecoveryToolHandlers`、`LongRunningTaskRegistryTests` | 是 | 是（续期相关单测 8/8；`hands_tool_handlers_tests` 0 警告 0 错误；基线 时间/时长 1286→1281 已回写） |
| B1 路径 第一批：`UpdaterOptions` 路径字段 → `FilePath`/`DirectoryPath`、`TaskDirectoryOptions` 任务目录 → `DirectoryPath`（§12） | `UpdateInstaller`、`FileBasedTaskService`、`FileBasedTaskServiceTests` | 是 | 是（`FileBasedTaskService` 相关 15/15；全仓 241 工程 0 警告 0 错误；基线 路径 3450→3445 已回写） |
| B1 URL/端点 第一批：新增 `HttpUrl`/`EndpointUrl`；`HubTransportConfig.Endpoint`、`SseTransportConfig.EventsEndpoint`/`MessagesEndpoint` → `HttpUrl`（§13） | `HubQueryService`、`HubProviderNode`、`SseAgentTransport` | 是 | 是（契约单测 31/31；全仓 241 工程 0 警告 0 错误；基线 URL/端点 1000→997 已回写） |
| B1 哈希 第一批：策略信任链 `LoadedCliToolPolicy`/`CliToolPolicyTrustCatalog`/`CliToolPolicyResourceReader`/`CliAuthorizationBroker` 的 SHA-256 字符串 → `Sha256Hex`（§14） | `CliToolPolicyTrustTests`、`CliBaseToolAuthorization`（间接）、`CliAuthorizationBroker` 授权与 grant 兑换 | 是 | 是（策略信任与 broker 相关单测 33/33；`Verify-PrimitiveCatalog.py` 通过；基线 哈希/摘要 150→146、文件数 80→78 已回写） |
| B1 命令 第一批（蜂群 w1）：新增 `CommandLine` 值对象 + 解析桥，6 个消费点迁移（§15） | `SystemActuatorLaunchTarget`、`SystemActuatorCommandContextState`、`PowerShellDeletionGuard`、`ShellSandboxPolicy`、`SystemActuatorBase`、`SessionToolMap` | 是 | 是（`TypedValueJsonContractTests` 36/36；shell 域 554/554；`SessionToolMapTests` 26/26；基线 命令/可执行 901→888 已回写） |
| B1 路径 第二批（蜂群 w2）：`SettingsEditValidator`/`BridgeCoreParams`/`PluginFileWatcher`/`MetadataStore`/`ExternalPluginHost` → `FilePath`/`DirectoryPath`（§12） | 5 个消费点及 bridge、downloader、plugin 相关测试同步 | 是 | 是（`Abs.Core.Tests` 2241/2241、`Bridge.Tests` 639/639、`Downloader.Tests` 115/115、`Guard.Config.Tests` 1572/1572；基线 路径 3445→3429 已回写） |
| B1 URL/端点 第二批（蜂群 w3）：`WebFetchEntity`/`HttpHook`/`AgentHubServer.Catalog` 边界 `TryParse` 降级（§13） | `ToolExecutionEntityCloneTests`、Guard.Hooks、Hub、McpToolDispatch 测试同步 | 是 | 是（`Guard.Hooks.Tests` 713/713、`McpToolDispatch.Tests` 572/572、`Hub.Tests` 66/66；基线 URL/端点 997→993 已回写） |
| B1 时间/时长 第三批（蜂群 w4）：权限判定分类器超时与 `ToolTimeoutPolicy.AbsoluteTimeout` → `Duration`（§11） | `AutoClassifierMiddleware`、`AutoModeClassifier`、`LlmAutoModeClassifier`、`AbsoluteTimeoutMiddleware` 及测试 | 是 | 是（`hands_shell_tests` 554/554；权限判定分类/映射 60 通过；基线 时间/时长 1281→1275 已回写） |
| B1 版本 第一批（蜂群 w1）：新增 `SemanticVersion` 并迁桥接协商器内部比较（§16） | `BridgeConnectionNegotiator` 内部版本集合/比较、契约单测 | 是 | 是（`TypedValueJsonContractTests` 版本契约 5 条；`Abs.Core.Tests`、`Host.Tests` 通过；`版本` 基线不变） |
| B1 哈希 第二批（蜂群 w2）：新增 `ArgvHash` 并迁防御链确认码与 Shell 流水线上下文（§14） | `ArgvHashNode`、`BashDefenseContext`、`BashDefense`、`BashDefenseService`、`DeletionConfirmNode`、`ShellPipelineContext`、`ShellToolHandlers` | 是 | 是（`Guard.Hooks.Tests` 713/713、`Hands.Shell.Tests` 554/554、`Abs.Core.Tests` 2269/2269；基线 哈希/摘要 146→137 已回写） |
| B1 路径 第三批（蜂群 w3）：`AgentWorktreeSession` 路径字段 → `DirectoryPath`（§12） | 18 个生产消费方、8 个测试文件、持久化线格式边界转换 | 是 | 是（`Agents.Tests` 856/856、`Scheduling.Tests` 287/287、`Composition.Tests` 1836/1836、`Host.Tests` 1598/1598；基线 路径 3429→3427 已回写） |
| B2 首批（蜂群 w4）：新增 `ByteSize`/`PortNumber` 并迁下载/内存截断及感知守护/更新服务端口（§17） | `DownloadOptions`、`DownloadSession`、`MemoryTruncator`、`PerceptionDaemonOptions`、`PerceptionDaemonHttpServer`、`UpdateServer` 等 | 是 | 是（`Downloader.Tests` 115/115、`Vault.Memdir.Tests` 514/514、`Abs.Core.Tests` 2269/2269；基线 大小/容量 824→820、端口 57→56 已回写） |
| B2 Git 第二批（蜂群 w2）：新增 `GitBranchName`/`CommitSha` 并迁 worktree 会话、实体、自举模型、合并队列及 17 个消费方（§18） | `AgentWorktreeSession`、`WorktreeEntity`、`BootstrapWorktreeModels`、`MergeQueueModels`、`AgentWorktreeService`、`AgentWorktreeManager`、worktree/swarm 中间件与命令处理器 | 是 | 是（`TypedValueJsonContractTests` 104/104、`Abs.Core.Tests` 2314/2314、`Infra.Utils` 603/603、`Composition.Tests` 1836/1836、`Scheduling.Tests` 287/287；基线 分支/提交 144→138、哈希/摘要 137→135 已回写） |
| B2 行号 第二批（蜂群 w3）：新增 `LineNumber`/`LineOffset`/`LineRange` 并迁 `SnipLogic`/`FileEditLogic` 与工具边界（§19） | `FileToolHandlers.Snip`/`Edit`、`SnipLogic`、`FileEditLogic`、`ILspService` 口径注释与测试同步 | 是 | 是（`TypedValueJsonContractTests` 104/104、`Hands.ToolHandlers` 865/865、LSP 68/68；基线无变化） |
| B2 MIME 第二批（蜂群 w4）：新增 `MimeType`/`FileExtension` 并迁二进制存储、MIME 映射、图片缩放、Notebook 元数据（§20） | `IMcpOutputStorage`、`IBinaryContentStorage`、`MimeExtensionCatalog`、`ImageResizer`、`LanguageInfo`、`NotebookService` 等 | 是 | 是（`TypedValueJsonContractTests` 104/104、`Hands.Shell` 554/554、`Hands.Api` 427（1 跳过）、`Mcp` 456/456、`Vision` 142/142；基线 MIME 60→51、扩展名 32→24，总计 12913） |

> 盘点阶段不改生产代码；B0 已在本任务内落地（见 §10），B1 起按类分批迁移（见 §11），其余按 §7 实施。

---

## 10. B0 落地（值对象基建）

| 交付 | 位置 | 说明 |
|---|---|---|
| 值对象目录 | `modules/abstractions/abstractions_primitives_shared/values/` | 命名空间 `JoinCode.Abstractions.Values`；与 `ids/` 同工程、同 JSON 约定 |
| 样板值对象 | `values/FilePath.cs`、`values/DirectoryPath.cs`、`values/Duration.cs`、`values/Sha256Hex.cs` | `readonly record struct` + 私有构造 + `Empty`/`Zero` + `Value`/`IsEmpty`/`IsZero` + 静态工厂 + 同文件 `*JsonConverter`；无 `implicit` |
| JSON 契约单测 | `test/unit/abs.core.tests/values/TypedValueJsonContractTests.cs` | 23 条：构造/边界/JSON 往返/相等比较/null 归一化/非法格式抛 `JsonException` |
| 值对象登记表 | `resources/jcca/primitive_catalog.yaml` | 值对象唯一登记处；与 `values/*.cs` 双向对账、类型名唯一 |
| 门禁脚本 | `non_deliverables_tools/scripts/Verify-PrimitiveCatalog.py` | 模板校验 + 登记表对账 + 原始类型存量基线只减不增；已接 `ci-architecture.yml` 静态契约组 |
| 存量基线 | `non_deliverables_tools/baselines/primitive-baseline.txt` | 21 类 / 13008 处（随迁移批次递减；`--write-baseline` 更新） |

**落地决策**
- `PathNormalizer` 从 `abstractions_primitives_utils/src/core/path/` 下沉到 `abstractions_primitives_shared/shared/PathNormalizer.cs`（命名空间不变 `JoinCode.Abstractions.Utils`，原文件归档 `.xxx/PathNormalizer.cs.20261231.del`）。依赖方向固定为 utils→shared，`FilePath`/`DirectoryPath` 复用同一实现。
- `Duration` 不走 `From/Parse/TryParse` 字符串模板，只提供显式单位工厂（`FromMilliseconds`/`FromSeconds`/`FromMinutes`/`FromTimeSpan`）；JSON 线上格式为 ISO 8601 常量 `"c"` 字符串。
- `FilePath`/`DirectoryPath` 的 JSON 反序列化走 `From` 宽松归一化；`Sha256Hex` 走 `TryParse` 严格校验（非法格式抛 `JsonException`，合法输入归一化为小写）。
- `FilePath`/`DirectoryPath`/`Sha256Hex` 的 `null` 反序列化为空值（`Empty`/空摘要）；`Duration` 的 `null` 反序列化为 `Zero`。

**退出判据核对**：契约单测 23/23 通过；全仓 `Build-AllDomains.ps1` 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py`、`Verify-JccaRegulation.py` 通过。

---

## 11. B1 落地：时间/时长

**第一批（2 个配置模型消费点）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs` | `ConnectTimeoutMs`/`HealthCheckTimeoutMs`/`ChainTimeoutMs`/`CircuitBreakerCoolDownMs` 四个 `int` → `Duration`（属性名去 `Ms` 后缀：`ConnectTimeout`/`HealthCheckTimeout`/`ChainTimeout`/`CircuitBreakerCoolDown`） | `McpTransportFallbackChain` 改用 `.Value`/`.TotalMilliseconds`；`TransportFallbackTelemetry` 输出保持 ms；`TransportFallbackConfigTests` 改断言 `Duration` |
| `modules/services/perception_daemon/PerceptionDaemonOptions.cs` | `TickMs`/`IdleTimeoutMs`/`DefaultIntervalMs`/`MinIntervalMs`/`MaxIntervalMs`/`DefaultTtlMs`/`MinTtlMs`/`MaxTtlMs` 八个 `int` → `Duration`（去 `Ms` 后缀：`Tick`/`IdleTimeout`/`DefaultInterval`/`MinInterval`/`MaxInterval`/`DefaultTtl`/`MinTtl`/`MaxTtl`） | `PerceptionDaemonHost` 的 tick 延迟、空闲退出判定与区间/ TTL 夹取改用 `.Value`/`.TotalMilliseconds`；CLI 参数名（`--tick-ms` 等）与 `FeatureFlagCatalog` 键保持不变 |

**基线**：`时间/时长` 1296 → 1286（-10；文件数 615 → 613），其余 20 类不变，总声明 13018 → 13008。

**第二批（1 个内部服务接口 + 1 个工具处理器边界）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `modules/cognition/hands_core/tool_handlers/system_tools/utils/LongRunningTaskRegistry.cs` | `StartTaskAsync(..., int timeoutMinutes, ...)` → `Duration timeout`；`ContinueTaskAsync(..., int additionalMinutes, ...)` → `Duration additional`；内部 `ExecuteAttemptAsync`/`HandleTimeout`/`LongRunningTask.TimeoutMinutes` → `Duration Timeout`；毫秒数改 `(int)timeout.TotalMilliseconds`，超时文案/日志改 `timeout.Value.TotalMinutes` | 调用方仅 `TimeoutRecoveryToolHandlers` 与 `LongRunningTaskRegistryTests`；`SystemActuator.ExecuteAsync` 的 `int? timeoutMs` 属底层执行器边界，保持原样 |
| `modules/cognition/hands_core/tool_handlers/system_tools/handlers/TimeoutRecoveryToolHandlers.cs` | MCP 工具参数 `timeout_minutes`/`additional_minutes` 仍为 `int?`（对外协议 DTO），边界处 `Duration.FromMinutes(...)` 后传入注册表 | 工具签名、JSON 参数名与默认值不变 |

**基线**：`时间/时长` 1286 → 1281（-5；文件数 613 不变），总声明 12996 → 12991。

**第三批（蜂群并行：权限判定超时 + 工具超时策略）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `AutoClassifierMiddleware.cs` / `AutoModeClassifier.cs` / `LlmAutoModeClassifier.cs` | `ClassificationRequest.JudgeTimeout` → `Duration`；映射层 `Duration.FromMilliseconds(context.Config.LlmJudgeTimeoutMs)`；分类器默认值、上下限与 `ResolveTimeout` 改 `Duration` | 权限判定单次超时内部请求与分类器全链路；`PermissionConfig.LlmJudgeTimeoutMs` 保持 int 由边界转换 |
| `ToolTimeoutPolicy.cs` / `AbsoluteTimeoutMiddleware.cs` | `ToolTimeoutPolicy.AbsoluteTimeoutSeconds` → `AbsoluteTimeout (Duration?)`（另有 `AbsoluteThreeMinutes` 预设）；中间件改用 `Duration` | 读取绝对超时的中间件与对应测试同步；`ShellExecutionConfig.AbsoluteTimeoutSeconds`、`ShellPipelineContext.OverrideTimeout` 及中间件私有秒数 helper 仍为 int（与配置/上下文耦合） |

**基线**：`时间/时长` 1281 → 1275（-6；文件数 613 → 611）；合并后总声明 12950 处（四路并行合入后回写）。

**同类剩余落点（后续批次逐点判定）**：`BridgeConfig`、`CacheAndToolExecutionSettings`、`SshSessionConfig`、`BridgeApiOptions` 均为 YAML/JSON 线格式 DTO 且下游链路深（bridge 编排器/监控/执行多组测试、settings.json 绑定、SSH 直消费、`BridgeJsonContext` 序列化），按「配置 DTO 保留 int、映射层转 `Duration`」保留 int 待后续整批推进；`PermissionConfig.LlmJudgeTimeoutMs` 仅在内部边界转 `Duration`。

**退出判据核对**：`hands_shell_tests` 全量 554/554 通过；`Guard.Security` 判定分类/映射相关 60 通过；`TypedValueJsonContractTests` 36/36；合并后全仓 `Build-AllDomains.ps1` 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过（基线已回写）。

---

## 12. B1 落地：路径

**第一批（2 个消费点）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `modules/apps/updater/UpdaterOptions.cs` | `ZipPath` → `FilePath`、`TargetDirectory` → `DirectoryPath`、`LogPath`（原 `string?`）→ `FilePath`（空路径 = 默认 `.update/update.log`）；`TryParse` 入口用 `FilePath.From`/`DirectoryPath.From` 包装 | `UpdateInstaller.RunAsync` 改用 `.Value`/`.IsEmpty` 取用；CLI 参数格式与行为不变 |
| `modules/storage/scheduling/storage/TaskDirectoryOptions.cs` | `TaskDirectoryPath` → `DirectoryPath`；`GetTaskFilePath` 返回 `FilePath`；`TaskDirectoryOptionsBuilder` 内部字段与各目录预设改 `DirectoryPath.From`，`WithTaskDirectoryPath(string)` 签名不变 | `FileBasedTaskService` 目录 IO 与任务文件路径改用 `.Value`；`FileBasedTaskServiceTests` 构造改 `DirectoryPath.From("tasks")` |

**基线**：`路径` 3450 → 3445（-5；文件数 1049 → 1048），其余 20 类不变，总声明 13008 → 13003。

**第二批（蜂群并行：5 个路径消费点）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `SettingsEditValidator.cs`（+ `FormatValidatorNode.cs`） | 入参 `string filePath` → `FilePath` | `SettingsEditValidatorTests` 两处同步 |
| `BridgeCoreParams.cs` | `Dir` → `DirectoryPath` | 7 个 V1/V2 bridge 中间件/回调同步；`BridgeEnvironmentRegistration.Dir` 线格式保留 string |
| `PluginFileWatcher.cs` | `PluginsDirectory` → `DirectoryPath` | 仅内部引用；`LoadPluginFromYaml(yamlPath)` 入参仍为 string |
| `MetadataStore.cs` | 元数据路径 `string` → `FilePath` | `DownloadSession.cs`、`MetadataStoreTests`、`RangeDownloaderTests`、`DownloadSessionStateTransitionTests` 同步；`IDownloader.StartDownload` 接口入参保留 string 由宿主包装 |
| `ExternalPluginHost.cs` | `ExePath` → `FilePath` | `PluginManager.cs` 及对应 `GlobalUsings.cs` 同步；`IPluginManager` 加载入口保留 string |

**基线**：`路径` 3445 → 3429（-16；文件数 1048 → 1041）。

**同类剩余落点**：`AgentWorktreeSession`、`IGitCommandRunner`、`SystemActuatorCommandContextState.WorkingDirectory` 未动；`IPluginManager.LoadExternalPluginAsync/LoadExternalCmd`、`PluginHotReloader`、`BridgePointerService.WriteAsync/ReadAsync/ClearAsync(dir)`、`IDownloader.StartDownload` 与 `DownloadSession._filePath`、`PluginFileWatcher.LoadPluginFromYaml(yamlPath)` 等跨域接口/DTO 入参仍为 string（宿主内部已包装）。

**退出判据核对**：`Abs.Core.Tests` 2241/2241、`Infra.Services.Tests` 445/445、`Bridge.Tests` 639/639、`Downloader.Tests` 115/115、`Guard.Config.Tests` 1572/1572、Composition 插件过滤 33/33 通过（插件 E2E 的 5 个 SkipException 为基线既有环境性跳过）；合并后全仓 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过。

**第三批（蜂群并行：AgentWorktreeSession 路径字段）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `modules/abstractions/abstractions_models/.../AgentWorktreeSession.cs` | `OriginalCwd`/`WorktreePath`/`GitRootPath` → `DirectoryPath`（`BranchName`/`BaseCommitSha` 属其他类别未动） | 18 个生产消费方（`AgentWorktreeManager`、`AgentWorktreeService`、Worktree 保存/恢复/生成中间件、`ForkSpawnMiddleware`、Swarm/Handoff/ToolHandlers/Bridge/Command 等）与 8 个测试文件适配；持久化线格式仍为 string（保存/恢复边界转换） |

**基线**：`路径` 3429 → 3427（-2；文件数 1041 不变）。

**同类剩余落点**：`IGitCommandRunner` 未迁移——位于跨域抽象层、42 文件引用、8 个手写 fake + 多处 Moq 绑定 `string? workingDirectory`，且内部直传 `ProcessOptions.WorkingDirectory`(string)，建议后续单批连同 fake 与 `ProcessOptions` 一起收口；`WorktreeCreateContext`/`SubAgentOptions.WorktreePath`、`SystemActuatorCommandContextState.WorkingDirectory` 未动。

**退出判据核对**：`Agents.Tests` 856/856、`Scheduling.Tests` 287/287、`Composition.Tests` 1836/1836、`Host.Tests` 1598/1598、`Abs.Core.Tests` 2246/2246 通过；合并后全仓 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过。

---

## 13. B1 落地：URL/端点

**新增类型**（`values/`，`primitive_catalog.yaml` kind=url）

| 类型 | 语义 | 校验与形态 |
|---|---|---|
| `HttpUrl` | HTTP(S) 绝对地址 | 仅 `http`/`https`、绝对地址、主机非空；`Parse`/`TryParse`/`From(Uri)`；`Empty`/`IsEmpty`/`Scheme`；`ToString()` 返回输入原文（去首尾空白）；JSON 裸字符串，非法格式抛 `JsonException` |
| `EndpointUrl` | 连接端点（含 WebSocket） | 同 `HttpUrl`，协议白名单 `http`/`https`/`ws`/`wss`；与 `HttpUrl` 不互通 |

共用校验 `UrlValueRules` 落 `HttpUrl.cs`（internal，不单独成文件，避免被值对象模板扫描当成值对象）。

**第一批（2 个消费点）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `modules/llm/core/adapters/chat/services/HubQueryService.cs` `HubTransportConfig.Endpoint` | `string` → `HttpUrl`（默认 `HttpUrl.Parse("http://localhost:3457")`） | `CreateHubHttpClient` 直接取 `.Value`（去掉 `new Uri(...)`）；日志/异常文案沿用 `ToString()`；`HubProviderNode` 用 `HttpUrl.TryParse(DefaultEndpoint)` 优先、失败回退默认地址 |
| `modules/async_primitives/transport_impl/sse/SseAgentTransport.cs` `SseTransportConfig.EventsEndpoint`/`MessagesEndpoint` | `required string` → `required HttpUrl` | `HttpRequestMessage` 构造取 `.Value`；`AuthToken` 仍为 string（归凭据类） |

**基线**：`URL/端点` 1000 → 997（-3；文件数 321 → 319），其余 20 类不变，总声明 13003 → 13000；两个新增值对象文件自身不贡献原始类型声明。

**第二批（蜂群并行：3 个 URL/端点消费点与降级策略）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `WebFetchEntity.cs` | `string? Url` → `HttpUrl`（非法/缺失/非 http(s) 输入归一化为 `HttpUrl.Empty`） | 工具入参仍收 `string?`，避免实体构造抛异常；`ToolExecutionEntityCloneTests` 新增非法 URL 用例 |
| `HttpHook.cs` | `required string Url` → `required HttpUrl` | 种子配置反序列化非法 URL 抛 `JsonException`，沿用既有加载路径 try/catch 记 `LastLoadError` 并告警跳过；`HttpHookExecutor.cs` 与 Guard.Hooks 测试同步（新增合法回环/非法跳过两条用例） |
| `AgentHubServer.Catalog.cs` | `FetchModelsForProviderAsync(endpoint, ...)` 边界 `HttpUrl.TryParse` | 非法地址 `LogWarning` 跳过拉取、连通性探测视为不可达；`protocol`/`apiKey` 属其他类别未动 |

**基线**：`URL/端点` 997 → 993（-4；文件数 319 → 316）。

**同类剩余落点**：`ProviderEntry.Endpoint` 共享注册表模型仍为 string（约 40+ 处耦合），`AgentHubServer.Requests.cs` 聊天转发路径仍读裸 `entry.Endpoint`；配置 DTO（`HubConfigDefaultDto.Endpoint`、`OAuthOptions`、`McpOAuthOptions`、`UpdateSourceConfig.ManifestUrl`、`ProfileSettings.Endpoint`）按 §4.3 保留 string，映射层转换未在本批；`SseAgentTransport.AuthToken` 归凭据类。

**退出判据核对**：`Guard.Hooks.Tests` 713/713（含 2 新增）、`McpToolDispatch.Tests` 572/572、`Hub.Tests` 66/66、`Infra.Utils.Tests` 新用例通过（`DebugLogBufferTest` 为既有 flaky，重跑 40/40 通过）；合并后全仓 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过。

---

## 14. B1 落地：哈希

**类型**：复用既有 `Sha256Hex`（`values/Sha256Hex.cs`，64 位小写 hex 归一化；`Parse`/`TryParse`/`FromBytes`）。

**第一批（1 条完整链路，4 个生产文件 + 1 个测试文件）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/LoadedCliToolPolicy.cs` | `string Sha256Hex` → `Sha256Hex Sha256Hex` | 记录构造与所有读取 `.Sha256Hex` 的调用方 |
| `.../policy/CliToolPolicyResourceReader.cs` | `Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()` → `Sha256Hex.FromBytes(bytes)` | 内嵌策略字节直接哈希 |
| `.../policy/CliToolPolicyTrustCatalog.cs` | `TrustEntry(string Hash, ...)` → `Sha256Hex Hash`；`Verify(string policyId, string sha256Hex, ...)` → `Sha256Hex`；`Parse` 删手写 `Length != 64 || All(Uri.IsHexDigit)` 改用 `Sha256Hex.TryParse` | 哈希比较改为值相等（两侧均经归一化，不再需要 `OrdinalIgnoreCase`） |
| `.../policy/CliAuthorizationBroker.cs` | `Evaluation.PolicySha256Hex`、`GrantRecord.PolicySha256Hex` → `Sha256Hex?`；兑换复核用 `{ } expectedPolicyHash` 解构，常量时间比较沿用 `FixedTimeEquals(expected.Value, actual.Value)` | grant 兑换时策略哈希复核语义不变 |

**测试**：`abstractions_primitives_tools_tests/CliToolPolicyTrustTests.cs` 的 `HashEmbeddedPolicy` 返回 `Sha256Hex`（`FromBytes`），伪造哈希改为 `Sha256Hex.Parse(new string('0', 64))`；`CliBaseToolAuthorizationTests` 经 `LoadWithHashFromExecutable` 间接覆盖。两工程 `GlobalUsings.cs` 增加 `global using JoinCode.Abstractions.Values;`。

**基线**：`哈希/摘要` 150 → 146（-4；文件数 80 → 78），总声明 13000 → 12996。

**同类剩余落点（后续批次逐点判定）**：`UpdateManifest.cs` 的 `Sha256`/`BundleSha256`、`ChunkInfo.cs`/`SyncFileEntry.cs` 的 `ContentHash`（均为持久化/JSON DTO，按 §8 保留 string 由映射层转，归 JSON DTO 专项）；`ArgvHashNode` 的 6 位截断 hash 与 `BashDefenseContext`/`BashDefense` 的 `providedHash` 另行新建 `ArgvHash`（6 hex），不复用 `Sha256Hex`。

**退出判据核对**：策略信任与授权 broker 相关单测 33/33 通过；`abstractions_primitives_tools_tests` 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过（模板 6 个、登记表一致、基线 21 类 12996 处对账通过）；提交走 pre-commit 全套门禁通过。

**第二批（蜂群并行：`ArgvHash` 六位确认码）**

**新增类型**（`values/ArgvHash.cs`，`primitive_catalog.yaml` kind=hash）

| 项 | 说明 |
|---|---|
| `ArgvHash` | 6 位 hex（`HashChars = 6`），解析时去空白与前导 `#`、归一化小写；`Parse`/`TryParse`/`FromSha256Digest`/`FromBytes`/`CompareTo` + 同文件 JSON 转换器；不复用 `Sha256Hex` |

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `ArgvHashNode` / `BashDefenseContext` / `BashDefense` / `BashDefenseService` / `DeletionConfirmNode` | 确认码与 `providedHash`/`ArgvHash` 改用 `ArgvHash`，删除散落的 `TrimStart('#')`、大小写比较与长度/hex 校验 | `DeletionConfirmNodeTests`、`BashDefenseTests` 同步 |
| `ShellPipelineContext` / `ShellToolHandlers` | 上下文 `ArgvHash` 强类型；MCP 参数 `argv_hash` 保留 string，边界 `TryParse` 映射，非法归一化为 `Empty` | `ShellClassificationOutputMiddlewareTests` 同步 |

**基线**：`哈希/摘要` 146 → 137（-9；文件数 78 → 73）。

**同类剩余落点**：`DurationConfirmGuard` 的取消码（`!` 前缀）语义不同，未并入；`UpdateManifest`/`ChunkInfo`/`SyncFileEntry` 等 JSON DTO 保留 string 待专项。

**退出判据核对**：`TypedValueJsonContractTests` 59/59（合并后总数）；`Guard.Hooks.Tests` 713/713、`Hands.Shell.Tests` 554/554；合并后全仓 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过。

---

## 15. B1 落地：命令

**新增类型**（`values/CommandLine.cs`，`primitive_catalog.yaml` kind=command）

| 项 | 说明 |
|---|---|
| `CommandLine` | `readonly record struct`：`Empty`/`IsEmpty`/`Value`/`From`/`Parse`/`TryParse`/`CompareTo`，`MaxChars = 65536`，裸字符串 `CommandLineJsonConverter`（非法 token/超长抛 `JsonException`），无隐式转换，JSON 往返保持原命令文本 |
| 解析桥 | `modules/abstractions/guard/security/shell/core/ShellCommandLineExtensions.cs` 提供 `ToShellCommand()` 复用 `ShellCommand.Parse`（shared 不反向引用 Guard，扩展方法落 Guard 侧） |

**第一批（蜂群并行：6 个消费点）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `SystemActuatorLaunchTarget.cs` | `Command` → `CommandLine` | `SystemActuatorBase` 入口 `CommandLine.From` 包装后传入启动目标；`SystemActuatorCommandContext` / `SystemActuatorConfig.Command` 同步 |
| `SystemActuatorCommandContextState.cs` | `Command` → `CommandLine`（`WorkingDirectory` 仍归路径类未动） | 上下文状态构造与中间件读取同步 |
| `PowerShellDeletionGuard.cs` | `Validate(string command, ...)` / `FindScriptPath` → `CommandLine` | `PowerShellDeletionGuardTests` 同步 |
| `ShellSandboxPolicy.cs` | `Resolve/ResolveDisableSandbox/BuildBlockedResult` 入参与 `ShellSandboxDecision.Command` → `CommandLine` | `ShellSandboxPolicyTest` 同步 |
| `SystemActuatorBase.cs` | `FindExecutable` 等入口包装 `CommandLine` | 衔接 `ISystemActuator` 公共契约的现有 string 边界 |
| `SessionToolMap.cs` | `BuildToolName`/`KillByCommand` 入参 → `CommandLine` | `SessionToolMapTests` 26/26 同步；`ShellExecutionMiddleware`、`ShellBackgroundMiddleware`、`AbsoluteTimeoutMiddleware`、`PowerShellToolHandlers` 同步 |

**测试与登记**：`TypedValueJsonContractTests` 新增 5 条 `CommandLine` 契约单测（总数 36/36）；`resources/jcca/primitive_catalog.yaml` 登记 `CommandLine`（值对象模板 7 个通过）。

**基线**：`命令/可执行` 901 → 888（-13；文件数 346 → 343）。

**同类剩余落点**：`ISystemActuator` 公共契约（`ExecuteAsync`/`BuildExecCommandAsync`/`GetSpawnArgs`/`GetEnvironmentOverridesAsync`/`StartWithBackgroundSupportAsync`）、`ISystemActuatorCommandContext.Command`、`ToolLifecycleInfo.Command` 仍为 string（跨域接口 + composition 多个消费点），本批在入口/出口用 `CommandLine.From`/`.Value` 衔接。

**退出判据核对**：`TypedValueJsonContractTests` 36/36；`PowerShellDeletionGuardTests + ShellSandboxPolicyTest` 32/32；`SessionToolMapTests` 26/26；Shell 中间件/超时相关 30/30；Composition 后台状态相关 32/32；`Build-AllDomains.ps1` 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过（值对象模板 7 个，基线已回写）。

---

## 16. B1 落地：版本

**新增类型**（`values/SemanticVersion.cs`，`primitive_catalog.yaml` kind=version）

| 项 | 说明 |
|---|---|
| `SemanticVersion` | `readonly record struct`：`Empty`/`IsEmpty`/`Value`/`Major`/`Minor`/`Patch`/`PreRelease`/`BuildMetadata`；`Parse`/`TryParse` 支持 `1`、`1.2`、`1.2.3`、`1.2.3-beta.1`、`1.2.3+build.5` 并归一化 `1→1.0.0`、`1.2→1.2.0`；`IComparable` 按 SemVer 段比较（数字段数值比较、预发布 `<` 正式版、构建元数据不参与比较/相等）；同文件 JSON 转换器（裸字符串，非法抛 `JsonException`） |

**第一批（蜂群并行：桥接协议版本内部比较）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `modules/apps/cli/pipe/bridge/BridgeConnectionNegotiator.cs` | 内部 `FrozenSet<SemanticVersion>` 与比较改用 `SemanticVersion`，删除手写 `VersionComparerComparer` 的字符串回退 | 公共入参/出参 `protocolVersion`/`AgreedVersion` 保持 string；`cli/GlobalUsings.cs` 同步；核实该协商器当前为无调用方死代码（仍在 `cli.yaml` 装配） |

**基线**：`版本` 195 → 195（无变化；新增值对象文件不贡献原始类型声明）。

**同类剩余落点**：`UpdateManifest`、`BridgeMessage`、`BridgeServerMessage` 为 JSON 线格式 DTO 保留 string；`BaseToolManifest`（YAML 配置模型）、`SkillDefinition`（无比较消费）保留 string；未另建 `ProtocolVersion`，协议版本复用 `SemanticVersion`。

**退出判据核对**：`TypedValueJsonContractTests` 版本契约 5 条通过；`Abs.Core.Tests`、`Host.Tests` 通过；合并后全仓 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过（值对象模板 11 个）。

---

## 17. B2 落地：ByteSize / PortNumber（首批）

**新增类型**（`values/ByteSize.cs` kind=size、`values/PortNumber.cs` kind=port）

| 类型 | 语义 | 校验与形态 |
|---|---|---|
| `ByteSize` | 字节大小（long 底层） | 非负；`FromBytes/FromKilobytes/FromMegabytes`、`Value`/`IsEmpty`/`IsZero`/`CompareTo`/格式化 `ToString()`；JSON 裸数字，负值抛 `JsonException` |
| `PortNumber` | TCP/UDP 端口 | 1–65535（`MinValue`/`MaxValue`）；自动分配用 `PortNumber?` = null 表达；JSON 裸数字，0/越界抛 `JsonException` |

**第一批（蜂群并行）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `DownloadOptions.cs` / `DownloadSession.cs` / `GitHubApiClient.LogStreams.cs` / `MemoryTruncator.cs` | 下载与内存截断字节阈值 → `ByteSize` | `AdaptiveDirectDownloadTests`、`ChunkPlannerTests`、`MemoryTruncatorTests` 及 `GlobalUsings` 同步 |
| `PerceptionDaemonOptions.cs` / `PerceptionDaemonHttpServer.cs` / `Program.cs` / `UpdateServer.cs` | 端口字段与自动分配端口 → `PortNumber`（`port: 0` 改为省略端口参数表达 `PortNumber?` = null） | `UpdateFlowE2ETests` 5 处同步；`update/GlobalUsings.cs` 同步 |

**基线**：`大小/容量` 824 → 820（-4；文件数 414 → 413）、`端口` 57 → 56（-1；文件数 33 → 32）；合并后总声明 12933。

**同类剩余落点**：`FileOperationConfig`（带 `[Range]` 的 YAML/JSON 绑定 DTO）、`PithosOptions`、`PerceptionDaemonOptions.MaxContentBytes`、`SandboxConfig` 代理端口（JSON DTO 断言 int）、`AgentHubServer`/`BridgeServer` 端口、`SshSessionConfig.Port` 保留原类型待后续批次；`DownloadOptions.ExpectedContentLength/MetadataFlushInterval` 类型已迁但原代码即无内部读取。

**退出判据核对**：`TypedValueJsonContractTests` 59/59（合并后总数）；`Downloader.Tests` 115/115、`Vault.Memdir.Tests` 514/514、`Hands.Api.Tests` 427 通过/1 跳过；合并后全仓 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过（值对象模板 11 个）。

---

## 18. B2 落地：Git 分支/提交

**新增类型**（`values/GitBranchName.cs`、`values/CommitSha.cs`，`primitive_catalog.yaml` kind=git）

| 类型 | 语义 | 校验与形态 |
|---|---|---|
| `GitBranchName` | Git 分支名 | 校验 `git check-ref-format` 保守子集：禁止空白/控制字符、`~^:?*[\`、`..`、`//`、`@{`、首尾 `/` 或 `.`、等于 `@`、以 `.lock` 结尾；长度上限 255，保留原大小写；`Empty`/`IsEmpty`/`IsValid`/`Value`/`From`/`Parse`/`TryParse`/`CompareTo` + 同文件 JSON 转换器 |
| `CommitSha` | 提交 SHA | 7–64 位 hex，归一化小写；`MinLength=7`/`MaxLength=64`，`IsShort` 区分 7–39 位短 SHA；`Empty`/`IsEmpty`/`IsValid`/`Value`/`Length`/`From`/`Parse`/`TryParse`/`CompareTo` + 同文件 JSON 转换器；与 `GitBranchName` 不可互转，无隐式转换 |

**第一批（蜂群并行：worktree 与合并队列链路）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `AgentWorktreeSession` | `BranchName` → `GitBranchName`，`BaseCommitSha` → `CommitSha?` | 17 个工作树/合并队列消费方通过 `.Value`/`?.Value` 在 string 边界衔接：`AgentWorktreeManager`、`AgentWorktreeService`、`ForkSpawnMiddleware`、`WorktreeSpawnMiddleware`、`SwarmService.Dispatch`、`WorktreeSessionSaveMiddleware`、`WorktreeRecoveryMiddleware`、`AgentToolHandlers.Create`、`AgentHandoffMiddleware`、`InProcessTeammateTaskExecutor`、`WorktreeCommand`、`WorktreeToolHandlers`；8 个测试文件同步 |
| `WorktreeEntity` / `BootstrapWorktreeModels` | `BranchName` → `GitBranchName`，`CommitHash` → `CommitSha?` | 持久化线格式仍为 string，读取/写入边界转换；`BootstrapWorktree.BaseRef` 可能是分支名或 SHA，保留 string |
| `MergeQueueModels` / `MergeQueueService` | `WorktreeBranch` → `GitBranchName`，`MergedBranch` → `GitBranchName?`，`MergeResult.Ok(GitBranchName, ...)` | `MergeQueueServiceTests` 同步，合并执行/校验边界取 `.Value` |

**登记与测试**：`resources/jcca/primitive_catalog.yaml` 登记两个值对象（值对象模板 18 个通过）；`TypedValueJsonContractTests` 新增 13 条 Git 契约单测（合并后总数 104/104）；`const-classification-ledger.json` 登记 `GitBranchName.MaxLength`、`CommitSha.MinLength`、`CommitSha.MaxLength`。

**基线**：`分支/提交` 144 → 138（-6；文件数 74 → 71）、`哈希/摘要` 137 → 135（-2；文件数 73 → 71）。

**同类剩余落点**：`AgentCompletedEventArgs.WorktreeBranch`、`AgentTaskNotification.WorktreeBranch`（跨进程事件/注入 LLM 的 XML 通知边界，与既有 `WorktreePath` 先例一致保留 string）；`SubAgentOptions`/`AgentToolContext`/DryRun 状态/Swarm 记录/`SourceCodeModels` 等承载与展示层；`OriginalBranch`；Git 进程命令参数；`BootstrapWorktree.BaseRef`。

**退出判据核对**：`TypedValueJsonContractTests` 104/104；`Abs.Core.Tests` 2314/2314、`Infra.Utils` 相关 603/603（MergeQueue 7/7）、`Agents` 相关用例、`Composition.Tests` 1836/1836、`Scheduling.Tests` 287/287 通过；合并后全仓 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过（值对象模板 18 个、21 类 12913 处）。

---

## 19. B2 落地：行号/偏移/范围

**新增类型**（`values/LineNumber.cs`、`values/LineOffset.cs`、`values/LineRange.cs`，`primitive_catalog.yaml` kind=line）

| 类型 | 语义 | 校验与形态 |
|---|---|---|
| `LineNumber` | 1-based 行号 | `MinValue=1`；`Empty`/`IsEmpty`/`IsValid`/`Value`/`From`/`Parse`/`TryParse`/`CompareTo`，显式 `ToOffset()` 换算 0-based；JSON 裸整数，非法值抛 `JsonException` |
| `LineOffset` | 0-based 行偏移 | `MinValue=0`；`Empty`/`IsEmpty`/`IsValid`/`Value`/`From`/`Parse`/`TryParse`/`CompareTo`，显式 `ToLineNumber()` 换算 1-based；JSON 裸整数，负值抛 `JsonException` |
| `LineRange` | 1-based 闭区间行范围 | `Start`/`End`/`Count`/`Value`/`IsValid`；`FromNumbers(LineNumber, LineNumber)` 与 `FromOffsets(LineOffset, LineOffset)`，要求 `Start <= End`；`ToString()` 为 `"3-7"` 形式；JSON 裸数组 `[start,end]`；无隐式 int 转换 |

**第一批（蜂群并行：文件编辑与截断逻辑）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `SnipLogic.cs` | `SnipLinesAsync`/`SnipOffsetAsync` 行偏移参数 → `LineOffset`；移除内部负值归零兜底，非法值由边界入口拒绝 | `FileToolHandlers.Snip.cs` 在 MCP 参数边界做 int→`LineOffset` 换算；`SnipLogicTests` 同步 |
| `FileEditLogic.cs` | `DeleteLinesAsync` 行号 → `LineNumber`；`InsertLinesAfterAsync` 插入锚点 → `LineOffset` | `FileToolHandlers.Edit.cs` 在工具边界换算；`FileEditLogicTests` 同步 |
| `ILspService.cs` | 保留 `int line`/`int character` 边界，补充 XML 注释明确 0-based 口径与保留 int 的原因 | 成对 LSP 坐标留待 `LspPosition` 批次集中处理 |

**测试与登记**：`TypedValueJsonContractTests` 新增 `LineNumber`/`LineOffset`/`LineRange` 契约单测（覆盖 0/负数、`Start > End`、往返、相等与换算，合并后总数 104/104）；`const-classification-ledger.json` 登记 `LineNumber.MinValue`、`LineOffset.MinValue`。

**基线**：无变化（三类型内部无原始类型字段声明新增）。

**同类剩余落点**：LSP 成对坐标 `ILspService`/`ILspClient`/`LspToolHandlers` 的 `line + character`（待后续 `LspPosition` 批次）；按行范围编辑契约 `IFileOperationService.EditByLineRangeAsync`/`LineRangeEditRequest`/`FileLineEditResult`；诊断条目坐标、代码索引/分块模型行号、本地 CLI 节点与 Patch 解析行号。

**退出判据核对**：`TypedValueJsonContractTests` 104/104；`Abs.Core.Tests` 2314/2314、`Hands.ToolHandlers` 865/865、LSP 相关 68/68；合并后全仓 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过。

---

## 20. B2 落地：MIME / 文件扩展名

**新增类型**（`values/MimeType.cs`、`values/FileExtension.cs`，`primitive_catalog.yaml` kind=mime）

| 类型 | 语义 | 校验与形态 |
|---|---|---|
| `MimeType` | MIME 类型 | 归一化小写、剥离 `;charset` 等参数、校验 `type/subtype`；`Empty`/`IsEmpty`/`Value`/`TopLevel`/`Subtype`/`From`/`Parse`/`TryParse`/`FromExtension(FileExtension)`/`TryGetExtension`/`CompareTo` + 同文件 JSON 转换器；映射辅助为纯内存，不做 IO |
| `FileExtension` | 文件扩展名 | 不含点、归一化小写；`Empty`/`IsEmpty`/`Value`/`From`/`Parse`/`TryParse`/`TryGetMimeType`/`ToDotPrefixed`/`CompareTo` + 同文件 JSON 转换器；无隐式转换；`ToDotPrefixed()` 供文件名拼接 |

**第一批（蜂群并行：二进制存储、图片缩放、Notebook 元数据）**

| 消费点 | 迁移 | 影响面 |
|---|---|---|
| `IMcpOutputStorage`/`IBinaryContentStorage`/`BinaryPersistResult`/`McpOutputStorage`/`BinaryContentStorage`/`WebContentProcessingMiddleware` | `PersistBinaryContent`、二进制持久化模型与 MIME/扩展名字段 → `MimeType?`/`FileExtension?` | `BinaryContentTests` 与相关 GlobalUsings 同步 |
| `MimeExtensionCatalog` / `MimeTypeExtensionMapper` | 新增 `GetExtension(MimeType)`/按 `FileExtension`/MIME 强类型重载与目录映射 | 保持既有 string 重载供线协议边界使用 |
| `IImageResizeService`/`ImageResizer`/`ImageResizeService`/`FileSpecialFormatReader`/`McpClientToolHandlers` | 图片缩放与二进制读取扩展名/MIME 参数 → `MimeType`/`FileExtension` | 相关 Vision/Mcp/Hands.ToolHandlers 测试同步 |
| `LanguageInfo` / `NotebookService` | `MimeType`、`FileExtension` 字段 → `MimeType?`、`FileExtension?`；`LanguageInfo.file_extension` 使用 `DottedFileExtensionJsonConverter` 保留写回 `.py` 前导点格式并兼容读取带点/不带点值 | `NotebookServiceTests` 新增保存/加载兼容用例，避免 nbformat 线格式变化 |

**测试与登记**：`TypedValueJsonContractTests` 新增 12 条 MIME/扩展名契约单测（合并后总数 104/104）；值对象模板 18 个通过、登记表一致；`FileExtension` 映射表与 `MimeType` 映射表集中提供查询辅助。

**基线**：`MIME/内容类型` 60 → 51（-9；文件数 34 → 28）、`扩展名` 32 → 24（-8；文件数 24 → 19）；合并后总声明 12933 → 12913。

**同类剩余落点**：`ToolContent.MimeType` 及 MCP 协议 DTO（`ResourceModels`/`CallToolModels`/`IResourceHandler`）；Shell、跨桥、感知、LLM 出入参中的 MIME/扩展名字段（线协议边界保留 string，handler 内换算）；`McpBinaryHelper` 与折叠分类上下文；HTTP 头场景继续使用既有 `HttpContentType` 枚举。

**退出判据核对**：`TypedValueJsonContractTests` 104/104；`Abs.Core.Tests` 2314/2314、`Hands.Shell.Tests` 554/554、`Hands.Api.Tests` 427（1 跳过）、`Hands.ToolHandlers` 866/866、`Mcp.Tests` 456/456、`Vision.Tests` 142/142 通过；合并后全仓 241 工程 0 警告 0 错误；`Verify-PrimitiveCatalog.py` 通过（值对象模板 18 个、21 类 12913 处）。

---

## 21. 实施进度清单

> 勾选 = 已落地并验证；未勾选 = 尚未落地。逐批施工时同步本清单。

### 21.1 基建与门禁

- [x] `values/` 值对象目录与模板（`readonly record struct` + 私有构造 + 静态工厂 + 同文件 `*JsonConverter` + 无 `implicit`）
- [x] 基础值对象：`FilePath`、`DirectoryPath`、`Duration`、`Sha256Hex`
- [x] URL 值对象：`HttpUrl`、`EndpointUrl`
- [x] 命令值对象：`CommandLine`
- [x] 版本值对象：`SemanticVersion`
- [x] 哈希补充：`ArgvHash`（6 位确认码）
- [x] B2 首批值对象：`ByteSize`、`PortNumber`
- [x] B2 第二批值对象：`GitBranchName`、`CommitSha`、`LineNumber`、`LineOffset`、`LineRange`、`MimeType`、`FileExtension`
- [x] `PathNormalizer` 下沉到 `abstractions_primitives_shared`（消除 utils→shared 依赖环）
- [x] JSON 契约单测 `TypedValueJsonContractTests`（104/104）
- [x] 登记表 `resources/jcca/primitive_catalog.yaml`（20 个值对象，与 `values/*.cs` 双向对账）
- [x] 原始类型基线 `primitive-baseline.txt` 与门禁 `Verify-PrimitiveCatalog.py`（模板 + 登记表 + 基线只减不增），已接 `ci-architecture.yml` 与 `docs/reference/gates.md`
- [x] 每批全仓 `Build-AllDomains.ps1` 0 警告 0 错误 + 基线回写 + 本文落地记录

### 21.2 B1 P0 六类

- [x] 时间/时长：`Duration` 类型
- [ ] 时间/时长：消费点全量迁移（已迁 5/9：`TransportFallbackConfig`、`PerceptionDaemonOptions`、`LongRunningTaskRegistry`、`PermissionConfig` 内部边界、`AbsoluteTimeoutMiddleware` 超时策略；TASK408 补齐 `SystemActuatorExecControl`/`SystemActuatorConfig` 内部超时 `Duration?`（公共 `int? timeout` 边界一次转换）；未迁 4：`BridgeConfig`、`CacheAndToolExecutionSettings`、`SshSessionConfig`、`BridgeApiOptions`，均因配置/JSON DTO 保留 int 待整批映射层推进）
- [x] 路径：`FilePath` / `DirectoryPath` 类型
- [x] 路径：消费点全量迁移（已迁 8/10：`UpdaterOptions`、`TaskDirectoryOptions`、`SettingsEditValidator`、`BridgeCoreParams`、`ExternalPluginHost`、`PluginFileWatcher`、`MetadataStore`、`AgentWorktreeSession`；TASK408 补齐剩余 2 个命名点：`IGitCommandRunner` 四方法 `DirectoryPath?`、`SystemActuatorConfig`/`SystemActuatorLaunchTarget` 的 `WorkingDirectory` → `DirectoryPath`；`ProcessOptions.WorkingDirectory`、`ISystemActuator`/Shell 公共 `string? workingDirectory` 与 `SystemActuatorRegistry` 登记表 DTO 保持边界 string）
- [x] URL/端点：`HttpUrl` / `EndpointUrl` 类型
- [ ] URL/端点：消费点全量迁移（已迁 5/9：`HubTransportConfig.Endpoint`、`SseTransportConfig` 两端点、`WebFetchEntity`、`HttpHook`、`AgentHubServer.Catalog`；未迁 4 个配置 DTO：`HubConfigDefaultDto`、`OAuthOptions`、`McpOAuthOptions`、`UpdateSourceConfig`；`SseAgentTransport.AuthToken` 归凭据类）
- [x] 命令：`CommandLine` 类型已建
- [x] 命令：首批消费点 6/6（`SystemActuatorLaunchTarget`、`SystemActuatorCommandContextState`、`PowerShellDeletionGuard`、`ShellSandboxPolicy`、`SystemActuatorBase`、`SessionToolMap`）；`ISystemActuator` 公共契约跨域入口/出口仍以 `CommandLine.From`/`.Value` 衔接
- [x] 版本：`SemanticVersion` 类型已建（协议版本复用，未另建 `ProtocolVersion`）
- [ ] 版本：消费点 1/9（已迁 `BridgeConnectionNegotiator` 内部比较；`UpdateManifest`/`BridgeMessage`/`BridgeServerMessage` 等 JSON DTO 与 `SkillDefinition`/`BaseToolManifest` 保留 string 待专项；TASK408 复核剩余落点均为协议/清单 DTO 或对外 `System.Version` 公共契约，无内部高价值消费点）
- [x] 哈希：`Sha256Hex` 类型已建
- [x] 哈希：`ArgvHash` 类型已建
- [ ] 哈希：消费点（`Sha256Hex` 已迁策略信任链 4 文件；`ArgvHash` 已迁 `ArgvHashNode`/`BashDefenseContext`/`BashDefense`/`BashDefenseService`/`DeletionConfirmNode`/`ShellPipelineContext`；未迁 `UpdateManifest`、`ChunkInfo`、`SyncFileEntry` 等 JSON DTO 落点及 `DurationConfirmGuard` 取消码）

### 21.3 B2 P1 七类

- [x] 凭据 `SecretString`（TASK405 已完成首批与核心消费点；协议/配置 DTO 边界保留 string）
- [x] 字节大小 `ByteSize`（首批消费点已迁；TASK408 补齐 `FileOperationConfig` 四字段与 `PithosOptions` 两字段、校验器/消费点，并新增配置绑定 `TypeConverter`；剩余均为 JSON/更新清单/独立开关边界）
- [x] 端口 `PortNumber`（首批消费点已迁；TASK408 补齐 `SandboxConfig`/`SandboxWrapRequest` 代理端口、`AgentHubServer`/`BridgeServer` 监听端口与 `UpdateServer` 内部 `_port`；`SandboxNetworkSettings` JSON DTO 保持 `int?`）
- [x] Git `GitBranchName` / `CommitSha`（worktree 会话、实体、自举模型与合并队列已迁；事件参数/通知/展示层等跨进程边界保留 string）
- [x] 工具名 `ToolName`（TASK406 已完成注册表/权限/路由/核心消费点；MCP/插件/协议 DTO 边界保留 string）
- [x] 行号/范围 `LineNumber` / `LineOffset` / `LineRange`（Snip/文件编辑逻辑与工具边界已迁；LSP 成对坐标、按行范围编辑契约、诊断/索引/Patch 行号留待后续；TASK408 复核 `LineRange` 为冻结无生产消费点项，剩余均为协议边界）
- [x] MIME/扩展名 `MimeType` / `FileExtension`（二进制存储、MIME 映射、图片缩放、Notebook 元数据已迁；MCP 协议 DTO 与跨域出入参保留 string；TASK408 复核剩余 `ToolContent.MimeType` 等均为协议/JSON DTO 边界）

### 21.4 B3 P2 六类

> 收尾复核（2027-01-01）：以下 B3 项默认暂缓，不再为清零基线而造新类型；仅当出现重复校验/重复转换、真实量纲混用或键名断链 bug 时按需单独立项。

- [ ] 百分比/比率 `Percent` / `Ratio` / `Confidence`（暂缓，按真实量纲风险点按需收口）
- [ ] Token 计数 `TokenCount`（暂缓）
- [ ] 配置键 `ConfigKey`（暂缓）
- [ ] 环境变量名 `EnvVarName`（暂缓）
- [ ] 状态枚举专项（暂缓，按实际重复解析/魔法串问题再立项）
- [ ] JSON DTO 专项（暂缓，协议/持久化边界保留 string 属合理设计）

### 21.5 验收与发布

> 收尾结论（2027-01-01）：B2 P1 已由 TASK405/406 补齐；TASK408 补齐 §21.2/§21.3 剩余高价值内部消费点（Git/SystemActuator 路径、SystemActuator 内部 Duration、FileOperationConfig/PithosOptions ByteSize、Sandbox/AgentHub/Bridge/Update 端口），并记录 SemanticVersion/Line/MimeType 的边界保留取舍；B3 及两个专项复核仍暂缓，未迁消费点只保留在协议/DTO 边界或按真实重复/bug 风险按需收口，不阻塞收尾。

- [x] 每批全仓编译 0 警告 0 错误
- [x] 原始类型存量基线随批次回写（13018 → 12823 → 12795）
- [ ] 每类代表命令真机验收（按需）
- [ ] 分析器规则（JCC4xxx：禁止新增 string path/url/version/hash 跨接口参数与 int timeoutMs）（暂缓）
- [ ] `Verify-PrimitiveCatalog.py` 前移到 pre-commit（暂缓）
- [x] B2 P1 已完成（TASK405/406），B3 P2 复核暂缓，本任务收尾

---

## 附录 A：扫描数据明细

### A.1 语义分类（`primitive_scan_v2.json`）

| 类别 | 字段 | 参数 | 文件 |
|------|-----:|-----:|-----:|
| 路径 | 995 | 2464 | 1053 |
| 时间/时长 | 769 | 527 | 615 |
| 状态/阶段 | 742 | 489 | 572 |
| 工具名 | 375 | 662 | 407 |
| URL/端点 | 636 | 372 | 325 |
| 命令/可执行 | 164 | 737 | 346 |
| 大小/容量 | 454 | 369 | 413 |
| 模型/供应商 | 270 | 452 | 229 |
| JSON/载荷 | 107 | 440 | 249 |
| 凭据 | 285 | 243 | 230 |
| 比例/权重 | 313 | 127 | 225 |
| 模式 | 50 | 161 | 104 |
| 版本 | 150 | 45 | 116 |
| 哈希/摘要 | 58 | 92 | 80 |
| Git 分支/提交 | 64 | 80 | 74 |
| Token/预算计数 | 57 | 49 | 63 |
| 环境变量 | 55 | 27 | 49 |
| MIME/内容类型 | 15 | 45 | 34 |
| 端口 | 23 | 34 | 33 |
| 扩展名 | 12 | 20 | 24 |

全仓：`string` 字段 9959、`string` 参数 16442；类型使用量 `string` 26401、`int` 7138、`bool` 4359、`long` 899、`TimeSpan` 701、`double` 427、`DateTime` 427、`byte[]` 382、`DateTimeOffset` 311、`decimal` 151、`float` 70、`Uri` 21。

### A.2 后缀统计（`suffix_scan.json`）

| 模式 | 声明数 | 文件数 | 典型样例 |
|------|-------:|-------:|----------|
| `*Ms`（int/long/double） | 657 | 298 | `RetryDelayMs`、`nowMs` |
| `*Seconds` | 122 | 68 | `ExecutionTimeoutSeconds`、`TimeoutSeconds` |
| `*Minutes` | 20 | 12 | `ExpirationMinutes`、`ToolCacheExpirationMinutes` |
| `*Bytes/*Size/*Length` | 468 | 250 | `CompressionThresholdBytes`、`SizeBytes` |
| `*Percent/*Ratio/*Rate` | 83 | 61 | `CompressionRatio`、`JitterPercent` |
| `string *Path/*Dir/*Folder/*Root` | 2710 | 927 | `filePath`、`workingDirectory` |
| `string *Url/*Uri/*Endpoint/*Host` | 444 | 202 | `PrUrl`、`EnvironmentHost` |
| `string *Version` | 67 | 42 | `ServiceVersion`、`FrameworkVersion` |
| `string *Hash/*Sha/*Digest` | 94 | 57 | `ContentHash`、`BaseCommitSha` |
| `string *Branch/*Commit/*Revision` | 50 | 33 | `WorktreeBranch` |
| `int/long *Line/*Column/*Character` | 144 | 51 | `startLine`、`endLine` |
| `int/long *Port` | 41 | 25 | `HttpProxyPort`、`SocksProxyPort` |

> 后缀统计为声明处正则计数（含局部变量），用于交叉验证；语义分类见 A.1。

---

## 附录 B：典型落点清单（按类别，行号以扫描时为准）

### B.1 时间/时长

| 文件:行 | 现状 | 建议 |
|---------|------|------|
| `modules/abstractions/primitives/core_transport/BridgeConfig.cs:56,65,68,133` | `JwtExpirationSeconds`/`ApiTimeoutSeconds`/`SessionTimeoutMinutes`/`SessionTimeoutMs` 同文件混单位 | `Duration` |
| `modules/abstractions/abstractions_configuration/settings/CacheAndToolExecutionSettings.cs:10,35,45,178,188` | `ExpirationMinutes`/`ExecutionTimeoutSeconds`/`ToolCacheExpirationMinutes`/`TimeoutSeconds`/`RetryDelayMs` | `Duration` |
| `modules/services/perception_daemon/PerceptionDaemonOptions.cs:15-42` | 8+ 个 `*Ms` 裸 int | `Duration` |
| `modules/abstractions/abstractions_primitives_models/src/models_io/ssh/SshSessionConfig.cs:8,27,30,36,39` | 端口与毫秒同 int | `PortNumber` + `Duration` |
| `modules/services/bridge/client/BridgeApiOptions.cs:14,17,37` | `DefaultTimeoutSeconds` 与 `DefaultOAuthRetryTimeoutMs` 并存 | `Duration` |
| `modules/async_primitives/transport_impl/shared/TransportFallbackConfig.cs:8,11,14,29` | `ConnectTimeoutMs/HealthCheckTimeoutMs/ChainTimeoutMs/CircuitBreakerCoolDownMs` | `Duration` |
| `modules/guard/guard_permission/core/PermissionConfig.cs:28` | `int LlmJudgeTimeoutMs=2500`（注释要求 100-3000） | `Duration` + 范围校验 |
| `modules/cognition/hands_shell/shell/handlers/middleware/AbsoluteTimeoutMiddleware.cs:138,158` | `int seconds` 与执行层 `TimeoutMs` 手写 `*1000` | `Duration` |
| `modules/cognition/hands_core/tool_handlers/system_tools/utils/LongRunningTaskRegistry.cs:35-42` | `int timeoutMinutes` + `*60*1000` | `Duration` |

### B.2 路径

| 文件:行 | 现状 | 建议 |
|---------|------|------|
| `modules/abstractions/abstractions_configuration/settings/SettingsEditValidator.cs:13,36,58` | 连续 `string filePath` | `FilePath` |
| `modules/services/bridge/core/context/BridgeCoreParams.cs:10` | `required string Dir` | `DirectoryPath` |
| `modules/abstractions/abstractions_models/models_agent/agent/agent_core/AgentWorktreeSession.cs:16,21,31` | `OriginalCwd`/`WorktreePath`/`GitRootPath` | `FilePath`/`DirectoryPath` |
| `modules/apps/updater/UpdaterOptions.cs:9,15,24` | `ZipPath`/`TargetDirectory` | `FilePath`/`DirectoryPath` |
| `modules/abstractions/abstractions_interfaces/interfaces/process/IGitCommandRunner.cs:68,84,98,109` | 4 个重载 `string? workingDirectory` | `DirectoryPath?` |
| `modules/cognition/hands_shell/system_actuator/abstractions/SystemActuatorCommandContextState.cs:45` | `required string WorkingDirectory` | `DirectoryPath` |
| `modules/plugins/plugins_infrastructure/plugins/ExternalPluginHost.cs:21` | `string ExePath` | `FilePath` |
| `modules/plugins/plugins_infrastructure/services/PluginFileWatcher.cs:40` | `string PluginsDirectory` | `DirectoryPath` |
| `modules/storage/downloader/metadata/MetadataStore.cs:18` | `filePath + ".meta.json"` 手拼 | `FilePath` + `SidecarPath` |
| `modules/storage/scheduling/storage/TaskDirectoryOptions.cs:11,33` | `TaskDirectoryPath` 当 KV 键前缀 | `DirectoryPath` + `ConfigKey` |

### B.3 URL/端点

| 文件:行 | 现状 | 建议 |
|---------|------|------|
| `modules/abstractions/abstractions_entity/core_entity/tool_execution/WebFetchEntity.cs:9` | `string Url` | `HttpUrl` |
| `modules/abstractions/abstractions_primitives_pipeline/src/hooks/core/HttpHook.cs:12` | `required string Url` | `HttpUrl` |
| `modules/abstractions/abstractions_configuration/llm/HubConfigDefaultDto.cs:38` | `string Endpoint` | `HttpUrl`（内部） |
| `modules/llm/core/adapters/chat/services/HubQueryService.cs:220` | `string Endpoint = "http://localhost:3457"` | `HttpUrl` |
| `modules/guard/guard_oauth/OAuthOptions.cs:26,31,36,41` | 4 个 URL 裸串 | `HttpUrl` |
| `modules/mcp/mcp/auth/o_auth/McpOAuthOptions.cs:26,46` | `TokenUrl`/`TokenStoragePath` | `HttpUrl`/`FilePath` |
| `modules/guard/guard_configuration/core/mapping/UpdateSourceConfig.cs:20` | `string? ManifestUrl` | `HttpUrl` |
| `modules/services/hub/server/AgentHubServer.Catalog.cs:95-96` | `endpoint`/`protocol`/`apiKey` 相邻 string | `HttpUrl` + 枚举 + `SecretString` |
| `modules/async_primitives/transport_impl/sse/SseAgentTransport.cs:8,11,14` | `EventsEndpoint`/`MessagesEndpoint`/`AuthToken` | `HttpUrl` + `SecretString` |

### B.4 命令/可执行

| 文件:行 | 现状 | 建议 |
|---------|------|------|
| `modules/cognition/hands_shell/system_actuator/abstractions/SystemActuatorLaunchTarget.cs:5` | `string Command` | `CommandLine` |
| `modules/cognition/hands_shell/system_actuator/abstractions/SystemActuatorCommandContextState.cs:44` | `required string Command` | `CommandLine` |
| `modules/cognition/hands_shell/shell/handlers/defense/PowerShellDeletionGuard.cs:24` | `Validate(string command, string shellPath)` | `CommandLine` + `FilePath` |
| `modules/cognition/hands_shell/shell/handlers/middleware/ShellSandboxPolicy.cs:33-39` | `Resolve(string command, ...)` | `CommandLine` |
| `modules/cognition/hands_shell/system_actuator/abstractions/SystemActuatorBase.cs:332` | `string? FindExecutable(string executable, ...)` | `FilePath?` |
| `modules/cognition/hands_shell/system_actuator/abstractions/SessionToolMap.cs:265` | `BuildToolName` 截断拼接 | `ToolName` + 显式生成方法 |

### B.5 版本/哈希

| 文件:行 | 现状 | 建议 |
|---------|------|------|
| `modules/apps/cli/pipe/bridge/BridgeConnectionNegotiator.cs:17-31,71-86` | `FrozenSet<string>` + 手写 `VersionComparerComparer` | `SemanticVersion`/`ProtocolVersion` |
| `modules/abstractions/abstractions_primitives_shared/shared/UpdateManifest.cs:12,35,47,72,84` | `LatestVersion`/`Version`/`Sha256`/`MinUpgradeFrom`/`BundleSha256` | `SemanticVersion`/`Sha256Hex`（内部） |
| `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/policy/CliToolPolicyTrustCatalog.cs:11,25,74-75` | `TrustEntry(string Hash)` + 手写 64 hex 校验 | `Sha256Hex` |
| `modules/abstractions/transport_contracts/bridge/messages/BridgeMessage.cs:373,386` | `string Version` | `SemanticVersion`（内部） |
| `modules/abstractions/abstractions_primitives_tools/src/cli_nodes/BaseToolManifest.cs:9` | `string Version = "1"` | `SemanticVersion` |
| `modules/abstractions/abstractions_models/models/models_code/skill/SkillDefinition.cs:17` | `string Version = "1.0"` | `SemanticVersion` |
| `modules/perception/code_index/chunk/ChunkInfo.cs:24` | `string ContentHash` | `Sha256Hex` |
| `modules/storage/vault/memdir/sync/core/SyncFileEntry.cs:10` | `string ContentHash` | `Sha256Hex` |
| `modules/guard/guard_hooks/execution/interception/defense/ArgvHashNode.cs:28,42` | `string ComputeArgvHash(...)` | `ArgvHash`（6 hex） |

### B.6 凭据/字节/端口

| 文件:行 | 现状 | 建议 |
|---------|------|------|
| `modules/guard/guard_oauth/TokenStorage.cs:40-44` | `AccessToken`/`RefreshToken`/`TokenType` | `SecretString` + `TokenType` 枚举 |
| `modules/guard/guard_configuration/core/vendors/VendorProfile.cs:123` | `string ApiKey` | `SecretString` |
| `modules/abstractions/primitives/core_transport/BridgeConfig.cs:53,59,62` | `JwtSecretKey`/`EncryptionKeyBase64`/`ApiKey` | `SecretString` |
| `modules/abstractions/abstractions_primitives_models/src/models_io/ssh/SshSessionConfig.cs:15,18,21` | `PrivateKey`/`Passphrase`/`Password` | `SecretString` |
| `modules/abstractions/abstractions_primitives_configuration/src/execution/FileOperationConfig.cs:14,28,34,40` | `long MaxReadSize` + `int MaxWriteSize` 等同文件 | `ByteSize` |
| `modules/storage/downloader/abstractions/DownloadOptions.cs:18,25,33,44,47` | 5 个 `long` 字节字段 | `ByteSize` |
| `modules/persistence/pithosdb/PithosOptions.cs:68,100` | `MemTableSizeThreshold`/`BlockCacheSizeBytes` | `ByteSize` |
| `modules/storage/vault/memdir/memdir2/operations/core/MemoryTruncator.cs:39` | `int MaxBytes` | `ByteSize` |
| `modules/abstractions/abstractions_configuration/workflow/SandboxConfig.cs:100,103` | `HttpProxyPort`/`SocksProxyPort` | `PortNumber` |
| `modules/services/hub/server/AgentHubServer.cs:23,26,48,49,58` | `TcpPort`/`Port` + 手拼 URL | `PortNumber` + `HttpUrl` |
| `modules/services/bridge/server/BridgeServer.cs:28,57,75` | `int port` | `PortNumber` |
| `modules/services/update/UpdateServer.cs:16,34` | `int port=0` + 派生 Url | `PortNumber?` + `HttpUrl` |

### B.7 Git/工具名/行号/MIME/比例

| 文件:行 | 现状 | 建议 |
|---------|------|------|
| `modules/abstractions/abstractions_entity/core_entity/user_team/WorktreeEntity.cs:11` | `string BranchName` | `GitBranchName` |
| `modules/abstractions/abstractions_models/models_agent/agent/agent_core/AgentWorktreeSession.cs:26,41` | `BranchName`/`BaseCommitSha` | `GitBranchName`/`CommitSha` |
| `modules/cognition/hands_core/tool_handlers/core/registry/LocalToolRegistry.cs:119,138,235,274` | `string toolName` 字典键/API | `ToolName` |
| `modules/tools/gh/GhDispatcher.cs:4` | `FrozenDictionary<string, MethodInfo>` | `FrozenDictionary<ToolName, MethodInfo>` |
| `modules/cognition/hands_core/tool_handlers/dev_tools/handlers/FileToolHandlers.Snip.cs:8` | `int start_line` 0-based | `LineOffset` |
| `modules/cognition/hands_core/tool_handlers/dev_tools/handlers/FileToolHandlers.Edit.cs:238-239` | `int start_line/end_line` 1-based | `LineNumber`/`LineRange` |
| `modules/abstractions/perception/lsp/ILspService.cs:15,20,25,30` | `int line, int character` | `LspPosition`/`LineNumber` |
| `modules/abstractions/abstractions_models/models/models_tools/ToolContent.cs:25` | `string MimeType` | `MimeType` |
| `modules/cognition/hands_web/web/services/MimeTypeExtensionMapper.cs:13` | MIME↔扩展名互推 | `MimeType`/`FileExtension` |
| `modules/services/bridge_config/PollConfig.cs:37` | `double JitterPercent`（0.1=10%） | `Ratio` |
| `modules/services/bridge/core/runtime/CapacityWake.cs:33,37,72,76` | `ScaleUpThreshold` 80 / `CpuUsagePercent` 0-100 | `Percent` |
| `modules/storage/scheduling/execution/ParallelExecutionEngine.cs:259` | `double CompletionPercentage` 0-100 | `Percent` |
| `modules/storage/vault/memdir/services/MemoryAgeInfo.cs:30,40` | `HealthScore` 0-100 | `Percent` |

---

## 附录 C：复现命令

```bash
# 语义分类统计（输出 JSON）
python .xxx/analysis/primitive_scan.py > .xxx/analysis/primitive_scan_v2.json

# 后缀统计
python .xxx/analysis/suffix_scan.py > .xxx/analysis/suffix_scan.json

# 现有强类型 ID 数量
find modules/abstractions/abstractions_primitives_shared/ids -name '*.cs' | wc -l

# 现有枚举/值对象抽查
rg -n 'record struct|readonly struct' modules/abstractions/abstractions_primitives_shared modules/abstractions/abstractions_primitives_configuration

# 文档门禁（提交前由流程执行；本任务不提交）
python non_deliverables_tools/scripts/Verify-TaskNumbering.py
python non_deliverables_tools/scripts/Verify-DocMetadata.py
```

---

## 附录 D：与 TASK359 的边界

| 项目 | TASK359（进行中） | 本任务（TASK396） |
|------|-------------------|-------------------|
| 范围 | 字符串/数值 ID（`*Id`） | 非 ID 原始类型（路径/时间/URL/版本/哈希等） |
| 类型模板 | `readonly record struct` + JSON 转换器 | 复用同一模板；新增 `values/` 目录 |
| 边界策略 | DTO/JSON 保持裸字符串 | 同左；DTO 保留原始类型，内部映射 |
| 名称型标识 | `modelId`/`toolId`/`analyzerId` 等逐项判定 | 工具名按 `ToolName` 处理；`ModelMarker` 已有，不重复建 `ModelId`；其余名称型标识不纳入本任务 |
| 交付 | 分批迁移 ID | 仅盘点与建议，代码实施另立批次 |

---

## 附录 E：建议的下一步

1. 项目负责人确认 §8 的四个开放问题与 P0 顺序。
2. 先立 B0 基础设施：`values/` 目录、三个样板类型、`Verify-PrimitiveCatalog.py` 初版与基线文件。
3. 按 B1 六类逐类开子任务；每类先做「类型 + 测试 + 3 个代表消费点」，验证节奏后再扩大。
4. 状态枚举与 JSON DTO 各自独立立 TASK，不并入值对象批次。