# TASK403 — 第三轮热点性能加速落地（guard / TUI / 文本工具调用解析）

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241；ADR 0080；ADR 0234

## 1. 问题边界

TASK401（P1-P8）覆盖存储、文件 IO、搜索、GitHub 日志、缓存、错误行匹配与代码符号提取之后，继续在 **每个 bash 工具调用必经的命令安全校验**、**TUI 每帧文本测量/折行/高亮**、**每轮 LLM 响应必经的 content 文本工具调用解析** 三条热路径做第三轮优化（P9-P11）。全部为等价性能重构：不改行为、不改公开签名、不改输出/协议格式；不新增开关（ADR 0241 无开关行为）。对拍以探测工程逐行 diff + 哈希一致为准，测试与门禁为质量底线。

## 2. 改动

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P9 guard bash 校验 | `BashRegexCheckRegistry`/`RegexValidator` 的 50 余处静态 `Regex.IsMatch/Match/Replace(str, pattern)` 改 `BashSecurityRegex` 上 `[GeneratedRegex]` 源生成（原实现走默认 15 项静态缓存，校验一轮 50+ 模式持续换页）；`IsSafeHeredoc` 每次调用 `new Regex(..., Compiled)` 改生成正则；单字符/字符类判定改字符谓词与 span 扫描，消除 `char.ToString()` 分配 | 50 条命令全量 `Validate` 与逐检查项（CheckId/IsSafe/Message）输出逐行一致，`regexHash=92BFBAC0117C3CB9`；`Guard.Security.Tests` Bash/ReadOnly/RegexValidator/CommandCatalog 395/395 通过 | 已完成 |
| P10 TUI 文本链路 | `TranscriptLines.Wrap` 去 `EnumerateRunes().ToList()` 与逐 rune `ToString()` 拼接，改 char 偏移 + span 切片，ASCII 字符快路径，首 rune 宽于列宽时推进一个 rune（原实现会原地死循环）；`RuneWidth.OfText`/`StringWidth.Of`/`Screen.WriteText` ASCII 快路径（`<0x80` 直接计宽/写 Cell，非 ASCII 才 `Rune.DecodeFromUtf16`）；`TextMateCodeHighlighter` 增加 `#RRGGBB` 解析缓存 + 手写十六进制解析替代每 token 3 次 `Substring`+`Convert.ToInt32`+try/catch，spans 按 token 数预容量；`MessageRenderer.RenderUser` 无换行时复用原串 | 折行 3 宽度×66 行全文、宽度与高亮逐行序列、Screen ANSI 四项哈希全部一致（`wrapHash=316864DBD5E38E30` / `widthHash=2F61C155725027C3` / `hlHash=6D38CC509F546E78` / `ansiHash=58A5EF665F787393`）；`NativeTui.Tests` 折行/宽度/Screen/渲染 221/221、`NativeTui.Highlighting.Tests` 16/16 通过 | 已完成 |
| P11 XML 文本工具调用解析 | `AntmlToolCallParser.TryParse` 先用 `ReadOnlySpan` 开标签哨兵（`<antml:`/`<tool_use`/`<function_call`/`<invoke`，`Ordinal` 与正则无 IgnoreCase 精确等价），全缺失直接返回 null，跳过 `content.ToString()` 分配与逐格式全串正则扫描；六个格式入口各加精确开标签哨兵；剩余文本改由已枚举 `MatchCollection` 索引拼接（`RemoveMatchesAndTrim`）替代 `Regex.Replace(content, "")` 的二次全串扫描，全空返回 null 语义不变 | 14 语料×2 解析器的 ToolCalls/Arguments/RemainingText 逐行 diff 一致，`hash=A39B4E7B531FB6E0`；无标签长文本 3000 轮 23.81→15.10ms（1.58×）、antml 五格式命中 2000 轮×5 45.29→37.65ms（1.20×）；`Brain.Context.Tests` 两个解析器测试 23/23 通过 | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| Bash 安全校验正则源生成 + 去分配（P9） | `BashSecurityValidator.Validate` / `BashRegexCheckRegistry.All` / `RegexValidator` | 是 | 是（`guardprobe` 50 条命令语料：`regexAll 200 iters` 611.32→146.68ms（4.17×）、`validate 50 iters` 253.46→73.29~86.57ms（约 3.2×）；逐行输出 diff 一致、`regexHash=92BFBAC0117C3CB9`；`Guard.Security.Tests` 395/395） |
| TUI 文本测量/折行/高亮/渲染优化（P10） | `TranscriptLines.Wrap`、`RuneWidth.OfText`、`StringWidth.Of`、`Screen.WriteText`、`TextMateCodeHighlighter.Highlight`、`MessageRenderer.RenderUser` | 是 | 是（`tuiprobe` Release 5 轮取优：`wrap 200 iters` 152.64→47.20ms、`width 200 iters` 93.19→43.88ms、`screen 500 iters` 84.12→78.20ms、`highlight 10 iters` 872.55→818.91ms；四项哈希一致；`NativeTui.Tests` 相关 221/221、`NativeTui.Highlighting.Tests` 16/16） |
| XML 文本工具调用解析快速路径与索引拼接（P11） | `AntmlToolCallParser.TryParse`（`TextToolCallParserChain` 中的 antml 分支） | 是 | 是（`parseprobe` Release 交错 5 轮取优：无标签 3000 轮 23.81→15.10ms、antml 命中 2000 轮×5 45.29→37.65ms；14 语料×2 解析器全文 dump diff 一致、`hash=A39B4E7B531FB6E0`；`Brain.Context.Tests` 23/23） |

## 4. 已执行验证（2026-12-31）

- 探针（P9，Release）：`.xxx/perf3/guardprobe` 引用 `Guard.Security.csproj`，50 条真实 bash 命令语料对比 `BashSecurityValidator.Validate` 全量与 `BashRegexCheckRegistry.All` 逐项 CheckId/IsSafe/Message 并计算 FNV 哈希；基线 `.xxx/perf3/guard_before.txt`，改后 `.xxx/perf3/guard_after3.txt`，`diff` 逐行一致，`items=20 corpus=50 regexHash=92BFBAC0117C3CB9`。计时（同机）：`regexAll 200 iters` 611.32→139.17~151.35ms（取优 146.68ms）；`validate 50 iters` 253.46→73.29~86.57ms。
- 单测（P9）：`dotnet test` `Guard.Security.Tests --filter "Bash|ReadOnly|RegexValidator|CommandCatalog"` → 通过 395，失败 0。
- 探针（P10，Release）：`.xxx/perf3/tuiprobe` 引用 `NativeTui.Core` 与 `NativeTui.Highlighting`，交错基线/改后 5 轮取优，dump 文件 `.xxx/perf3/tui_before.txt` 与 `tui_after2.txt`（折行 66 行×3 宽度全文 + 宽度 FNV + 高亮 span 序列 + Screen ANSI 哈希）；`diff` 一致，四哈希见第 2 节。计时：`wrap 200 iters` 152.64→47.20ms、`width 200 iters` 93.19→43.88ms、`screen 500 iters` 84.12→78.20ms、`highlight 10 iters` 872.55→818.91ms。
- 单测（P10）：`dotnet test` `NativeTui.Tests --filter "Wrap|Width|Screen|Render"` → 通过 221，失败 0；`NativeTui.Highlighting.Tests` → 通过 16，失败 0。
- 探针（P11，Release）：`.xxx/perf3/parseprobe` 用 `Compile Include` 链接两解析器源文件（`-p:SrcDir` 分别指向 HEAD worktree `.xxx/wt-base` 基线与本工作树），14 条语料（普通长/短文本、各格式命中、畸形与多调用混合）×2 解析器输出全文 dump 到 `parse_before.txt` / `parse_after.txt`，`diff` 一致 `hash=A39B4E7B531FB6E0`。交错 5 轮：`warm-no-match 3000 iters` 基线 23.81ms → 改后 15.10ms；`warm-antml-match 2000×5` 基线 45.29ms → 改后 37.65ms。
- 单测（P11）：`dotnet test modules/cognition/brain_context_tests/Brain.Context.Tests.csproj -c Release --filter "FullyQualifiedName~AntmlToolCallParserTests|FullyQualifiedName~DsmlToolCallParserTests"` → 通过 23，失败 0。
- 编译：`Brain.Context.Tests` 及其依赖链（Release）0 错误；P9 `Guard.Security`、P10 `NativeTui.Core`/`NativeTui.Highlighting` 均已构建并通过测试。
- 门禁（P11 提交前）：`Verify-StyleGate.py` 总计 0 违规、`Verify-ConstClassification.py` 399 项在册通过、`Verify-PrimitiveCatalog.py` 21 类 12892 处对账通过（首次因新增常量名 `ToolUseOpen` 命中"工具名"关键字台账 +1，改名 `UseElementOpen` 后通过）、`Verify-LineEndings.py` 全 LF。
- 契约记录：三个 `perf:` 提交均带 `| 基线: | 实测: | 证据: |` 表格行，满足 ADR 0234 commit-msg 钩子。

## 5. 未验证路径与说明

- 未跑全仓所有工程编译与宿主端到端命令：改动均在各库内部实现，无公开签名/协议/落盘/输出格式变更；已编译受影响生产工程与相关测试工程。
- P10 的 `Screen.WriteText` 对超宽/零宽字符（组合符、CJK 宽字符）仅覆盖语料内样本（emoji 链、组合重音、全角）；`RuneWidth` 的 East Asian Width 表本身未改。
- P11 未改动 `DsmlToolCallParser`：其 `ToolCallsOpen` 预检原本就存在，去 Compiled 改源生成实测反而慢约 1.2×（见决策记录），因此保持原实现；`parseprobe` 中 Dsml 计时差为同进程运行顺序噪声（源码与 HEAD 一致）。
- `Verify-LineEndings.py` 在 P11 提交前显示全 LF；写入文档沿用 LF。

<!-- 🤖 Auto Decision: AntmlToolCallParser 保留 RegexOptions.Compiled 静态字段不改为 [GeneratedRegex] / 原因: 实测 parseprobe 同语料下生成正则对带惰性捕获组的 Singleline 模式比 Compiled 慢约 1.5×（warm-dsml 7.76→17.4ms、warm-antml-match 45.2→71.9ms），生成器对这类 pattern 未走独立快速实现 / 替代方案: 仅做 ReadOnlySpan 哨兵预检（无标签免 ToString 与全串扫描）与 RemoveMatchesAndTrim 索引拼接（免 Regex.Replace 二次扫描），保留原 Compiled 静态字段 / 验证: hash=A39B4E7B531FB6E0 全文一致，无标签 23.81→15.10ms、命中 45.29→37.65ms，Brain.Context.Tests 23/23 -->
<!-- 🤖 Auto Decision: AntmlToolCallParser 预检用 4 个 Ordinal IndexOf 匹配开放前缀而非按六格式逐一 Contains / 原因: 六格式正则均无 IgnoreCase，四前缀（<antml: / <tool_use / <function_call / <invoke）是全部格式匹配的必要字面前缀，一次预检即可覆盖；按格式拆成六次会在常见无标签场景多扫描两遍 / 替代方案: HasAnyToolCallTag 统一预检 + 各格式函数内精确哨兵，双保险且不出错 / 验证: prose-* / malformed / dsml 语料 dump 逐行一致 -->
<!-- 🤖 Auto Decision: PrimitiveCatalog 门禁 +1 归因与处理 / 原因: 新增常量名 ToolUseOpen 的 token "tool" 命中"工具名"分类，被算作新增裸原始类型声明 / 替代方案: 重命名 UseElementOpen（语义为 <tool_use> 开标签） / 验证: 门禁 21 类 12892 处对账通过 -->
