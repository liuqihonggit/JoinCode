# TASK235 — 彻底全量 YAML 化：剩余可调常量 + 全部生产时长字面量（TimeSpan / Delay）

- 状态：已完成（2026-12-15）
- 关联：[ADR 0213 §9](../adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[TASK234](TASK234-native域可调常量收口与死常量清理.md)、[TASK233](TASK233-参数口径修正与常量分类台账门禁.md)
- 起点：main `9f36592fa`（PR #1033 合并后）

## 1. 背景（「大头已迁完」之后的真实欠账）

TASK232–234 已把**声明式常量**（`const`）与开关/阈值收进 YAML：335 参数 + 73 TUI 参数 + 10 开关 + 6 阈值；数值常量台账 511 项。但「所有开关超参数进 YAML」仍有三种逃逸形态：

1. **剩余可调 `const`** 被笼统归入 `internal`（IO 令牌消耗、搜索 top_k/过采样、PDF 渲染质量、搜索提供方优先级、重试退避等）；
2. **`static readonly TimeSpan` 字段**（74 处）从未被 `const` 台账覆盖（不是 `const`）；
3. **内联时长字面量**：生产代码中 408 处 `TimeSpan.From*(数字)` + 43 处 `Task.Delay(数字)` / `CancelAfter(数字)`，完全不经过 YAML（ADR 0213 §7 曾把 TimeSpan 字面量划在口径外，这是本轮要推翻的边界）。

## 2. 实施

1. **`FeatureFlagCatalog` 增加时长读取**：`GetTimeSpan(key)` = `TimeSpan.FromMilliseconds(GetLong(key))`；YAML 中时长参数统一 `type: long`、单位毫秒、key 以 `Ms` 结尾（`/doctor` 的 `FormatThreshold` 自动显示 `N ms`）。
2. **剩余可调 const 迁入主目录（33 项）**：`IOThrottleOptions` 令牌消耗 3、`SearchConfig.DefaultTopK/OversampleFactor` 2、事件消费预览行数 2、`HistorySeeder.ScanSessions`、`ContextLayer` 摘要长度 2、`PdfPageRenderer` 宽/高/JPEG 质量 3、`PollConfig.DefaultBackoffMultiplier`、`ChunkPlanner.AutoChunkTarget`、`InteractiveHandler.GracePeriodMs`（原 lambda 内局部 const 改 `var`）、`SemanticSearchReranker` 图谱加权 3、`EditDiagnosticBuilder.SimilarSnippetContextLines`、`QuadtreeRenderer.BaseStrokeWidth`、gh 日志过滤 2、`CrossProcessSelftest` 2、`FireAndForgetTracker.CleanupRetain`、7 个搜索提供方 `DefaultPriority`。类级声明仍为 `static readonly` + `// yaml默认`，局部 const 改 `var` 读取。
3. **全部生产时长字面量迁入 YAML（450 项主目录 + 3 项 TUI + 4 项计算基数）**：
   - 可达工程（176 个）内 237 个文件、450 处 `TimeSpan.From*` 与 `Task.Delay`/`CancelAfter` 字面量脚本化替换为 `FeatureFlagCatalog.GetTimeSpan("key")`（另有 1 处文案示例字符串误伤已回退）；`Task.Delay(N, ct)` 直接换成 `Task.Delay(TimeSpan, ct)` 重载。
   - key 由「类名.语义后缀Ms」生成：赋值目标/属性名优先（`PortCheckTimeout`、`SearchTtl`、`AuthorizationTimeout`），否则按 API 语义（`WaitTimeout`、`LinkedTimeout`、`RegexTimeout`、`AcquireTimeout`、`DisposeTimeout`）或比较阈值（`retryAfterThreshold`）；全局重名自动 `2`/`3` 后缀。
   - 4 处「字面量基数 + 计算公式」一并参数化：`AttentionFatigueDetector.CumulativeWindowMs`（`365*10` 天）、`RemoteAgentTask.BackoffBaseMs`（500ms）、`WorkflowTaskExecutor.BackoffBaseMs`（200ms）、`BackpressureWriter.BackoffBaseMs`（100ms）。
   - 误伤修复：`PluginErrors` 错误提示文案内的 `TimeSpan.FromSeconds(5)` 示例字符串被正则命中，已回退并删除对应 YAML 项。
   - `NativeTui.Core` 3 处时长字面量进 `tui_params.yml`（76 项），用 `TimeSpan.FromMilliseconds(TuiParams.GetLong(...))` 保持零项目依赖。
   - 24+ 个工程补 `global using JoinCode.Abstractions.Configuration.FeatureFlags;`（ADR 0010：using 只在 GlobalUsings.cs）。
4. **门禁增强**：`Verify-FeatureFlagCatalog.py` 新增 `verify_time_literals()`——生产代码裸写 `TimeSpan.From*(数字)` / `Task.Delay(数字)` / `CancelAfter(数字)` 直接 FAIL；15 个文件白名单（10 个独立 CLI 工具节点 + 4 个上游原语程序集 = 依赖边界拿不到目录；`PluginErrors.cs` 为文案示例字符串）。
5. **台账同步**：33 个已迁移 const 由 `Verify-ConstClassification.py --write` 清过期；剩余 478 项（compiletime=178 / local=19 / unreachable=21 / internal=260，均为协议码、Win32 魔数、算法结构、布局契约、单位换算等非运行时可调项）。
6. **单测**：`FeatureFlagCatalogParametersTests` 增加 `GetTimeSpan` 默认值抽样（2 秒 / 3650 天）与未知 key 抛错 2 项。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 剩余可调 const 进 YAML | 33 项 parameters + GlobalUsings | 33 处声明 | ✅ | ✅ 门禁 `822 参数`；slnx 编译 0/0 |
| 时长字面量全量进 YAML | `GetTimeSpan`；450 主目录 + 4 计算基数 + 3 TUI | 237 文件 451 处 + 4 处 | ✅ | ✅ 门禁 `822 参数 / 76 TUI 参数`；remaining 仅白名单 |
| 裸写时长不再新增 | `verify_time_literals()` + 15 文件白名单 | `Verify-FeatureFlagCatalog.py` | ✅ | ✅ 正向 2.95s OK；负向在可达工程写 `TimeSpan.FromSeconds(5)` 判红 1 处，删除后恢复 OK |
| 常量台账同步 | `--write` 清 33 条过期 | `const-classification-ledger.json` | ✅ | ✅ 门禁 `478 项在册（compiletime=178 / local=19 / unreachable=21 / internal=260）` |
| 全量编译 | slnx + 4 个 native 工程 | — | ✅ | ✅ slnx 0 警告 0 错误（47s 增量）；NativeTui.Core/Host、NativeGui.Core/Host 各 0/0 |
| 行为回归 | 相关测试工程 | — | ✅ | ✅ Abs.Core FeatureFlags 26、Composition Doctor 10、Host Doctor 4、NativeTui 3468、NativeGui.Core 438、NativeGui.Host 68 全绿 |

## 4. 测试与未验证路径

- 未验证路径：
  - 白名单 15 文件仍含 27 行裸写时长（依赖边界：10 个独立 CLI 工具节点 / 4 个上游原语程序集；1 处文案示例字符串），无 YAML 入口，与 TASK232/234 边界一致。
  - 182 处「非字面量」`TimeSpan.From*(变量/计算)` 未逐处迁移：绝大多数已读取上游配置对象（如 `_options.RequestTimeoutSeconds`、`config.SessionTimeoutMinutes`）；纯算法公式（指数退避 `Math.Pow(2, retry)`、`Math.Clamp` 上下界）保留表达式本身，只把基数参数化。
  - 非时长的内联数值字面量（如 `MaxTokens=4096`、分页大小、数组容量）仍按原状：其中一部分已在此前迁移为命名常量/参数，剩余为协议/算法/布局结构值。
  - 新参数默认值由原字面量脚本换算为毫秒（`// yaml默认` 保留在原声明行）；未逐项做行为回归，依赖 4014 项测试套件与编译期类型检查。
  - GUI 宿主 `/doctor` 未实测（沿用前序边界）。

## 5. 决策记录

见 ADR 0213 §9 的 Auto Decision。
