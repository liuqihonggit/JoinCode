# ADR 0176: guard 配置统一 YAML（阶段化迁移）

> 根因：用户要求「规则在 yml、代码只做解释器」，且不接受「代码与 yml 处理同一件事」。当前已把提示词、D-ToT 节点/文案/词表、section 触发词、guard 命令目录迁到 yml，但 guard 的配置数据仍是 JSON。
> 触发条件：涉及「guard 配置统一 YAML（阶段化迁移）」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted
- 日期：2026-12-02
- 关联：ADR 0133（JSON DTO 转换禁令）、DSG055（提示词/规则 yml 化）、ADR 0175（D-ToT 本体化）

## 背景

用户要求「规则在 yml、代码只做解释器」，且不接受「代码与 yml 处理同一件事」。当前已把提示词、D-ToT 节点/文案/词表、section 触发词、guard 命令目录迁到 yml，但 guard 的**配置数据**仍是 JSON：

| 现状 | 位置 |
|------|------|
| 三层配置合并（User/Pro/Local） | `guard_configuration/core/config_root/ConfigRoot.cs`（格式无关） |
| settings.json 强类型加载/保存 | `ConfigLoader.cs:157-185`（`ConfigJsonContext` + `RelaxedJsonSerializer`） |
| auth.json（DPAPI 加密）读写 | `ConfigLoader.cs:278-370` |
| 配置迁移器 | `configuration/core/loading/migrations/ConfigMigrationRunner.cs`（162 行） |
| 配置写入/变更通知 | `guard/configuration/services/ConfigurationService.cs`（271 行） |

`ConfigRoot` 已按点分路径查询、与格式无关，解析集中在 `ConfigLoader` 与各 `IConfigLayer` 实现，因此**格式替换的爆炸半径可控**，但涉及用户已有配置文件，不能一次性删除 JSON 路径。

## 决策

把 guard 配置的**用户可见格式**统一为 YAML，分四阶段落地，每阶段独立可回滚。
`SettingsJson`（`core/mapping/SettingsJson.cs`，854 行、40+ 顶层字段、大量动态字典）**不重写**：
YAML 先被解析成节点树，再转成 JSON 文本交给现有 source-gen DTO 反序列化——JSON 从此只是内部中间表示，用户不再接触。

1. **P1 YAML→JSON 转换器**：新增 `YamlToJson`（基于 YamlDotNet 的 `YamlStream` 语法树 + `Utf8JsonWriter`，不使用反射反序列化）。标量类型推断（bool/int/decimal/null/字符串），重复键、Tab 缩进、未知语法一律报错并给出行号。
2. **P2 yml 优先 + 一次性迁移**：读取顺序改为 `settings.yml` → 不存在时读旧 `settings.json`，经现有 DTO 校验后**自动转换写出** `settings.yml`，随后只在 yml 上读；旧 json 保留不删。写配置时 DTO→JSON→YAML（`JsonToYaml` 手写缩进输出，禁用反射序列化）。`auth.yml` 同理（DPAPI 密文作为字符串值）。
3. **P3 收敛入口**：所有 `settings.json`/`settings.local.json` 读写点（`ConfigLoader.cs:157-185`、`ConfigurationService.cs`、`ConfigMigrationRunner.cs`）只接受 yml 路径；JSON 解析入口退化为 `YamlToJson` 的内部实现细节，不再出现在配置 API 上。`ConfigJsonContext` 保留为内部 DTO 绑定。
4. **P4 文档与命令**：`jcc config` 系列命令输入/输出改 yml；`docs/` 配置示例更新；`config.yml` 的键/默认值进入 `Sync-CatalogDocs.py` 清单。

## 约束与风险

- **AOT**：不使用 YamlDotNet 的对象反序列化（反射），只用其 `YamlStream` 语法树；JSON 侧继续走 source-gen `ConfigJsonContext`（符合 ADR 0133）。
- **fail-closed**：yml 语法错误、类型不符、未知键必须报错并给出文件:行号，禁止静默回落默认值（避免权限类配置静默失效）。
- **敏感文件**：`auth.yml` 仍先 DPAPI 加密再写入字符串字段；非 Windows 拒绝明文（沿用 `ConfigLoader.cs:332` 的现有约束）。
- **用户数据迁移**：P2 的自动迁移只在目标 yml 不存在时执行；迁移失败保留旧 json 并提示，不删除。
- **并发**：`ConfigurationService` 的原子写（临时文件 + rename）保持，不因格式变化改语义。

## 替代方案

- 保留 `config.json` 不动：不满足「全部 yml 化」诉求。
- JSON/YAML 长期双读：违反项目「不做后向兼容」原则，且两套解析长期漂移。
- 用 YamlDotNet 反射反序列化 DTO：违反 ADR 0133 与 AOT 约束。

## 验收

| 阶段 | 验收项 |
|------|--------|
| P1 | 同一份配置经 `YamlToJson` 后由 `ConfigJsonContext` 反序列化，与直接 json 反序列化的 DTO 深度相等（对照测试）；坏语法/重复键给出文件:行号 |
| P2 | 旧 `settings.json` 存在时可自动迁移并读出同值；迁移失败不写坏文件（临时文件原子替换 + 原文件保留）；DTO→YAML 往返一致 |
| P3 | 配置 API 上不再出现 `.json` 路径；`ConfigLoaderTests`/`ConfigMigrationRunnerTests`/`ConfigRootTests` 全绿 |
| P4 | `jcc config get/set` 在 yml 上往返一致；`Sync-CatalogDocs.py --check` 覆盖 `config.yml` 键清单 |

## 实施顺序（每阶段独立 PR）

1. P1：`YamlToJson` + `JsonToYaml` + 对照/往返测试。
2. P2：`SettingsLoader` 切换到 yml 优先 + 自动迁移 + 迁移测试。
3. P3：收敛 JSON 路径（配置 API 只暴露 yml）+ 迁移器 yml 化。
4. P4：CLI 与文档 + 清单生成。

## 实施记录（2026-12-02）

四阶段一次性落地，核心取舍：格式判定与文本转换放在 `Abstractions.Primitives.Tools`（`ConfigTextFormat` + `YamlJsonBridge`），
读写与一次性迁移放在 `Guard.Configuration`（`ConfigFileFormat`）。独立 CLI 节点 exe 与宿主共用同一份格式判定，避免两套解析。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `ConfigTextFormat`（Tools）：`IsYaml`/`ToJson`/`FromJson`/`LegacyJsonPath` | `ConfigFileFormat`、`LoginCommand`/`LogoutCommand`/`ResetConfigCommand`、`SettingsEditValidator`、`PermissionChecker`、`StartupErrorPrinter`、cli_nodes（web/code/system） | ✅ | ✅ 见下「真机验收」 |
| `ConfigFileFormat`（Guard.Configuration）：yml 优先读写、旧 json 回退、原子写、一次性迁移 | `SettingsLoader`（5 源 + `current/*.yml` + `providers_llm/*/config.yml`/`models.yml` + `providers_search/*/config.yml`）、`ConfigLoader`、`SettingsMapper`、`ProviderDefinitionRegistry`、`ModelListFetcher`、`ConfigMigrationRunner`、`SettingsSourceMigration`、`SettingsJsonModelWriter` | ✅ | ✅ guard_config_tests 1398 通过（含 3 个迁移用例） |
| 路径唯一真相源 `AppDataPaths`：`settings.yml`/`settings.local.yml`/`auth.yml`/`global.yml`/`managed-settings.yml`/`config-migrations.yml` | Engine 初始化模板、Hub watcher、变更通知（`ConfigChangeNotifier` 按去扩展名同名识别 yml/json） | ✅ | ✅ 189 个 NativeTui.Host 测试通过（修复指引展示 yml 路径） |

### 偏差说明

- **P4 的 `jcc config` 命令**：仓库中 `config` 是会话内斜杠命令（`/config`），不存在同名 CLI 子命令；本次按斜杠命令链路完成 yml 化，不新增 CLI 命令。
- **fail-closed 与既有契约**：yml 语法错误在 `YamlJsonBridge` 单测层面 fail-closed 并带 `source:line`；而 `SettingsLoader` 的 5 源合并沿用既有「单个损坏源跳过、其它源可用」契约（`SettingsLoaderTests` 已固化），避免一个损坏源阻断全部启动。迁移写出前会先做 JSON 语法校验，坏文件不会被固化成 yml。
- **`AuthFileName` 旧常量名保留**：仅文件名默认值改为 `auth.yml`，常量名不改以缩小爆炸半径。

### 真机验收

1. `dotnet build modules/apps/cli/JoinCode.csproj -c Debug` 成功；用真实 `~/.jcc/settings.json` 启动 `jcc.exe -p "hi"`，首次读取自动生成 `~/.jcc/settings.yml`（旧 json 保留），内容为合法 YAML（`models: []` 等空容器缩进正确）。
2. `jcc.exe tool call system model_search --query test` 读取迁移后的 `settings.yml` 成功，不再出现 YAML 语法错误。
3. `ConfigFileFormatMigrationTests` 三个真实文件系统用例：旧 json 迁移并保留、写入读回同值、坏 yml 不改写。
4. 回归：guard_config_tests 1398 通过；guard_security_tests、guard_hooks_tests、composition_tests、NativeTui.Host.Tests 全绿；engine/hub/composition/cli_nodes 均编译通过。

### 子文件迁移（后续补齐）

`current/*.json`、`providers_llm/*/config.json`+`models.json`、`providers_search/*/config.json` 无需单独迁移器：
这些子文件都经由 `ConfigFileFormat.ReadAsync(…yml 路径…)` 读取，格式层天然执行「yml 缺失 → 读旧 json → 校验后原子写 yml」，
首次启动合并子文件时即完成迁移，旧 json 保留。`ConfigSubFileMigrationTests` 用真实文件系统覆盖了五类子文件，
断言 yml 生成、旧 json 保留、合并结果（`Current.Theme`/`Vendor`/`Models`/`SearchProviders`）不变。
因此没有引入第二套迁移逻辑，也没有额外启动阶段。

### 危险命令目录 yml 化（2026-12-02）

危险命令表（原 170 个 `[DangerCommand]` 常量）从代码迁到内嵌 yml，代码只做解析/冻结；`DangerCommandDefinitions`、`DangerCommandAttribute`、`danger_command_generator` 源码生成器一并退出（归档到仓库根 `.xxx/`）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/danger_commands.yml`（name/risk/level/description，snake_case 枚举）+ `DangerCommandData`（Guard.DangerClassification，EmbeddedResource `JoinCode.Guard.danger_commands.yml`；fail-closed：重复命令名、未知 risk/level、缺必填字段、空表均抛 `[YAML-PARSE]` 带行列） | `DangerousCommandCatalog.Commands`（唯一入口，Flags/Combinations/派生集合全部由它派生）；`PsModeValidation`/`PsDangerousCmdlets`/`PsSecurityChecker`/`PsAliases`/`PathCaseSensitiveGuard`/`RobocopyMirrorGuard` 的常量引用改为字符串字面量 | ✅ | ✅ 见下 |

真机验收（真实 `jcc.exe`，非 mock）：

1. `jcc mcp_call bash {"command":"echo guard-yml-safe-ok"}` → `guard-yml-safe-ok`，exit 0（Safe 自动通过）。
2. `jcc mcp_call bash {"command":"wipe .xxx/no-such-guard-yml-file"}` → 拒绝：`命令被分类为 Dangerous 级（直接拒绝）— 命令 'wipe': 安全擦除 — 数据不可恢复`（描述文本来自 yml）。
3. `jcc mcp_call bash {"command":"rm -rf .xxx/no-such-guard-yml-dir"}` → 拦截：`命令 'rm': 文件删除 — 不可撤回，建议移动到 .xxx/ 目录; 危险组合: 递归强制删除 — 不可撤回`（描述文本来自 yml）。
4. 回归：Guard.Security.Tests 1346 通过（含新增 8 个 `DangerCommandData` 解析契约用例）；Guard.Hooks.Tests 643 通过；guard 域 `module.slnx` 编译 0 警告 0 错误。

### guard hooks 微词表 yml 化（2026-12-02）

`VpnRouteGuard` 的 VPN 进程名与 `RedirectWhitelistNode` 的标准设备目标从代码迁到 `resources/guard/hook_guards.yml`，加载器 `HookGuardData`（Guard.Hooks，`JoinCode.Guard.hook_guards.yml`，清单为空即失败）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/hook_guards.yml` + `HookGuardData`（`vpn_process_names` / `safe_redirect_targets`） | `VpnRouteGuard.DetectVpn`、`RedirectWhitelistNode.IsSafeDeviceTarget` | ✅ | ✅ 见下 |

真机验收（真实 `jcc.exe`）：

1. `jcc mcp_call bash {"command":"echo hook-yml-ok > /dev/null"}` → exit 0（`/dev/null` 命中 yml 白名单）。
2. `jcc mcp_call bash {"command":"echo hook-yml-blocked > ../no-such-dir-guard/out.txt"}` → 拦截：`重定向目标 '../no-such-dir-guard/out.txt' 不在白名单内 — 只允许工作区路径或 /dev/null`。
3. 回归：Guard.Hooks.Tests 646 通过（含新增 3 个 `HookGuardData` 数据完整性用例）。

### 危险规则表 yml 化（2026-12-02）

`DangerousCommandCatalog.Flags.cs` 里的参数 / 组合 / 字符串模式 / 危险路径 / 风险等级映射从硬编码迁到 `resources/guard/danger_rules.yml`，加载器 `DangerRuleData`（Guard.DangerClassification，`JoinCode.Guard.danger_rules.yml`）。`Flags.cs` 只保留「从 yml 冻结 + 把 `applies_to: destructive` 展开成删除/写类命令作用域」的解释逻辑。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/danger_rules.yml`（`flags` / `combinations` / `dangerous_patterns` / `dangerous_paths` / `risk_to_level`）+ `DangerRuleData`（fail-closed：表为空、重复键、未知枚举、`applies_to` 非 `destructive`、组合模式非小写均抛 `[YAML-PARSE]` 带行列） | `DangerousCommandCatalog.Flags` / `Combinations` / `DangerousCommandPatterns` / `DangerousPatternEntries` / `DangerousPaths` / `RiskToLevelMap`，以及经它们消费的 `CommandDangerClassifier`、`AutoModeClassifier`、`PermissionConfig`、`DangerousCommandProtectionMiddleware` | ✅ | ✅ 见下 |

真机验收（真实 `jcc.exe`，非 mock）：

1. `jcc mcp_call bash {"command":"echo danger-rules-yml-ok"}` → exit 0（Safe 放行）。
2. `jcc mcp_call bash {"command":"rm -rf .xxx/no-such-danger-rules-dir"}` → 拦截：`命令 'rm': 文件删除 — 不可撤回…; 危险组合: 递归强制删除 — 不可撤回`（描述来自 yml）。
3. `jcc mcp_call bash {"command":"printf \"a\nb\n\" | sort -r"}` → exit 0（`-r` 的 `applies_to: destructive` 作用域生效，只读命令不被误伤）。
4. `jcc mcp_call bash {"command":"echo danger-rules-devnull > /dev/null"}` → exit 0（hook 白名单不受影响）。
5. `jcc mcp_call bash {"command":"git -c core.pager=cat status --short"}` → 拒绝：`危险组合: git -c 全局参数注入 — 可改变 git 执行语义，直接拒绝`。
6. `jcc mcp_call bash {"command":"ls C:\\"}` → 拒绝：`危险参数 'C:\\': 系统盘目标 — 直接拒绝`（yml 单引号里的反斜杠路径键解析正确）。
7. 回归：Guard.Security.Tests 1353 通过（含新增 7 个 `DangerRuleData` 解析契约用例）；Guard.DangerClassification 与 JoinCode 编译 0 警告 0 错误。

### 命令角色集合与风险优先级 yml 化（2026-12-02）

`DangerousCommandCatalog` 里剩余的四组命令角色集合（解释器 / 转发器 / 包装器 / 内嵌执行标志）与 `RiskPriority` 数组迁入同一份 `danger_rules.yml`；代码侧只保留静态字段委托，语义由 `CommandDangerClassifier` 继续消费。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `danger_rules.yml` 新增 `interpreter_commands` / `command_executor_commands` / `command_wrapper_commands` / `inline_exec_flags` / `risk_priority`；`DangerRuleData` 校验非空、大小写不敏感去重、`risk_priority` 不含 `none`、未知枚举/非法元素带行列报错 | `DangerousCommandCatalog.InterpreterCommands` / `CommandExecutorCommands` / `CommandWrapperCommands` / `InlineExecFlags` / `RiskPriority`；`CommandDangerClassifier.IsInterpreter` / `ResolveExecutedCommand` / `InlineExecCommandParts` / `SelectPrimaryRisk`，`DangerousCommandProtectionMiddleware.SelectPrimaryRisk` | ✅ | ✅ 见下 |

真机验收（真实 `jcc.exe`）：

1. `jcc mcp_call bash {"command":"printf \"guard\\n\" | xargs echo"}` → exit 0（转发器展开到 `echo`，Safe 放行）。
2. `jcc mcp_call bash {"command":"printf \"x\\n\" | xargs rm -rf .xxx/no-such-xargs-dir"}` → 拦截：`命令 'rm': 文件删除 — 不可撤回…; 危险组合: 递归强制删除 — 不可撤回`（转发器展开生效）。
3. `jcc mcp_call bash {"command":"find . -maxdepth 0 -name AGENTS.md -exec echo {} +"}` → exit 0（内嵌执行标志展开到 `echo`）。
4. `jcc mcp_call bash {"command":"env echo wrapper-yml-ok"}` → exit 0（包装器剥掉后按 `echo` 判定）。
5. 回归：Guard.Security.Tests 1355 通过（新增 2 个集合/优先级 fail-closed 用例）；`BashIndirectExecutionTests` 覆盖 `find ... -exec rm -rf {} +` → Execution。

### 搜索范围规则 yml 化（2026-12-02）

`SearchScopeValidator` 的搜索命令集合、每个命令的危险标志、过大搜索路径前缀迁到 `resources/guard/search_scope.yml`，加载器 `SearchScopeData`（Guard.Security，`JoinCode.Guard.search_scope.yml`）。`ReloadSearchScope` 的配置合并逻辑不变，yml 只提供 BuiltIn 基线。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/search_scope.yml`（`search_commands` / `dangerous_flags` / `excessive_path_prefixes`）+ `SearchScopeData`（fail-closed：空表、重复命令/标志、标志列表非序列、缺少表均抛 `[YAML-PARSE]` 带行列） | `SearchScopeValidator` 的 `SearchCommands` / `BuiltInDangerousFlags` / `BuiltInExcessivePathPrefixes`，经 `TryValidate` 供 Shell 搜索范围检查消费 | ✅ | ✅ 见下 |

真机验收（真实 `jcc.exe`）：

1. `jcc mcp_call bash {"command":"grep search_scope AGENTS.md"}` → exit 1（无匹配，普通搜索正常执行，不升级）。
2. `jcc mcp_call bash {"command":"grep search_scope C:\\"}` → 拒绝：`危险参数 'C:\\': 系统盘目标 — 直接拒绝`（根路径规则来自 yml）。
3. `jcc mcp_call bash {"command":"grep -r search_scope modules/guard/AGENTS.md"}` → 未被搜索范围层拦截（该层在 MCP 非交互路径为提示级不阻断；数据与改造前一致，行为无变化）。
4. 回归：Guard.Config.Tests 1405 通过（含新增 6 个 `SearchScopeData` 契约用例，既有 `SearchScopeValidatorTests` 全绿）；Guard.Security.Tests 1355 通过。

### 命令目录数据去重（2026-12-02）

`CommandCatalog`（只读命令检测）里硬编码的 `SimpleReadOnlyCommands` / `SafeXargsTargets` / `NonCreatingWriteCommands` 与 `resources/guard/commands.yml` 的 `simple_read_only` / `safe_xargs_targets` / `non_creating_write_commands` 完全同源。本次改为委托 `GuardCommandData.Default`，消除「同一份规则两处维护」。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/commands.yml` 三张表 + `GuardCommandData`（Abstractions.Primitives.Utils 内嵌资源 `JoinCode.Guard.commands.yml`） | `CommandCatalog.IsSimpleReadOnly` / `IsSafeXargsTarget` / `IsNonCreatingWrite`，供 `ReadOnlyCommandDetector` 消费 | ✅ | ✅ 见下 |

真机验收（真实 `jcc.exe`）：

1. `jcc mcp_call bash {"command":"cat AGENTS.md | head -2"}` → exit 0（只读命令放行，数据来自 yml）。
2. `jcc mcp_call bash {"command":"printf \"yml-dedup-ok\" | xargs echo"}` → exit 0（xargs 安全目标放行，数据来自 yml）。
3. 回归：Guard.Config.Tests 1405 通过；Guard.Security.Tests 1355 通过。

### Bash 语义安全检查词表 yml 化（2026-12-02）

`BashSecurityConstants` 的 13 组词表（eval 类内建、Zsh 危险内建、Shell 关键字、下标求值标志、算术比较符、裸下标内建、read 数据标志、安全环境变量、特殊变量名、结构/分隔节点类型、声明命令、安全包装命令）迁到 `resources/guard/bash_security.yml`，加载器 `BashSecurityData`（Abstractions.Guard，`JoinCode.Guard.bash_security.yml`）。`BashSecurityConstants` 只留属性委托与两个标志扫描函数。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/bash_security.yml`（13 张词表；`separator_types` 允许 `"\n"` 空白标量）+ `BashSecurityData`（fail-closed：缺表、空表、重复元素、`subscript_eval_flags` 非映射/空序列均抛 `[YAML-PARSE]` 带行列） | `BashSecurityConstants.*`，经 `BashSemanticChecker`（eval 类内建 / Zsh 内建 / 关键字 / 下标求值）、`BashRegexCheckRegistry`（Zsh 危险内建）、`BashAstRiskEscalator` 等消费 | ✅ | ✅ 见下 |

真机验收（真实 `jcc.exe` + 真实构建产物）：

1. `[Reflection.Assembly]::LoadFrom(artifacts/bin/JoinCode/Debug/net10.0/Abstractions.Guard.dll).GetManifestResourceNames()` → 含 `JoinCode.Guard.bash_security.yml`（资源名与加载器一致）。
2. `jcc mcp_call bash {"command":"zmodload foo"}` / `{"command":"eval echo hi"}` → 均到达 shell 执行（exit 127 / 输出 `hi`），确认 MCP `bash` 路径本就不经过 Bash 语义安全层（既有行为，与本次数据迁移无关，行为未变化）。
3. 语义消费由测试宿主加载真实 `Abstractions.Guard.dll` 验证：Guard.Config.Tests 1411 通过（含新增 6 个 `BashSecurityData` 契约/委托用例）；Guard.Security.Tests 1355 通过；JoinCode 真机可执行文件编译 0 警告 0 错误。

### 非 Git 命令安全标志 yml 化（2026-12-02）

`NonGitFlagBuilders` 里 25 个命令的安全标志白名单（file/sort/man/netstat/ps/base64/grep/rg/jq/find/checksum/tree/date/hostname/lsof/pgrep/ss/fd/xargs/sed/docker×4/pyright）与 5 组危险词表（find 危险操作、tput 危险标志/能力名、lsof 危险前缀、pyright 危险标志）迁到 `resources/guard/command_flags.yml`，加载器 `CommandFlagData`（Guard.Security，`JoinCode.Guard.command_flags.yml`）。`NonGitFlagBuilders` 只留查表与回调解释逻辑（ps 的 BSD `e`、jq 的 `$env`、date 的 `+` 格式、sed 双层防御仍为代码行为，不是词表）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/command_flags.yml`（`non_git.<命令>: {标志: none/required/optional}` + 5 组危险词表）+ `CommandFlagData`（fail-closed：缺 `non_git`、命令/标志重复、标志值非 none/required/optional、空表均抛 `[YAML-PARSE]` 带行列） | `NonGitFlagBuilders.Build*SafeFlags` / `Check*Dangerous` → `CommandCatalog.BuildCommandAllowlist` → `ReadOnlyCommandDetector` | ✅ | ✅ 见下 |

真机验收（真实构建产物 + 等价性校验）：

1. 等价性脚本逐命令比对「原 C# 字典（OrdinalIgnoreCase、后者覆盖）+ yml 解析结果」→ `PROBLEMS: 0`（25 个命令、全部标志值一致；原代码里 `--decode`/`--noreport` 等重复键与 `-N/-n` 等大小写同键按原语义折叠）。
2. `[Reflection.Assembly]::LoadFrom(artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll).GetManifestResourceNames()` → 含 `JoinCode.Guard.command_flags.yml`。
3. `jcc mcp_call bash {"command":"file --brief AGENTS.md"}` → exit 0；`{"command":"find . -maxdepth 0 -name AGENTS.md -exec echo {} +"}` → exit 0；`{"command":"find . -maxdepth 0 -delete"}` → exit 0（MCP `bash` 非交互路径不经过只读检测层，为既有行为；行为与迁移前一致，等价性由第 1 项保证）。
4. 回归：Guard.Security.Tests 1355 通过（覆盖各命令标志白名单的正反用例）；Guard.Config.Tests 1417 通过（含新增 6 个 `CommandFlagData` 契约用例）；JoinCode 编译 0 警告 0 错误。

### Git 内部路径前缀与删除命令集合 yml 化（2026-12-02）

`PsGitSafety.GitInternalPrefixes`（head/objects/refs/hooks，bare-repo 攻击向量）与 `PathCaseSensitiveGuard.DeleteCommands`（rm/del/erase/Remove-Item/rmdir/rd）从代码迁到 `resources/guard/commands.yml`，由 `GuardCommandData` 解析（Abstractions.Primitives.Utils）。两个新字段走 `ToRequiredSet`：缺键或空表直接抛 `[YAML-PARSE]`，避免安全集合静默变空。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `commands.yml` 新增 `git_internal_prefixes` / `destructive_delete_commands`；`GuardCommandData` 增加对应属性 + `ToRequiredSet`（缺键/空表 fail-closed） | `PsGitSafety.MatchesGitInternalPrefix`、`PathCaseSensitiveGuard.Check` | ✅ | ✅ 见下 |

真机验收（真实 `jcc.exe`）：

1. 真实构建产物反射验收：`LoadFrom(artifacts/bin/JoinCode/Debug/net10.0/Abstractions.Primitives.Utils.dll).GuardCommandData.Default` → `GitInternalPrefixes = head,hooks,objects,refs`、`DestructiveDeleteCommands = del,erase,rd,Remove-Item,rm,rmdir`，资源 `JoinCode.Guard.commands.yml` 内嵌存在。
2. `jcc mcp_call bash {"command":"echo guard-prefix-yml-ok"}` → exit 0，`guard-prefix-yml-ok`（真机可执行文件正常运行）。
2. `jcc mcp_call bash {"command":"rm .xxx/probecasedir"}`（真实目录 `.xxx/ProbeCaseDir`，仅大小写不同）→ 上游危险分类先拦截：`命令 'rm': 文件删除 — 不可撤回`。记录：MCP `bash` 链路在 `DangerousCommandProtectionMiddleware` 前即被拒，`PathCaseSensitiveGuard` 在该链路不可达（既有行为）；其命令集合由 `Guard.Security.Tests` 的 `PathCaseSensitiveGuardTests` 覆盖。
3. `PsGitSafety` 在本仓库当前无任何调用方（`IsGitInternalPathPS`/`IsDotGitPathPS` 仅自身定义），故无真机路径可触发；数据迁移由 `GuardCommandData` 加载期校验 + 编译期 0 警告保证。
4. 回归：Guard.Security.Tests 1355 通过；Guard.Security 编译 0 警告 0 错误；JoinCode 真机可执行文件编译 0 警告 0 错误。

### Git 只读命令安全标志 yml 化（2026-12-02）

`GitFlagBuilders.cs`（860 行）里 30 个 Git 命令的安全标志与 9 个共享标志组迁到 `resources/guard/git_flags.yml`（`groups` 定义可复用组，`commands` 用 `include` 引用组再叠加自身 `flags`），加载器 `GitFlagData`（Guard.Security，`JoinCode.Guard.git_flags.yml`）。`GitFlagBuilders` 只保留一行的 `Get("git …")` 委托与 4 个危险回调（回调是判定逻辑，不是词表）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/git_flags.yml`（9 组 + 30 命令）+ `GitFlagData`（include 按序合并、自身 flags 覆盖组；fail-closed：缺 `groups`/`commands`、空组/空命令、未知组、非法枚举、重复标志均抛 `[YAML-PARSE]` 带行列） | `GitFlagBuilders.BuildGit*SafeFlags` → `CommandCatalog` → `ReadOnlyCommandDetector` | ✅ | ✅ 见下 |

真机验收（真实构建产物 + 等价性校验）：

1. 等价性脚本逐命令比对「原 C# 字典合并结果（OrdinalIgnoreCase、后者覆盖）」与「yml include+flags 合并结果」→ `PROBLEMS: 0`（30 命令 / 9 组）。大小写同键折叠保留首次拼写与最后值，与原 `Dictionary(OrdinalIgnoreCase)` 的 indexer 语义一致（如 git diff 的 `-s`/`-S` 折叠为 `-s=Required`）。
2. 反射验收真实构建产物 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`BuildGitDiffSafeFlags()` → 55 个标志，`--stat=None`（来自 stat 组）、`--dirstat=None`（命令自身）、`--color=Optional`（来自 color 组）、`-s=Required`（大小写折叠）；`BuildGitAnnotateSafeFlags().Count == BuildGitBlameSafeFlags().Count`（annotate 复用 blame 组）；内嵌资源含 `JoinCode.Guard.git_flags.yml`。
3. `jcc mcp_call bash {"command":"git --no-pager log --oneline -1"}` → exit 0，输出 HEAD 提交（真机可执行文件运行正常）。
4. 回归：Guard.Config.Tests 1423 通过（含新增 6 个 `GitFlagData` 契约用例）；Guard.Security.Tests 1355 通过（覆盖各 Git 命令标志白名单的正反用例）；JoinCode 编译 0 警告 0 错误。

### PowerShell 别名映射 yml 化（2026-12-02）

`PsAliases` 的 85 条别名 → 规范 cmdlet 名映射从代码迁到 `resources/guard/ps_aliases.yml`，加载器 `PsAliasData`（Guard.Security，`JoinCode.Guard.ps_aliases.yml`）。`PsAliases` 只保留 `TryResolve`/`ResolveToCanonical` 与单项委托。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/ps_aliases.yml`（85 条）+ `PsAliasData`（fail-closed：缺 `aliases`、空表、别名/值为空、大小写不敏感重复均抛 `[YAML-PARSE]` 带行列） | `PsAliases.TryResolve` / `ResolveToCanonical` → `PsCmdletPathRegistry.TryGetConfig`、`PsModeValidation` 等 | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 字典（OrdinalIgnoreCase）」与「yml 解析结果」→ `PROBLEMS: 0`（85 条）。
2. 反射验收真实构建产物 `JoinCode.Guard.Security.dll`：`PsAliases.ResolveToCanonical("LS")` → `Get-ChildItem`；`ResolveToCanonical("unknown-alias")` → `unknown-alias`（未命中回落小写）；内嵌资源含 `JoinCode.Guard.ps_aliases.yml`。
3. 回归：Guard.Config.Tests 1428 通过（含新增 5 个 `PsAliasData` 契约用例）；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### PowerShell 权限模式验证规则 yml 化（2026-12-02）

`PsModeValidation` 的 5 组规则表（acceptEdits 允许 cmdlet、链接 ItemType、改变目录 cmdlet、安全输出 cmdlet、常见别名映射）从代码迁到 `resources/guard/ps_mode_validation.yml`，加载器 `PsModeValidationData`（Guard.Security，`JoinCode.Guard.ps_mode_validation.yml`）。`PsModeValidation` 保留组合判定逻辑（复合命令 cd+写、symlink 创建、段级放行判定）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/ps_mode_validation.yml`（4 张词表 + `common_aliases`）+ `PsModeValidationData`（fail-closed：缺表/空表、别名重复或空值均抛 `[YAML-PARSE]` 带行列） | `PsModeValidation.AcceptEditsAllowedCmdlets` / `LinkItemTypes` / `CwdChangingCmdlets` / `SafeOutputCmdlets` / `CommonAliases` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`ResolveToCanonical("sc")` → `set-content`；`IsAcceptEditsAllowedCmdlet("set-content")` → True；`IsCwdChangingCmdlet("cd")` → True；`IsSymlinkCreatingCommand("ni", ["-it","SymbolicLink"])` → True；内嵌资源含 `JoinCode.Guard.ps_mode_validation.yml`。
2. 回归：Guard.Config.Tests 1432 通过（含新增 4 个 `PsModeValidationData` 契约用例）；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### 预批准域名白名单 yml 化（2026-12-02）

`PreapprovedDomains` 的 89 个主机名与 2 条路径前缀规则从代码迁到 `resources/guard/preapproved_domains.yml`（`hosts` + `path_prefixes`），加载器 `PreapprovedDomainData`（Abstractions.Guard，`JoinCode.Guard.preapproved_domains.yml`）。`IsPreapprovedHost` / `IsPreapprovedUrl` 的 www 前缀剥离与路径段边界判定保留为代码逻辑。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/preapproved_domains.yml`（89 主机 + 2 前缀表）+ `PreapprovedDomainData`（fail-closed：空 `hosts`、缺/空 `path_prefixes`、主机或前缀重复、元素为空均抛 `[YAML-PARSE]` 带行列） | `PreapprovedDomains.Hosts` / `PathPrefixes` → `IsPreapprovedHost` / `IsPreapprovedUrl` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 主机集合/前缀表」与「yml 解析结果」→ `PROBLEMS: 0`（89 主机 / 2 前缀）。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/Abstractions.Guard.dll`：`Hosts.Count = 89`；`IsPreapprovedHost("docs.python.org")` → True；`IsPreapprovedUrl("https://github.com/anthropics/x")` → True；`IsPreapprovedUrl("https://github.com/other/x")` → False；内嵌资源含 `JoinCode.Guard.preapproved_domains.yml`。
3. 回归：Abs.Guard.Tests 109 通过（含新增 5 个 `PreapprovedDomainData` 契约用例；原 `CreateHostSet` 构造用例随工厂方法一并移除，`Hosts` 内容断言保留）；JoinCode 编译 0 警告 0 错误。

### 危险 PowerShell cmdlet 分组 yml 化（2026-12-02）

`PsDangerousCmdlets` 的 11 组 cmdlet 集合（FilePath 执行、脚本块执行、模块加载、网络、别名劫持、WMI/CIM、安全脚本块消费、下载器、计划任务、环境变量写入、运行时状态）从代码迁到 `resources/guard/ps_dangerous_cmdlets.yml`，加载器 `PsDangerousCmdletData`（Guard.Security，`JoinCode.Guard.ps_dangerous_cmdlets.yml`）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/ps_dangerous_cmdlets.yml`（11 张词表）+ `PsDangerousCmdletData`（fail-closed：缺表/空表、元素重复均抛 `[YAML-PARSE]` 带行列） | `PsDangerousCmdlets.*` → `PsSecurityChecker`、`PsReadOnlyValidation`、`PsDestructiveCommandWarning` 等 | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 11 组集合」与「yml 解析结果」→ `PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：11 组规模与迁移前一致（4/10/7/2/8/3/8/6/4/16/8）；内嵌资源含 `JoinCode.Guard.ps_dangerous_cmdlets.yml`。
3. 回归：Guard.Config.Tests 1437 通过（含新增 5 个 `PsDangerousCmdletData` 契约用例）；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### PowerShell 只读命令白名单 yml 化（2026-12-02）

`PsReadOnlyValidation` 的只读 cmdlet 白名单（71 条，含 SafeFlags / AllowAllFlags / CheckArgLeaks）与 4 组通用词表（安全输出 cmdlet、改变目录 cmdlet、PS 通用参数）从代码迁到 `resources/guard/ps_readonly_validation.yml`，加载器 `PsReadOnlyValidationData`（Guard.Security，`JoinCode.Guard.ps_readonly_validation.yml`）。`IsReadOnlyCommand` / 标志验证 / 参数泄露检查等判定逻辑保留为代码。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/ps_readonly_validation.yml`（3 张词表 + 71 条 `cmdlets`）+ `PsReadOnlyValidationData`（fail-closed：缺/空 `cmdlets`、未知字段、`allow_all_flags`/`check_arg_leaks` 非布尔、`safe_flags` 非序列/重复均抛 `[YAML-PARSE]` 带行列） | `PsReadOnlyValidation.CmdletAllowlist` / `SafeOutputCmdlets` / `CwdChangingCmdlets` / `CommonParameters` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 71 条白名单（SafeFlags/AllowAllFlags/CheckArgLeaks）」与「yml 解析结果」→ `PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`IsReadOnlyCommand("Get-ChildItem -Path .")` → True；`IsReadOnlyCommand("Get-Content -Path AGENTS.md")` → True；`IsReadOnlyCommand("Remove-Item x")` → False；内嵌资源含 `JoinCode.Guard.ps_readonly_validation.yml`。
3. 回归：Guard.Config.Tests 1442 通过（含新增 5 个 `PsReadOnlyValidationData` 契约用例）；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### PowerShell cmdlet 路径参数配置 yml 化（2026-12-03）

`PsCmdletPathConfig.cs` 里 39 个 cmdlet 的路径参数配置（operation / path_params / known_switches / known_value_params / leaf_only_path_params / positional_skip / optional_write）从代码迁到 `resources/guard/ps_cmdlet_paths.yml`，加载器 `PsCmdletPathData`（Guard.Security，`JoinCode.Guard.ps_cmdlet_paths.yml`）。`PsCmdletPathConfig` 保留为公开数据载体，`PsCmdletPathRegistry` 只做别名解析与查表。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/ps_cmdlet_paths.yml`（39 个 cmdlet）+ `PsCmdletPathData`（fail-closed：缺/空 `cmdlets`、cmdlet 名重复、`operation` 非 read/write、参数元素大小写不敏感重复、`positional_skip` 为负、`optional_write` 非布尔均抛 `[YAML-PARSE]` 带行列） | `PsCmdletPathRegistry.TryGetConfig` → `PsPathExtractor.ExtractPaths`（路径提取、可选写判定、位置参数跳过） | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 39 条配置（含 WriteConfig/ReadConfig 两种工厂与 3 处对象初始化器）」与「yml 解析结果」→ `entries=39 yml_entries=39 PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`Cmdlets.Count=39`；`new-item` → Write / 4 个路径参数 / 1 个 leaf-only（`-name`）；`invoke-webrequest` → Write / `optional_write=True` / `positional_skip=1`；`get-content` → Read / 12 个开关；内嵌资源含 `JoinCode.Guard.ps_cmdlet_paths.yml`。
3. 真机 `jcc.exe mcp_call powershell {"command":"Get-Content -Path AGENTS.md -TotalCount 1"}`（`JCC_USE_POWERSHELL_TOOL=1`）→ exit 0，输出 `# AGENTS.md`，路径提取链路正常。
4. 回归：Guard.Config.Tests 1448 通过（含新增 6 个 `PsCmdletPathData` 契约用例）；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### bash AST 风险升级检查项 yml 化（2026-12-03）

`BashAstRiskEscalator.EscalatingChecks` 的 8 个 `BashSecurityCheckId` 常量从代码迁到 `resources/guard/bash_ast_escalation.yml`（取值为 `[EnumValue]` 的 camelCase 字符串），加载器 `BashAstEscalationData`（Guard.Security，`JoinCode.Guard.bash_ast_escalation.yml`）。升级判定逻辑（`TryEscalate`）与「误报项不得加入」的取舍依据保留在代码注释与 yml 头注释。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/bash_ast_escalation.yml`（8 项）+ `BashAstEscalationData`（fail-closed：缺/空 `escalating_checks`、非法枚举值、大小写不敏感重复均抛 `[YAML-PARSE]` 带行列） | `BashAstRiskEscalator.EscalatingChecks` → `TryEscalate` → 权限决策 | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性由 `BashAstEscalationDataTests.Default_Should_Load_Embedded_Yml` 锁定：断言 yml 解析结果与原 8 项集合逐一相等。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`EscalatingChecks.Count=8`（JqSystemFunction/IfsInjection/ProcEnvironAccess/ControlCharacters/UnicodeWhitespace/MidWordHash/BackslashEscapedOperators/CommentQuoteDesync），`BashAstRiskEscalator.EscalatingChecks` 与数据层同集合；内嵌资源含 `JoinCode.Guard.bash_ast_escalation.yml`。
3. 端到端行为由真实 walker/validator 覆盖：`BashAstEscalationTests` 断言构造写法（`jq -n 'system("id")'`）升级为需确认，7 类良性写法（heredoc、`2>&1`、`if`、`source`、转义空格、`IFS`、花括号展开）不被升级。记录：MCP `bash` 链路不经过 AST 升级器（既有行为），真机 `jcc mcp_call bash` 含 NBSP 的 `echo` 直接执行 exit 0，与迁移前一致。
4. 回归：Guard.Config.Tests 1454 通过（含新增 6 个 `BashAstEscalationData` 契约用例）；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### PowerShell CLM 允许类型白名单 yml 化（2026-12-03）

`ClmAllowedTypes` 的 139 个 CLM 允许类型（短名 + 全限定名）从代码迁到 `resources/guard/clm_allowed_types.yml`，加载器 `ClmAllowedTypeData`（Guard.Security，`JoinCode.Guard.clm_allowed_types.yml`）。`NormalizeTypeName`（数组后缀/泛型参数归一化）与 `IsClmAllowedType` 判定保留为代码；「禁止加回 adsi/wmi/cimsession 等远程类型」的安全说明写入 yml 头注释。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/clm_allowed_types.yml`（139 条）+ `ClmAllowedTypeData`（fail-closed：缺/空 `allowed_types`、大小写不敏感重复均抛 `[YAML-PARSE]` 带行列） | `ClmAllowedTypes.IsClmAllowedType`（`NormalizeTypeName` 后查表） | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 139 条字面量（OrdinalIgnoreCase 折叠）」与「yml 解析结果」→ `items=139 yml_items=139 PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`AllowedTypes.Count=139`；含 `system.object`；不含 `cimsession`；内嵌资源含 `JoinCode.Guard.clm_allowed_types.yml`。
3. 真机 `jcc.exe mcp_call powershell {"command":"$w = [System.Net.WebClient]::new()"}`（`JCC_USE_POWERSHELL_TOOL=1`）→ `permission_denied`，`Command invokes .NET methods`、`Behavior=Ask`（非白名单类型进入询问路径）。
4. 回归：Guard.Config.Tests 1459 通过（含新增 5 个 `ClmAllowedTypeData` 契约用例）；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### settings env 危险键黑名单 yml 化（2026-12-03）

`SettingsEnvGuard` 的 34 个危险环境变量键从代码迁到 `resources/guard/settings_env_guard.yml`，加载器 `SettingsEnvGuardData`（Guard.Configuration，`JoinCode.Guard.settings_env_guard.yml`）。四类攻击面（进程基础设施 / 动态库注入 / TLS 信任 / 流量劫持）的说明随数据写入 yml 头注释；`IsDangerous` 只做查表。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/settings_env_guard.yml`（34 键）+ `SettingsEnvGuardData`（fail-closed：缺/空 `dangerous_keys`、大小写不敏感重复均抛 `[YAML-PARSE]` 带行列） | `SettingsEnvGuard.IsDangerous` → `SettingsMapper.InjectEnvFromSettings` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Configuration.dll`：`DangerousKeys.Count=34`；大小写不敏感含 `path`、`NODE_OPTIONS`；`IsDangerous("path")=True`、`IsDangerous("MY_VENDOR_KEY")=False`；内嵌资源含 `JoinCode.Guard.settings_env_guard.yml`。
2. 真机 `jcc.exe mcp_call bash {"command":"echo settings-env-yml-ok"}` → exit 0（真实可执行文件加载配置/拦截层无回归）。
3. 回归：Guard.Config.Tests 1464 通过（含新增 5 个 `SettingsEnvGuardData` 契约用例）；JoinCode 编译 0 警告 0 错误。

### 路径验证规则表 yml 化（2026-12-03）

`PathValidator` 的 13 条路径逃逸模式（片段 → 拒绝说明）与 18 条危险系统目录前缀从代码迁到 `resources/guard/path_validation.yml`，加载器 `PathValidationData`（Guard.Security，`JoinCode.Guard.path_validation.yml`）。判定逻辑（`Contains` / `StartsWith` / 工作区包含检查 / 路径归一化）保留为代码；「盘符根与 Unix 根不入危险前缀」的取舍依据保留在代码注释与 yml 头注释。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/path_validation.yml`（13 条 `escape_patterns` + 18 条 `dangerous_prefixes`）+ `PathValidationData`（fail-closed：缺/空 `escape_patterns`、说明为空、大小写不敏感重复、缺/空 `dangerous_prefixes` 均抛 `[YAML-PARSE]` 带行列） | `PathValidator.ValidatePaths` / `IsDangerousAbsolutePath` → `CommandClassifier.Classify` → 权限决策 | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 13 条模式 + 18 条前缀」与「yml 解析结果」→ `patterns old=13 new=13 prefixes old=18 new=18 PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`EscapePatterns.Count=13`、`DangerousPrefixes.Count=18`（含 `..` 与 `C:\Windows`）；内嵌资源含 `JoinCode.Guard.path_validation.yml`。
3. 真机 `jcc.exe mcp_call bash {"command":"cat AGENTS.md | head -1"}` → exit 0，输出 `# AGENTS.md`；`{"command":"echo path-yml-ok"}` → exit 0（真实可执行文件路径验证链路无回归）。
4. 回归：Guard.Config.Tests 1471 通过（含新增 7 个 `PathValidationData` 契约用例）；Guard.Security.Tests 1355 通过（含既有 `PathValidatorTests` 26 个）；JoinCode 编译 0 警告 0 错误。

### 代码安全验证规则表 yml 化（2026-12-03）

`CodeSecurityValidator` 的 27 条危险模式、11 条允许命名空间前缀、28 条 Shell 命令起始标记与 11 条 C# 代码起始标记从代码迁到 `resources/guard/code_security_validation.yml`，加载器 `CodeSecurityValidationData`（Guard，`JoinCode.Guard.code_security_validation.yml`）。AC 自动机与 `IsShellCommand` 判定逻辑保留为代码；危险模式首项保留原 `nameof(System.Diagnostics.Process.Start)` 的编译期折叠值 `Start`，确保迁移前后判定完全等价（见 yml 头注释）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/code_security_validation.yml`（27 条 `dangerous_patterns` + 11 条 `allowed_external_libs` + 28 条 `shell_indicators` + 11 条 `csharp_patterns`）+ `CodeSecurityValidationData`（fail-closed：四张表缺/空、大小写不敏感重复均抛 `[YAML-PARSE]`） | `CodeSecurityValidator.ValidateCodeContent` / `IsShellCommand` → `CodeExecutionToolHandlers.ExecuteCSharpCodeAsync` / `CodeSecurityMiddleware` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对 4 张表与原 C# 字面量（含 `nameof` 折叠：`System.Diagnostics.Process.Start` → `Start`、`System.Console` → `Console`）→ `PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.dll`：`DangerousPatterns.Count=27`、`AllowedExternalLibs.Count=11`、`ShellIndicators.Count=28`、`CsharpPatterns.Count=11`；含 `Start` / `Socket.`；内嵌资源含 `JoinCode.Guard.code_security_validation.yml`。
3. 真机 `jcc.exe mcp_call execute_csharp_code {"code":"using System.Diagnostics; var p = Process.Start(\"cmd\");","timeout_ms":5000}` → `execution_failed`，`Security warning: 代码包含危险操作: Start`（yml 数据驱动的危险模式命中）。
4. 回归：Guard.Config.Tests 1476 通过（含新增 5 个 `CodeSecurityValidationData` 契约用例）；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### LLM 自动模式分类规则表 yml 化（2026-12-03）

`LlmAutoModeClassifier` 的 3 个命令分隔符（`&` / `|` / `;`，复杂命令判定）与 9 个非 Shell 工具摘要字段（按声明顺序拼接判定输入）从代码迁到 `resources/guard/llm_auto_mode.yml`，加载器 `LlmAutoModeData`（Guard.Security，`JoinCode.Guard.llm_auto_mode.yml`）。`IsComplexCommand` / `GetOperationText` 判定逻辑保留为代码。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/llm_auto_mode.yml`（3 个 `command_separators` + 9 个 `operation_summary_keys`）+ `LlmAutoModeData`（fail-closed：两张表缺/空、分隔符非单字符、重复键均抛 `[YAML-PARSE]`） | `LlmAutoModeClassifier.IsComplexCommand` / `GetOperationText` → 两阶段分类与判定提示词组装 | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 3 个分隔符 + 9 个摘要字段（含顺序）」与「yml 解析结果」→ `separators old=['&', '|', ';'] new=['&', '|', ';'] keys old=9 new=9 PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`CommandSeparators.Count=3`（`&`/`|`/`;`）、`OperationSummaryKeys.Count=9`（首 `file_path`、末 `action`）；内嵌资源含 `JoinCode.Guard.llm_auto_mode.yml`。
3. 真机 `jcc.exe mcp_call bash {"command":"echo llm-auto-mode-yml-ok"}` → exit 0，输出 `llm-auto-mode-yml-ok`（真实可执行文件加载分类器规则无回归）。
4. 回归：Guard.Config.Tests 1481 通过（含新增 5 个 `LlmAutoModeData` 契约用例）；Guard.Security.Tests 1355 通过（含既有 `LlmAutoModeClassifierTests`）；JoinCode 编译 0 警告 0 错误。

### Bash 正则检查命令前缀跳过表 yml 化（2026-12-03）

`BashRegexCheckRegistry` 的 4 个命令前缀跳过 token（`command` / `builtin` / `noglob` / `nocorrect`，作用于 Zsh 危险命令检测与基础命令提取）从代码迁到 `resources/guard/bash_regex_checks.yml`，加载器 `BashRegexChecksData`（Guard.Security，`JoinCode.Guard.bash_regex_checks.yml`）。正则检查项数组与 `ExtractBaseCommand` 逻辑保留为代码。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/bash_regex_checks.yml`（4 个 `command_prefix_skips`）+ `BashRegexChecksData`（fail-closed：缺/空、区分大小写重复均抛 `[YAML-PARSE]`） | `BashRegexCheckRegistry` 的 Zsh 危险命令检测 / `ExtractBaseCommand` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 4 个跳过 token」与「yml 解析结果」→ `skips old=['command', 'builtin', 'noglob', 'nocorrect'] new=[...] PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`CommandPrefixSkips.Count=4`；内嵌资源含 `JoinCode.Guard.bash_regex_checks.yml`。
3. 真机 `jcc.exe mcp_call bash {"command":"command echo bash-regex-yml-ok"}` → exit 0，输出 `bash-regex-yml-ok`（前缀跳过链路可执行）。
4. 回归：Guard.Config.Tests 1485 通过（含新增 4 个 `BashRegexChecksData` 契约用例）；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### 密钥/敏感文件扫描规则 yml 化（2026-12-03）

`SecurityPatterns` 的敏感文件分类（6 类 24 条 Glob）、10 条敏感路径段、35 条 gitleaks 正则、39 条密钥前缀、27 条规则 ID 标签、9 条旧版密钥正则从代码迁到 `resources/guard/security_patterns.yml`，加载器 `SecurityPatternsData`（Abstractions.Guard，`JoinCode.Guard.security_patterns.yml`）。`VcsInternal` 分类继续委托 `VcsDirectoryExclusions.GlobPatterns`（唯一数据源）；`SensitiveFileNames` / `SensitiveFileExtensions` / `PrivateKeyFileNames` / `CredentialFileNames` 改为从分类派生，消除同一份文件名在 yml 与代码中各写一遍；扫描、涂抹与正则编译缓存逻辑保留为代码。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/security_patterns.yml`（6 类 `sensitive_file_patterns` + 10 条 `sensitive_path_segments` + 35 条 `gitleaks_rules` + 39 条 `secret_prefixes` + 27 条 `rule_id_labels` + 9 条 `legacy_secret_regexes`）+ `SecurityPatternsData`（fail-closed：缺/空表、未知枚举值、重复项、非法 flags、非法正则均抛 `[YAML-PARSE]` 带行列） | `SecurityPatterns.ScanForSecretMatches` / `RedactSecrets` / `IsSensitiveFileName` / `IsPrivateKeyFile` / `IsCredentialFile` / `RuleIdToLabel` / `GetCompiledGitleaksRules` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 生成脚本从 git HEAD 原始硬编码表生成 yml 并做往返与派生集合比对（`SensitiveFileNames` / `SensitiveFileExtensions` / `SensitivePathSegments` / `PrivateKeyFileNames` / `CredentialFileNames`）→ `categories=6 patterns=24 segments=10 gitleaks=35 prefixes=39 labels=27 legacy=9 PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/Abstractions.Guard.dll`：分类 6、gitleaks 35、前缀 39、标签 27、旧版正则 9；`ScanForSecretMatches("token=ghp_...")` → `github-pat` / `GitHub PAT`；内嵌资源含 `JoinCode.Guard.security_patterns.yml`。
3. 真机 `jcc.exe mcp_call bash {"command":"echo security-patterns-yml-ok"}` → exit 0，输出 `security-patterns-yml-ok`（真实可执行文件加载扫描规则无回归）。
4. 回归：Abs.Guard.Tests 116 通过（含新增 7 个 `SecurityPatternsData` 契约用例）；Guard.Config.Tests 1485 通过；Guard.Security.Tests 1355 通过；JoinCode 编译 0 警告 0 错误。

### PS AST 解析器词表 yml 化（2026-12-03）

`PsAstParser` 的 8 个临时性错误 ID、4 个 PowerShell 可执行文件名与 4 个替代参数前缀（`/`、`–`、`—`、`―`）从代码迁到 `resources/guard/ps_ast_parser.yml`，加载器 `PsAstParserData`（Guard.Security，`JoinCode.Guard.ps_ast_parser.yml`）。解析脚本、解析缓存与参数缩写判定逻辑保留为代码。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `resources/guard/ps_ast_parser.yml`（8 条 `transient_error_ids` + 4 条 `ps_executable_names` + 4 个 `alt_param_prefixes`）+ `PsAstParserData`（fail-closed：缺/空表、非单字符前缀、大小写不敏感重复均抛 `[YAML-PARSE]`） | `PsAstParser` 的临时错误判定 / PowerShell 可执行识别 / `PsHasParamAbbreviation` 前缀归一化 | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对「原 C# 8 + 4 + 4」与「yml 解析结果」→ `errors=8 executables=4 prefixes=['/', '–', '—', '―'] PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/JoinCode.Guard.Security.dll`：`TransientErrorIds=8`、`PsExecutableNames=4`、`AltParamPrefixes=4`；内嵌资源含 `JoinCode.Guard.ps_ast_parser.yml`。
3. 真机 `jcc.exe mcp_call powershell {"command":"Write-Output ps-ast-yml-ok"}`（`JCC_USE_POWERSHELL_TOOL=1`）→ exit 0，输出 `ps-ast-yml-ok`。
4. 回归：Guard.Config.Tests 1489 通过（含新增 4 个 `PsAstParserData` 契约用例）；Guard.Security.Tests 1355 通过；Abs.Guard.Tests 116 通过；JoinCode 编译 0 警告 0 错误。

### guard 运行时微词表 yml 化（2026-12-03）

三处运行时词表迁入 yml：

- bwrap 6 条基础系统路径 → `resources/guard/bwrap.yml` + `BwrapCommandBuilderData`（Guard.Sandbox，`JoinCode.Guard.bwrap.yml`）。
- Git 敏感扫描工具 2 条 → `resources/guard/git_security.yml` + `GitSecurityInterceptorData`（Guard.Security，`JoinCode.Guard.git_security.yml`）。
- 代码编辑工具 3 条（`write` / `edit` / `notebook_edit`）→ `resources/guard/permission_logger.yml` + `PermissionLoggerData`（Guard.Hooks，`JoinCode.Guard.permission_logger.yml`）。

**刻意不迁移（附理由）**：

- `RetainedDeviceNames.Names`：设备名集合与 `GeneratedRegex` 编译期 `Pattern` 常量同源，拆到 yml 会让正则与集合产生两份数据、存在漂移风险。
- `ExternalRulesLoader` / `CustomCommandLoader` / `ProjectRulesLoader` 的规则目录（`.trae` / `.claude` / `.codex`）：属于规则发现路径约定而非安全策略数据；yml 化会让规则发现路径可被配置静默改写。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| 三份 yml（`base_system_paths` 6 / `scanned_tools` 2 / `code_editing_tools` 3）+ 三个加载器（fail-closed：缺/空表、重复项均抛 `[YAML-PARSE]`） | `BwrapCommandBuilder.Build` 只读挂载；`GitSecurityInterceptor.ShouldScan`；`PermissionLogger.IsCodeEditingTool` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对三处原 C# 字面量（枚举常量按 `[EnumValue]` 折叠）与 yml → `bwrap paths=6 git tools=['git_commit', 'git_add'] editing=['edit', 'notebook_edit', 'write'] PROBLEMS: 0`。
2. 反射验收 `JoinCode.Guard.Sandbox.dll` / `JoinCode.Guard.Security.dll` / `JoinCode.Guard.Hooks.dll`：`BaseSystemPaths.Count=6`、`ScannedTools.Count=2`、`CodeEditingTools.Count=3`；三个内嵌资源均存在。
3. 真机 `jcc.exe mcp_call bash {"command":"echo micro-lists-yml-ok"}` → exit 0，输出 `micro-lists-yml-ok`。
4. 回归：Guard.Config.Tests 1493、Guard.Security.Tests 1359、Guard.Hooks.Tests 650 全部通过（各含新增 4 个契约用例）；JoinCode 编译 0 警告 0 错误。

### guard 收尾三表 yml 化（2026-12-03）

补齐剩余三处硬编码集合：

- bash 正则检查新增 `shell_operators`（`;` / `|` / `&` / `<` / `>` 5 个字符）到 `resources/guard/bash_regex_checks.yml`。
- 钩子广播的 `always_emitted_events`（`sessionStart` / `setup`，HookEvent 枚举值）→ `resources/guard/hook_events.yml` + `HookEventBroadcasterData`（Guard.Hooks，`JoinCode.Guard.hook_events.yml`）。
- vendor 推断表（6 条 vendor → 协议 + API Key 环境变量）→ `resources/guard/vendor_inferences.yml` + `VendorInferencesData`（Guard.Configuration，`JoinCode.Guard.vendor_inferences.yml`），vendor / protocol / api_key_env_var 三列均校验对应枚举值。

`BackgroundExecutionPolicy` 的 AllowedTools/DeniedTools 属无调用方死代码，按要求不迁移。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| 三份 yml（`shell_operators` 5 / `always_emitted_events` 2 / `vendor_inferences` 6）+ 三个加载器（fail-closed：缺/空表、重复项、未知枚举值均抛 `[YAML-PARSE]`） | `BashRegexCheckRegistry` 子命令切分；`HookEventBroadcaster.ShouldEmit`；`EnvOverrideApplier.InferProtocol` / `InferApiKeyEnvVar` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对三处原 C# 字面量与 yml（枚举常量按 `[EnumValue]` 折叠）→ `shell_operators=[';', '|', '&', '<', '>'] hook_events=['sessionStart', 'setup'] vendors=6 PROBLEMS: 0`。
2. 反射验收 `JoinCode.Guard.Security.dll` / `JoinCode.Guard.Hooks.dll` / `JoinCode.Guard.Configuration.dll`：`ShellOperators.Count=5`、`AlwaysEmittedEvents.Count=2`、`VendorInferences.Count=6`（`openai` → `OPENAI_API_KEY`）。
3. 真机 `jcc.exe mcp_call bash {"command":"echo tail-lists-yml-ok"}` → exit 0，输出 `tail-lists-yml-ok`。
4. 回归：Guard.Config.Tests 1497、Guard.Security.Tests 1359、Guard.Hooks.Tests 654 全部通过（各含新增/更新契约用例）；JoinCode 编译 0 警告 0 错误。

### 零消费安全组件归档（2026-12-03）

`PsGitSafety`（PowerShell Git 内部路径守卫）经全仓 `*.cs` 检索确认零调用方，按 ADR [0008](../architecture/0008-archive-to-xxx-not-delete.md) 归档到 `.xxx/PsGitSafety.cs.20261203.del`；其唯一数据消费 `GuardCommandData.GitInternalPrefixes` 与 `commands.yml` 的 `git_internal_prefixes` 一并删除（`git_internal_patterns` 仍被 `CommandCatalog` 消费，保留）。

**更正**：上一节「BackgroundExecutionPolicy 属死代码」的表述有误——实测 `AsyncAgentAllowedTools`、`AgentForkMiddleware`、`AgentBackgroundSpawnMiddleware`、`ForkSpawnMiddleware` 及其测试均在消费；`ExpansionDetector`（`ReadOnlyCommandDetector`）、`GitPushCiGuardNode`（`BashDefenseService`）、`DefaultStepOrder`（`ExecuteChain` 回退）同样均有调用，均保留。

真机验收（真实构建产物）：

1. 全仓 `*.cs` 检索 `PsGitSafety` / `GitInternalPrefixes` → 0 处引用。
2. `JoinCode`、`Abstractions.Primitives.Utils`、`Guard.Security` 编译 0 警告 0 错误。
3. Guard.Security.Tests 1359、Guard.Config.Tests 1497、Guard.Hooks.Tests 654 全绿。
4. 真机 `jcc.exe mcp_call bash {"command":"echo dead-code-archived"}` → exit 0（归档后真实产物加载正常）。

### 后台执行策略与 Shell 检测词表 yml 化（2026-12-03）

- `BackgroundExecutionPolicy.AllowedTools`（15 条）与 `DeniedTools`（2 条）→ `resources/guard/background_execution.yml` + `BackgroundExecutionPolicyData`（Abstractions.Guard，`JoinCode.Guard.background_execution.yml`）。
- `ShellCommand.DetectPowerShell`（12 条）与 `DetectBash`（8 条）检测标记 → `resources/guard/shell_detection.yml` + `ShellDetectionData`（Abstractions.Guard，`JoinCode.Guard.shell_detection.yml`）。

说明：工具名原为 `XxxToolNameEnumConstants` 编译期常量，迁移后使用 yml 中的枚举值字符串（`read`/`bash`/`ask_user_question` 等），加载器 fail-closed 校验缺表/空表/重复。评估后**不迁移**：`VcsDirectoryExclusions`（最低层 `abstractions_primitives_interfaces`，引入 YAML 解析会破坏分层，且为目录派生算法）、`BashPreCheckRegistry`（`Func` + `GeneratedRegex` 属逻辑，仅提示文案非规则数据）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `background_execution.yml`（15 + 2）+ `shell_detection.yml`（12 + 8）+ 两个加载器 | `BackgroundExecutionPolicy`（后台 agent/fork/resume 白名单与拒绝集合）；`ShellCommand.Parse`（命令类型判定） | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本比对原 C# 字面量（枚举常量按 `[EnumValue]` 折叠）与 yml → `allowed=15 denied=['ask_user_question', 'confirm_action'] powershell=12 bash=8 PROBLEMS: 0`。
2. 反射验收 `artifacts/bin/JoinCode/Debug/net10.0/Abstractions.Guard.dll`：`AllowedTools.Count=15`、`DeniedTools.Count=2`、`PowerShellIndicators.Count=12`、`BashIndicators.Count=8`；两份内嵌资源均存在。
3. 真机 `jcc.exe mcp_call bash {"command":"echo final-tables-yml-ok"}` → exit 0，输出 `final-tables-yml-ok`。
4. 回归：Abs.Guard.Tests 125、Guard.Security.Tests 1359、Guard.Config.Tests 1497、Guard.Hooks.Tests 654 全绿；JoinCode 编译 0 警告 0 错误。

### guard 之外首批词表 yml 化（2026-12-03）

按“域内就近”原则，把 7 张非 guard 的硬编码词表迁到各自域资源目录，加载器均 fail-closed：

- MCP 工具折叠分类（`SearchTools` 28 / `ReadTools` 64）→ `resources/mcp/tool_collapse.yml` + `McpToolCollapseData`（Mcp，`JoinCode.Mcp.tool_collapse.yml`）。
- MCP 巡检副作用（git 6 / 网络 1）→ `resources/mcp/tool_patrol.yml` + `ToolPatrolData`（McpToolDispatch，`JoinCode.McpToolDispatch.tool_patrol.yml`）。
- 语义检索停用词 54 → `resources/mcp/semantic_stopwords.yml` + `SemanticSearchRerankerData`（McpToolDispatch）。
- Swarm 权限工具名单（自动批准 11 / 危险 8，含交叉重叠校验）→ `resources/llm/swarm_permission.yml` + `SwarmPermissionData`（Agents.Swarm，`JoinCode.Agents.Swarm.swarm_permission.yml`）。
- CLI 密钥红线值前缀 36 → `resources/apps/api_key_redline.yml` + `ApiKeyRedLineData`（jcc，`JoinCode.ApiKeyRedLine.yml`）。
- /commit 敏感文件子串 6 → `resources/composition/commit_guard.yml` + `CommitGuardData`（Slash，`JoinCode.Slash.commit_guard.yml`）。
- 代码索引查询分类关键词（符号 11 / 语义 11）→ `resources/perception/query_keywords.yml` + `QueryClassifierData`（CodeIndex，`JoinCode.CodeIndex.query_keywords.yml`）。

评估后**本轮不迁**：`GhCommandResolver` 别名/分组表（嵌套映射量大，留待第二批）、`ToolHypergraphPresets`（枚举 `ToValue()` 驱动，迁 yml 反而丢失类型安全）、状态机转移表（属逻辑）、展示常量（Spinner/颜色/随机名）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| 7 份 yml + 7 个加载器 + 6 个 csproj 内嵌声明 | `McpToolCollapseClassifier`、`ToolPatrolEngine.HasRealSideEffects`、`SemanticSearchReranker`、`SwarmPermissionRequestProcessor`、`ApiKeyRedLine`、`CommitCommand`、`QueryClassifier` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. 等价性脚本 `.xxx/tools/check_non_guard_tables.py` 对照 `git show HEAD:` 原 C# 字面量与 yml → 11 组表全部 `OK`、`PROBLEMS: 0`（`ReadTools=64`、`StopWords=54`、前缀 36）。
2. 反射验收 6 个真实 DLL：7 个加载器 `Parse` 均成功，`SearchTools=28`、`ReadTools=64`、`GitSideEffectTools=6`、`NetworkSideEffectTools=1`、`StopWords=54`、`AutoApprovedTools=11`、`DangerousTools=8`、`SecretValuePrefixes=36`、`SecretFilePatterns=6`、`SymbolKeywords=11`、`SemanticKeywords=11`；7 份内嵌资源均存在。
3. 编译：`Mcp`、`McpToolDispatch`、`Agents.Swarm`、`CodeIndex`、`Slash`、`jcc` 全部 0 警告 0 错误。
4. 契约测试：Mcp.Tests 3、McpToolDispatch.Tests 3、Agents.Tests 2、Composition.Tests 2、CodeIndex.Tests 2 全绿（含重复/空表/交叉重叠 fail-closed 断言）。
5. 真机 `jcc.exe mcp_call bash {"command":"echo non-guard-yml-ok"}` → exit 0，输出 `non-guard-yml-ok`。

### gh CLI 别名表 yml 化（2026-12-03）

- `GhCommandResolver` 的 `SingleLevelGroups`（4）、`ThreeLevelSubGroups`（repo → 4 个子分组）、`CommandAliasMap`（1）、`LongAliasMap`（51 条）、`ShortAliasMap`（6 条）、`ShortOptionMap`（168 条）以及 `GitHubToolHandlers.Api` 的 `GitHubApiTopSegments`（21）→ `resources/tools/gh_cli.yml` + `GhAliasData`（gh，`JoinCode.Gh.gh_cli.yml`）。
- yml 由 `.xxx/tools/gen_gh_cli_yml.py` 从 `git show HEAD:` 原始 C# 表生成，避免手抄偏差；加载器校验别名 kind 合法、FixedValue 必须带 value、短选项必须是单字符、键重复/空表一律 fail-closed。
- `GhCommandResolver` 内的私有 `AliasKind` / `GhCliAlias` / 三个别名组记录迁移为 `GhAliasKind` / `GhAliasSpec`（GhAliasData.cs），消费方仅改为查表。
- **保留不迁**：`KnownGroups`（32 个 `GhGroupEnumConstants` 编译期常量，与 `GhGroup` 枚举同源，迁 yml 会丢失类型一致性；同 `ToolHypergraphPresets` 的判定）。`s_shortOptionRules`（含 `Func` 谓词，属匹配逻辑）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `gh_cli.yml`（4/4/1/51/6/168/21）+ `GhAliasData` | `GhCommandResolver.Resolve`、`GhArgsBinder` 长/短选项绑定、`GhSubCommand` 单级命令判定、`GitHubToolHandlers.Api.UndoMsysPathConversion` | ✅ | ✅ 见下 |

真机验收（真实构建产物）：

1. yml 由 HEAD 源自动生成：`three=4 command_aliases=1 long=51 short=6 short_options=168 api=21`。
2. `gh` 编译 0 警告 0 错误；Gh.Tests 全量 **812** 通过（覆盖长短选项别名、短选项歧义、三级子命令、单级命令行为），证明数据迁移未改变行为。
3. 新增 `GhAliasDataTests` 3 条（规模断言 + FixedValue 缺 value + 未知 kind fail-closed）全绿。
4. 真机 `jcc.exe gh --help` 输出完整 32 个分组与用法（单级命令判定走 yml 表）。

### A10 native_tui 主参数映射 yml 化（2026-12-03）

- `PrimaryInputMap` 的 12 条工具映射 → `native_tui/resources/primary_input.yml` + `PrimaryInputData`（NativeTui.Core，`NativeTui.Core.primary_input.yml`）。
- 关键约束：`native_tui` 是**可整体搬离仓库独立编译**的独立构建域（`native_tui/Directory.Build.props` 完全遮蔽根 props，`RepoRoot` 指向自身），因此 yml 放在 `native_tui/resources/`，加载器用 YamlDotNet NuGet（版本在本地 csproj 声明 18.1.2）直接解析 RepresentationModel，**不新增任何 ProjectReference**，渲染框架的项目级零依赖保持不变。
- 工具名按“小写 + 去下划线/连字符”归一后建表；归一后重复、缺 `primary_inputs`、非法序列一律 fail-closed。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `primary_input.yml`（12 条）+ `PrimaryInputData` + NuGet/EmbeddedResource | `PrimaryInputMap.Supports/LabelOf/ExtractFromArgs` | ✅ | ✅ 见下 |

真机验收：

1. `NativeTui.Core`、`NativeTui.Host`、`jcc` 编译 0 警告 0 错误。
2. NativeTui.Tests 全量 **3407** 通过（含原有 13 条主参数行为测试 + 新增 3 条 yml 契约测试）。
3. 真机 `jcc.exe --version` → `JoinCode v1.0.0.0 / .NET 10.0.9`。

