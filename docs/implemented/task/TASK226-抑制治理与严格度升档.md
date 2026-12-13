# TASK226：抑制治理、严格度升档与编译成本归因

- 日期：2026-12-13
- 关联：ADR 0208（抑制治理、严格度棘轮与编译成本归因）、ADR 0205、ADR 0206、ADR 0207

## 1. 目标

用户提出的五件事：

1. 打开 `Directory.Build.props` 与 csproj 里的所有抑制，量大则逐渐改，并汇报
2. 警告改严格错误
3. 证实分析器是否拖慢编译（有开关可做 A/B）
4. 增加并行能力
5. 自己处理规则 Id 重号

## 2. 抑制审计结果

工具：`non_deliverables_tools/scripts/Verify-WarningSuppression.py`

```
抑制总数 2513 处
  NoWarn（项目级整体关闭）        454 处
  #pragma（文件级点豁免）         279 处
  SuppressMessage（成员级点豁免） 1780 处
反向强制开启 CS1591 的库项目      77 个
```

按载体分层后的分级：

| 分级 | 数量 | 主要内容 |
|------|------|----------|
| DEBT（项目级整体关，真欠账） | 271 | JCC3007(62) / JCC3010(56) / JCC3011(55) / JCC3012(55) / JCC9001(17) + 16 条小额 |
| FIX（掩盖真实工程问题） | 101 | NU5104(42) / RS2007(8) / CS1591(7) / CS0618(7) 等 |
| KEEP（刻意决定） | 约 2100 | JCC11003 的 1745 处 SuppressMessage + AOT 裁剪 IL2026/IL3050 |
| REVIEW | 7 | IDE 风格 / CA2255 |

**关键判断**：`JCC11003` 的 1745 处 SuppressMessage 不是欠账——该规则描述明确把 `[SuppressMessage]` 作为合法出口（「仅在反射/延迟初始化等确需边界抑制时使用，并注释说明原因」）。若统一清零等于废掉这条规则。这也说明审计必须先按载体分层，否则会把「规则设计好的出口」误判成「欠账」。

## 3. 本轮实际改动

### 3.1 抑制收拢（62 → 2）

`JCC3007/3010/3011/3012` 原先在 62 个 csproj 各写一遍 `$(NoWarn);JCC3007;JCC3010;JCC3011;JCC3012`。收拢到：

- `modules/Directory.Build.props`（`.TESTS` 项目 + `.TESTING.` 命名的测试辅助项目）
- `test/Directory.Build.props`（test/ 下全部项目）

保留各项目 NoWarn 里的其他 code（如 `CS0618`、`JCC9001`、`NU1701`），只摘掉这 4 个。

验证边界：`modules/storage/vault_testing_common/Vault.Testing.Common.csproj` 名字不含 `.TESTS` 但 `ProjectType=test`，主条件不覆盖，已补 `.TESTING.` 命名条件，且确认其源码无 `Task.Delay`。

### 3.2 严格度升档

| 规则 | 原档 | 新档 | 依据 |
|------|------|------|------|
| JCC12001/12006/12008/12013 | warning / suggestion | error | 架构契约污染下游，必须硬阻断；JCC12006 存量已清 |
| JCC12007 | suggestion | suggestion | **属性传递机制缺陷**，见 §3.5 |
| JCC10011 | warning | error | 公开 API 禁元组，存量已清零 |
| JCC6801/6802/6803 | suggestion | error | 纯语法，报错即运行期真会出错 |
| JCC6020/6021/6022/6023 | suggestion | error | 语义等价、替换机械 |
| JCC9401/9402/9403 | suggestion | suggestion | **实测 104 处误报，见 §3.4** |
| JCC6031 | suggestion | suggestion | 选举/限流/计时存在合法每轮取时场景 |

同时删除 `WarningsNotAsErrors=JCC3021`（裸 `_ = Task.Run` 无 Dispose 守卫、异常静默丢失）。

**重要机制发现**：`TreatWarningsAsErrors=true` 会让 `severity = warning` 等价于 error。所以「保留 warning 作为观察档」在本仓库**无效**——观察档只能用 `suggestion`（IDE 可见、build 静默）。ADR 0205 里「升 warning」的表述需要按此理解。

### 3.3 升档实测：从 290 个错误收敛到 0

首轮 `-t:Rebuild` 报 290 个错误，分布为 JCC12006(264) / JCC12007(8) / JCC9403(8) / JCC9402(4) / JCC6031(4) / JCC6801(2)。

**94% 是项目配置缺失，不是代码问题。** 修复过程暴露了一个方法论错误：

第一轮只补了报错的 2 个项目 → 编译推进后又浮现 19 个项目 → 再补后仍有遗漏。原因是增量编译的依赖链逐层推进，每次只暴露当前能编译到的项目。

**改用全量静态扫描一次补齐**（`扫描所有 csproj + 正则检测 public 顶层类型`），共补 **89 个项目的 `JccApiVisibility=public`**，才收敛。

**教训**：这类「默认值与现实脱节」的规则，不能靠跑编译逐个打地鼠——应先做全量静态扫描。

### 3.4 所有权流整组误报（原判断被推翻）

`OwnershipFlow` 组实测报 104 处，逐一核对**全部是误报**：

```csharp
// JCC9401（78 处，集中在两个测试项目）—— 传参是借用，不是转移释放责任
using var tracker = new ActivityTracker();
var ctx = new FileContext(tracker);

// JCC9402/9403（AsyncLock 12 处）—— 共享引用被当成第二个所有者
var handle = new ChildActorHandle(...);
_children[workerId] = handle;   // 注册进字典，容器统一释放
await handle.StartAsync(...);   // 9403 误报
return handle;                   // 9402 误报
```

**我曾判断「9401 判定条件明确（using 变量外泄 = 必然双重释放），应第一个升 error」，这个判断是错的。** 规则无法区分「把引用交给构造函数持有」与「转移释放责任」，而 C# 里前者是绝对主流。

全组退回 `suggestion`。规则保留——`SafeHandle` / 值类型句柄场景仍有效，等加上「拥有者是否唯一」的前置判定再升档。

### 3.5 JCC12007 的属性传递缺陷（机制问题，非配置问题）

`JccAllowInternalsVisibleTo` 设计为「中央默认值 + 项目级追加」，但传递链路断了：

| 检查点 | 实际值 |
|--------|--------|
| 生成的 `GeneratedMSBuildEditorConfig.editorconfig` | `JoinCode.Plugins.Infrastructure;JoinCode.Brain` ✓ |
| 分析器 `GetOptions(tree)` 读到 | `JoinCode.Plugins.Infrastructure` ✗ |
| 分析器 `GlobalOptions` 读到 | `JoinCode.Plugins.Infrastructure` ✗ |

清空 `artifacts/obj/Brain.Cache` 重建后依然如此，排除增量缓存；`ArchitectureDomainCatalog.SplitList` 已确认支持 `;` 与 `,`。定位方法是临时把读到的值拼进诊断消息（`(分析器读到的登记值: '...')`），一次编译即可确认。

**处理**：57 个项目的登记配置已补齐并保留，规则退回 `suggestion`。升 `error` 的前置条件：先写一个验证「中央值 + 项目级追加同时可读」的测试。

### 3.6 修掉两处真 bug

升档不是只制造噪音，抓到了两个真实缺陷：

**① `PluginManagerE2ETests.cs:55` —— 测试形同虚设**

```csharp
for (var i = 0; i < 5; i++) {
    tasks.Add(Task.Run(async () => {
        await pm.UnloadPluginAsync($"plugin-{i}");   // Task.Run 延迟执行，全部读到 5
    }));
}
```

5 个任务全部卸载 `plugin-5`，测试本意「并发卸载不同插件」完全没被验证。改为先快照 `pluginIndex`。

**② `MeshTransport.cs:157` —— 脆弱写法**

lambda 捕获 `for` 循环变量 `attempt`。当前 `TransportDiagnostics.Log` 是同步调用所以不会错，但依赖被调方实现保证正确；一旦 `Log` 改成异步队列就会全部读到终值。改为先快照。

另有 2 处 `JCC6021`（`Count() > 0` → `Any()`）同步修复。

### 3.7 性能侧改动

| 改动 | 位置 | 依据 |
|------|------|------|
| `EmitCompilerGeneratedFiles` 默认 `true`→`false` | `Directory.Build.props:34` | 全仓曾写出 12,878 个生成 `.cs`、近 400 个 `obj/generated` 目录；文档已记录它导致 `native_tui` 报 `CS0111` 假错误 |
| 删除 `<BuildInParallel>false</BuildInParallel>` | `modules/Directory.Build.props`、`test/Directory.Build.props` | 该名字是 MSBuild **任务参数**，不是项目属性；全仓无 `$(BuildInParallel)` 消费点，从未关闭任何并行 |
| 删除 `WarningsNotAsErrors` | `Directory.Build.props:17` | 唯一警告逃逸口 |

保留了 `EnableNETAnalyzers=true` / `AnalysisLevel=latest` / `EnforceCodeStyleInBuild=true`：这是质量基线，要快就走 `build/build.ps1 -Mode Fast`。

## 4. 编译耗时实验：结论是「本机测不准」

### 4.1 方法

同一 solution、`-t:Rebuild` 全量、切换 `-p:JccAnalyzers` / `-p:EnableNETAnalyzers` / `-p:EnforceCodeStyleInBuild`。共三轮 13 次全量编译。

### 4.2 失败记录一：首组冷启动

```
off-all        269s   ← 首组，VBCSCompiler 未预热
jcc-on-net-off 172s
jcc-off-net-on 241s
both-on        290s
```

直接读会得出「全关比只开自研分析器更慢」的荒谬结论。加预热后重跑。

### 4.3 失败记录二：同配置波动达一个数量级

```
warmup 150s | off-all 225s | both-on 160s | jcc-only 211s | net-only 172s | off-all-retest 223s
```

`off-all` 与 `off-all-retest` **同配置同参数**，墙钟 225s vs 223s（一致），但 MSBuild 累计任务耗时：

| 指标 | off-all | off-all-retest | 偏差 |
|------|---------|----------------|------|
| Csc 累计 | 391,342 ms | 315,870 ms | −19% |
| GenerateMSBuildEditorConfig | 912 ms | 12,110 ms | **+1228%** |
| Copy（含 warmup 极值） | 96,624 ms | 186,356 ms | **+93%** |

根因：226 个项目 Rebuild 写大量文件，实时防护扫描与文件缓存状态主导测量。**噪声底大于待测量**。

### 4.4 可用的结论

反证成立：全关与全开的 Csc 累计差异落在噪声带内且方向不一致（−19%~+23%）。若分析器是编译耗时主导因素，全关应稳定显著更快——实测没有。

结合 `build/build.ps1` 的既有实践（Fast 模式保留 `JccAnalyzers=true`，只关 `EnableNETAnalyzers`/`AnalysisLevel`/`EmitCompilerGeneratedFiles`），判定：

- 自研分析器不是瓶颈；
- 可压缩的成本在 IO：生成文件写盘、引用解析、每项目 EditorConfig 生成。

**若要定量，必须换干净环境（关实时防护、固定电源模式、独立磁盘）或改用 CPU 采样 profiler。本机数据只可用于结构性判断。** 实验脚本保留在 `.xxx/perf/`（已 gitignore）。

## 5. 规则 Id 唯一性

工具：`non_deliverables_tools/scripts/Verify-AnalyzerRuleIds.py`（退出码非 0 表示有重号）。

```
规则总数 116 / 唯一 Id 116 / 无重号
```

历史重号 `JCC9305`（局部变量泄漏 与 Actor fire-and-forget 共用）已在上一轮修复为 `JCC9309`。

遗留：**号段交叉**（AotSafety 横跨 JCC1001..9312，与 Concurrency 3001..9309 重叠）。不重排存量号——会让 279 处 pragma + 1745 处 SuppressMessage + editorconfig 档位全部失效。改为纪律：**新规则必须开新号段**（已有先例 ClassicPitfalls 6801-6803、LinqIdioms 6020-6023、OwnershipFlow 9401-9403）。

## 6. 验收

```
$ dotnet build build/sln/JoinCode.slnx -v:minimal
已成功生成。
    0 个警告
    0 个错误
已用时间 00:01:19.15

$ dotnet test modules/generators/aot_safety_tests/AotSafety.Tests.csproj
已通过! - 失败: 0，通过: 328，已跳过: 0，总计: 328
```

`Verify-AnalyzerRuleIds.py`：116 条规则 / 116 个唯一 Id / 无重号（退出码 0）。

**收敛过程**（每轮编译都真实执行，非推理）：

```
290 错误  ← 首轮 Rebuild，94% 是配置缺失 + 误报
  2 错误  ← 补 2 个项目可见性 + 中央 IVT 登记
  1 错误  ← 项目级 IVT 覆盖中央值（改为追加式）
 14 错误  ← GlobalOptions / GetOptions 均读不到项目级追加 → JCC12007 退档
 49 错误  ← JCC9401 在测试项目 78 处误报 → 全组退档
  3 错误  ← 剩 1 处 JCC6021 + 2 处 JCC6801
  0 错误  ← 修完 3 处
```

## 7. 未验证 / 遗留

- **`JCC9001`（直连 File IO）17 个项目项目级关闭**：真实欠账，需专项改造为 `IFileSystem` 注入。
- **`JCC3007/3010/3011/3012` 已收拢未清零**：52 个测试项目仍有 `Task.Delay` 盲等，需改 `FakeTimeProvider.Advance()`。
- **16 条小额项目级 NoWarn（各 1-4 处）未逐个降级为 pragma**：清单见审计脚本 DEBT 段。
- **`RS2007` 8 处未收拢**到 `modules/generators/Directory.Build.props`。
- **编译耗时未定量**：本机噪声底大于待测量，需干净环境复测（见 §4）。
- **`JCC12007` 的属性传递链路未修复**：修好后可直接升 error，配置已就位。
- **`JCC9401/9402/9403` 误报率未量化**：退档后未统计 IDE 内噪音量。
- **`JCC12006` 的 89 个 `JccApiVisibility=public` 未逐个评审**：其中 `GitHubClient` 是「设计意图 internal 但代码是 public」，已留 TODO(B6)，真正收紧需要改类型而不是改声明。
- `.xxx/worktrees/` 占 1.1G（3 份历史工作树），不参与构建，未清理。
