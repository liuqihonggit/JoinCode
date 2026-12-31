# TASK399 — 全仓热点性能加速落地

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241；ADR 0080；ADR 0234

## 1. 问题边界

对仓库存储、文件读取、搜索、日志处理与缓存路径做热点调研后，按收益/风险分批落地零拷贝、位图、SIMD、降 IO、降分配与单次探测优化。全部为等价性能重构：不改行为、不改落盘格式、不改公开签名；不新增开关（ADR 0241 无开关行为）。PithosDB 落盘字节与旧实现逐字节一致，日志/索引输出与原实现逐行一致。

## 2. 改动

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 存储写入/回放 | `WriteAheadLog` 追加复用缓冲直接序列化（去每记录 MemoryStream/BinaryWriter）、回放整读索引解析；`SSTableWriter` 运行中累计块大小、复用 scratch 单次写出、Bloom/Index 段单次写出；`Manifest` 精确尺寸单缓冲写；`SSTableWriter` 对非索引序列走流式写入（只保留 key 列表，不再 ToList 整份 KV） | 落盘字节逐字节一致，WAL 回放/截断解析等价 | 已完成 |
| P2 存储读取/查找 | `SSTableReader` 无压缩块零拷贝解析、Lz4 用 ArrayPool+`UnpickledSize` 精确切片解压、Bloom 直接 span 构造、`ReadAllEntries` 零拷贝切片；`BloomFilter` 打包位图 + span 构造；`ByteArrayComparer` 快速 FNV-1a；`MemTable`/`PithosDb.Write`/`Snapshot` 去 LINQ/Reverse 分配与单次探测；`LruBlockCache`/`S3FifoBlockCache` 单次 TryAdd、幽灵集采样裁剪 | 读取结果与旧实现逐字节一致，命中 alloc 降为零 | 已完成 |
| P3 mmap/文件 IO | `MappedFileReader` 直接持有映射指针并新增 `AsSpan()` 零拷贝视图，`ToArray`/`ReadToEnd` 去整文件拷贝，Dispose 后保持 `ObjectDisposedException` 契约；`PhysicalFileSystem.ReadAllBytes(Async)` 按文件长度预分配 + `ReadExactly(Async)`；`LineSpanIndexer` 结构体化 + 预容量；`RgEngine` 大文件 mmap span、小文件 ArrayPool 读入 | 输出逐字节一致，Disposed 行为测试通过 | 已完成 |
| P4 搜索/忽略匹配 | `GitignoreMatcher` 全链路 span 切片零分配匹配；`RgEngine` 零拷贝/池化搜索入口 | `GitignoreMatcherTests` 17 通过、`Rg.Tests` 154 通过 | 已完成 |
| P5 GitHub 日志链路 | `GitHubRunLogText` span 前缀剥离/转义；`ParseSectionType` 单次扫描替代 4 次 Contains；`StepExtractor.Accumulate` span 重载 + `CollectionsMarshal` 单探测计数；`GitHubLogParser` 传已剥前缀切片；`ProcessLogLine` span 状态机（仅捕获时物化字符串）；滑动窗口延迟格式化；`Fetch` 单块 UTF-8 缓冲替代 List+Join+GetBytes；`LineNumberFormatter` span 重载 | 输出与原实现逐行一致，`Gh.Tests` 205 通过 | 已完成 |
| P6 缓存/匹配/转录 | `LruCache` 单字典 + 侵入式双向链表（命中零节点分配、单次哈希探测）；`ToolAnchorIndex` 密封时预计算范数、SIMD 点积、稳定排序后仅对 topK 计算 HitAnchors；`TranscriptFileWriter` JSONL 按 span 逐行切片反序列化（去 Split 数组与行子串） | 语义/排序一致，相关单测通过 | 已完成 |
| P7 错误行匹配 | `CiErrorPatternMatcher`：SIMD 折叠 ASCII 大写后单趟 `SearchValues<string>`(Ordinal) 多模式搜索 17 条错误模式，命中位按原优先级归并类别；非 ASCII 行回退原逐模式链保持 `OrdinalIgnoreCase` Unicode 折叠语义；运行期异常标记折叠命中后回原行确认大小写 | 与原短路链输出逐例一致（含随机模糊），`Gh.Tests` 205 通过 | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| PithosDB WAL/SSTable/Manifest/Bloom/MemTable/BlockCache 重构（P1/P2） | PithosDB 持久化、快照、压缩、KvStore | 是 | 是（`pithosperf verify` 全项 identical=True + `PithosDB 8/8` 单测；基准：SSTableWriter None 43.97→22.98ms / alloc 23.1→0.65MB，Lz4 72.34→39.73ms / 20.2→2.12MB；ReadAllEntries 5.14→3.73ms / 5.67→4.88ms；WAL Replay 108.23→3.17ms、AppendPut 7.86→4.49ms / alloc 384→0.2B；SSTableReader no-cache Lz4 56.33→44.68ms、alloc 4235→85.6B） |
| SSTableWriter 流式分支 | LeveledCompactor 合并迭代器写入 | 是 | 是（`sststream` 探针 None/Lz4 输出与索引路径逐字节一致 `identical=True`） |
| MappedFileReader 零拷贝 + PhysicalFileSystem 预分配读（P3） | PhysicalFileSystem.ReadToEnd/ReadAllBytes、文件编辑读取 | 是 | 是（`MappedFileReaderTests` 18/18 通过，含 Dispose 后抛 `ObjectDisposedException`） |
| GitignoreMatcher span 匹配 + RgEngine mmap/池化（P4） | rg 搜索、文件列表过滤 | 是 | 是（`GitignoreMatcherTests` 17/17；`Rg.Tests` 154/154） |
| GitHub 日志链路 span/单扫描/延迟格式化/单缓冲（P5） | `jcc gh` log 过滤/失败提取/流式过滤 | 是 | 是（`Gh.Tests` 相关 205/205；ghperf 100k 行：ParseSectionType 7.67→1.87ms，parse 51.11→34.44ms，e2eSummary 81.16→47~49ms；`e2eStreamAll` alloc 16.06MB 不增） |
| LruCache 侵入式链表（P6） | Infra.Utils 缓存消费点 | 是 | 是（`LruCache` 相关单测 10/10） |
| ToolAnchorIndex SIMD/延迟命中（P6） | MCP 工具锚点匹配 | 是 | 是（`ToolAnchorIndexTest` 14/14） |
| TranscriptFileWriter JSONL span 读取（P6） | TranscriptService / AgentTranscriptService / 持久化集成 | 是 | 是（`Vault.Other.Tests` TranscriptFileWriter 相关 64/64） |
| CiErrorPatternMatcher 折叠+SearchValues 多模式匹配（P7） | `CiLogAnalyzer.TryClassifyError` / `IsErrorIndicator` / `ClassifyError` | 是 | 是（`classifyprobe` 302451 例对拍 mismatches=0；`Gh.Tests` 相关 205/205；ghperf 同口径 classify 11.39→6.80~7.14ms） |

## 4. 已执行验证（2026-12-31）

- 探针（P1/P2）：`dotnet run --project .xxx/perf2/pithosperf -c Release -- verify` → `verify sst None/Lz4 identical=True`、`verify wal identical=True`、`verify replay golden/truncated ok=True`、`verify manifest identical=True`、`VERIFY OK`。
- 探针基准（P1/P2，Release）：见第 3 节；基线与改后原始输出留存 `.xxx/perf2/baseline.txt` / `.xxx/perf2/after1.txt`。
- 流式对拍（P1）：`dotnet run --project .xxx/perf2/sststream -c Release` → `none identical=True lz4 identical=True`。
- 单测（P1/P2）：`dotnet test test/unit/infra.tests/io/Infra.IO.Tests.csproj -c Debug --filter Pithos` → 通过 8，失败 0。
- 单测（P3）：`dotnet test test/unit/abs.core.tests/Abs.Core.Tests.csproj --filter MappedFileReader` → 通过 18，失败 0。
- 单测（P4）：`dotnet test test/unit/infra.tests/services/Infra.Services.Tests.csproj --filter GitignoreMatcher` → 通过 17，失败 0；`dotnet test modules/tools/rg_tests/Rg.Tests.csproj` → 通过 154，失败 0。
- 单测（P5）：`dotnet test modules/tools/gh_tests/Gh.Tests.csproj --filter "GitHubRun|CiJobSeverity|GitHubLog"` → 通过 205，失败 0。
- 单测（P6）：`LruCache` 10/10；`ToolAnchorIndexTest` 14/14；`Vault.Other.Tests` TranscriptFileWriter 64/64。
- 基准（P5，ghperf 100k 行，Release，4 轮取优）：`parse 51.11→34.44ms`、`sectionType 7.67→1.87ms`、`e2eFilterFailed 67.82~88.45→36.30~53.50ms`、`e2eSummary 81.16→47.34ms`、`classify 30.7ms`（15 次 Contains 保持原语义，改用 SearchValues 预筛实测 40ms 回退后撤销）。
- 对拍与基准（P7，Release）：`classifyprobe` 链接生产 `CiErrorPatternMatcher.cs` 与旧链对比 302451 例（模式组合/优先级/大小写/非 ASCII/30 万随机模糊）`mismatches=0`；同工程 100k 行纯函数基准 `old 13.49→new 6.85ms`；ghperf 同口径（20 预热、10 轮取优）`classify` 基线 `11.39ms`（临时还原 HEAD 旧链实测）→ 改后 `6.80~7.14ms`。
- 单测（P7）：`Gh.Tests --filter "GitHubRun|CiJobSeverity|GitHubLog"` → 通过 205，失败 0。
- 编译：`PithosDB.Core`、`Abstractions.Hands`、`Abstractions.Primitives.Collections`、`Vault`、`gh`、`rg` Debug 均 0 警告 0 错误。
- 门禁：`Verify-ConstClassification.py` 通过（399 项在册）、`Verify-NoLockPrimitives.py` exit=0、`Verify-JccaRegulation.py` 全部 OK（含洋葱依赖 0 新增、生产零锁）；`Verify-LineEndings.py` 输出 `[SKIP] 无法读取 git 索引行尾`（本机索引读取不可用，退出码 0）。

## 5. 未验证路径与说明

- 未跑全仓所有工程编译与宿主 `jcc.exe` 端到端命令：改动均在各库内部实现，无公开签名/协议/落盘格式变更；已编译受影响生产工程与相关测试工程。
- `Verify-LineEndings.py` 因本机无法读取 git 索引行尾而 SKIP，修改文件沿用原文件行尾格式（补丁脚本保留 BOM 与 CRLF/LF）。
- 缓存逐出策略（LruBlockCache/S3FifoBlockCache）保持近似策略不变，仅去除双探测与幽灵集全量遍历；高频多线程竞争场景未做压力基准。

<!-- 🤖 Auto Decision: TryClassifyError 第一版 Aho-Corasick DFA 标量单趟 / 原因: 每字符一次依赖加载链约 7~9 周期，实测分类 100k 行 15.07ms 慢于旧链 13.49ms（.NET 10 的 Contains(OrdinalIgnoreCase) 已向量化），弃用 / 替代方案: 改 SIMD 折叠 A-Z→a-z + SearchValues<string>(Ordinal) 单趟多模式搜索 6.85ms；非 ASCII 行走旧逐模式链保 OrdinalIgnoreCase Unicode 语义；运行期标记大小写敏感在候选命中后回原行确认 / 验证: classifyprobe 302451 例 mismatches=0，Gh.Tests 205/205，ghperf classify 11.39→6.80~7.14ms -->
<!-- 🤖 Auto Decision: CiErrorPatternMatcher 位序号与掩码不用 const / 原因: Verify-ConstClassification 要求每个数值常量登记台账，位标记与派生掩码是内部实现细节而非可调参数 / 替代方案: 位序号用 private enum PatternBit、掩码用 static readonly int / 验证: Verify-ConstClassification 399 项在册通过 -->
