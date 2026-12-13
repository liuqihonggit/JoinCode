# TASK223 分析器三级开关与经典 C# 错误规则

- 决策依据：[ADR 0205](../adr/engineering_ci_test/0205-analyzer-feature-switches-and-ratchet.md)（用户指令：每个功能一个开关、规则可越来越严格、开关决定分析器是否开）。
- 范围：`modules/generators/aot_safety_generator`、`modules/generators/aot_safety_tests`、`Directory.Build.props`、`.editorconfig`。
- 分支：`w1`。不删文件，归档走 `.xxx/`。

## 1. 任务清单

1. [x] `ProjectContext` 读取 `build_property.JccAnalyzerFeatures`，实现 `IsFeatureEnabled`（fail-open，支持白名单与 `-Id` 排除）。
2. [x] 15 个 `DiagnosticAnalyzer` 入口统一在注册规则前过功能闸。
3. [x] `Directory.Build.props` 增加开关启动诊断（低重要性 Message，binlog 可查）。
4. [x] 新增 `ClassicPitfalls` 功能组与三条纯语法快规则：JCC6801（`for` 循环变量闭包捕获）、JCC6802（循环内 `new Random()`）、JCC6803（`foreach` 内修改被枚举集合）。
5. [x] `.editorconfig` 三条新规则以 `suggestion` 观察档上架。
6. [x] 正/反例测试；编译通过；真机红绿验收（注入违规 → 诊断出现 → 撤销 → 消失）。

### 自主决策（编译通过后记录）

- `AnalyzerFeatureSwitch.Parse` 的纯排除式（`-Id`）语义定为"全部，仅剔除列出的组"：不这么定会变成空白名单、把其他组全关掉，属 fail-closed 反直觉；已由 `FeatureSwitch_Exclusion_DisablesOnlyListed` 真机测试锁定。
- 三条新规则统一放 `suggestion` 观察档而非 `warning`：规则是纯语法粗筛（别名/间接引用可能漏报），先观察存量再逐条升档，符合 ADR 0205 §2.3 棘轮。
- 新规则放进独立 `ClassicPitfalls` 功能组而不是塞进 `Performance`：给用户一个明确的整组开关目标，避免"想关经典错误却要关掉全部性能规则"。

### 踩坑（调用链定位）

首次真机验收时 L1 开关完全无效（ `-ClassicPitfalls` 与白名单输出一致）。根因：`build_property.*` **不会**自动进入 `AnalyzerConfigOptions`，必须在根 `Directory.Build.props:144` 的 `CompilerVisibleProperty` ItemGroup 登记。漏登记时编译不报错、开关静默失效。已补 `JccAnalyzerFeatures` 登记并同步修正 ADR 0205 §2.1。教训：开关类改动必须做真实编译红绿，单元测试（直接调 Parse）证明不了透传链路。

## 2. 规则清单

| Id | 功能组 | 成本等级 | 档位 | 经典错误 |
|----|--------|----------|------|----------|
| JCC6801 | ClassicPitfalls | 纯语法 | suggestion | `for` 循环变量被 lambda 捕获；C# 5 只修了 `foreach`，`for` 仍踩 |
| JCC6802 | ClassicPitfalls | 纯语法 | suggestion | 循环内 `new Random()` 反复用相近种子构造，随机数不随机 |
| JCC6803 | ClassicPitfalls | 语法+符号 | suggestion | `foreach` 体内对被枚举集合 `Add`/`Remove`/`Clear`，运行时 `InvalidOperationException` |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|----------|--------|--------|----------------|
| `ProjectContext.Features` + `IsFeatureEnabled`（白名单 / `-Id` 排除 / `*` / 空=全部） | 全部 15 个分析器入口 | ✅ 13 个标准入口脚本注入闸；PithosDb/Unmanaged 两个非标准入口手工补 CompilationStart 闸 | ✅ 11/11 开关与规则单测通过；真机三种开关组合输出见下 |
| `CompilerVisibleProperty Include="JccAnalyzerFeatures"` | `Directory.Build.props:155` | ✅ 首次漏登记导致 L1 静默失效，补登记后生效 | ✅ 补登记后 `-ClassicPitfalls` 与白名单输出正确分叉 |
| L0 `JccAnalyzers=false` 卸载分析器 | `Directory.Build.props` ItemGroup | ✅ | ✅ `dotnet build ... -p:JccAnalyzers=false -t:Rebuild`：JCC 诊断计数为空（0 条） |
| L1 `-ClassicPitfalls` 关闭该组且其他组仍报 | 分析器 CompilationStart 闸 | ✅ | ✅ 输出仅 `JCC10004 ×6 / JCC1005 ×6 / JCC3021 ×2`，JCC68xx 为 0 |
| L1 白名单 `ClassicPitfalls` 只开该组 | 同上 | ✅ | ✅ 输出仅 `JCC6801 ×2 / JCC6802 ×2 / JCC6803 ×2`，其他 JCC 为 0 |
| L2 `.editorconfig` 四档严格度 | JCC6801/6802/6803 suggestion 上架 | ✅ 仓库 `.editorconfig` 三行 suggestion；fixture 用局部 `.editorconfig` 验证升档 | ✅ JCC6801 改 error → `error JCC6801` + `生成失败` + exit=1；改回 warning → `生成成功` + exit=0 |
| 三条快规则 + 正/反例测试 | `rules/classic_pitfalls/`、`aot_safety_tests/ClassicPitfallsRulesTests.cs` | ✅ 3 条规则 + 3 个入口 | ✅ `dotnet test ... --no-build`：312/312 通过（新增 11 条）；分析器与测试工程编译 0 warning 0 error |
| 红绿验收（注入 → 红 → 撤销 → 绿） | `.xxx/acceptance/switch-fixture/` | ✅ fixture 含三处违规 | ✅ 基线三条全报；关闭/白名单/总开关分叉正确；升档红→回退绿 |

### 真机命令与真实输出（关键帧）

```text
$ dotnet build .xxx/acceptance/switch-fixture/SwitchFixture.csproj -t:Rebuild -v:minimal -p:JccAnalyzerFeatures=-ClassicPitfalls
      6 warning JCC10004
      6 warning JCC1005
      2 warning JCC3021
# JCC68xx: 0 条

$ dotnet build .xxx/acceptance/switch-fixture/SwitchFixture.csproj -t:Rebuild -v:minimal -p:JccAnalyzerFeatures=ClassicPitfalls
      2 warning JCC6801
      2 warning JCC6802
      2 warning JCC6803
# 其他 JCC: 0 条

$ dotnet build .xxx/acceptance/switch-fixture/SwitchFixture.csproj -t:Rebuild -v:minimal -p:JccAnalyzers=false
# 无任何 JCC 诊断

$ dotnet build ... # fixture .editorconfig: JCC6801.severity = error
Violations.cs(10,50): error JCC6801: 在 for 循环内创建的 lambda 捕获了循环变量 'i'...
生成失败。  exit=1

$ dotnet build ... # 改回 severity = warning
Violations.cs(10,50): warning JCC6801: ...
生成成功。  exit=0
```

## 4. 未验证路径

- **IDE 内的实际卡顿改善未量化**：本次只验证了"关闭后不注册节点动作"的代码路径与编译期诊断消失，未做 Visual Studio / Rider 的 analyzer 耗时采样（需图形 IDE 与 dotnet-trace）。L4 预算门禁（analyzer p95 基线脚本）未纳入本次范围，按 ADR 0205 §2.4 留作后续。
- **别名 / 间接引用场景**：JCC6801/6802/6803 为纯语法粗筛，`using` 别名、字段间接引用同一集合等场景会漏报，已在规则 `HelpLinkUri` 注明；属有意的可接受粗筛，待升 error 档前再补语义确认。
- **全仓 259 个项目构建**：本次只编译分析器、分析器测试工程与 fixture，未跑全仓 slnx 构建。

