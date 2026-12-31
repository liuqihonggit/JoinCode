# TASK397 — 媒体与语义检索热点性能加速落地

- 状态：已完成
- 日期：2026-12-31
- 对应条例：ADR 0241；ADR 0080

## 1. 问题边界

对仓库热点做调研后按收益/风险排序五项加速：PNG 编解码（CRC32 逐位、解码逐字节 filter 分支与每行分配）、媒体节点像素核（逐像素标量）、语义检索暴力 ANN（逐条余弦相似度 3 次点积 + List 全量排序）、PithosDB 布隆过滤器（一字节一位 bool[] + yield 迭代器）。均为纯等价性能重构，不改行为、不改对外契约、不改落盘格式，按 ADR 0241 不新增开关。

## 2. 改动

| 批 | 内容 | 提交 | 退出判据 | 状态 |
|---|---|---|---|---|
| P1 PNG CRC32 | BclPng.Crc32 改 slicing-by-8 查表 + Encode 按最终长度预分配并保持 IDAT 取快照时点 | 642d83720 | 编码输出与旧实现逐字节一致，CRC 明显加速 | 已完成 |
| P2 PNG 解码 | Decode 只记 IDAT 偏移（单 IDAT 零拷贝）、RGBA 就地反滤波、RGB 复用行缓冲、Sub SSE2 前缀和 / Up AVX2 整行累加 | 74d01d8d4 | 解码像素与旧实现逐字节一致 | 已完成 |
| P3 媒体像素核 | 新增 MediaPixelOps：screenshot_diff / temporal_stable_contour / DibToImage 的 AVX2 化，轮廓大图按行 Parallel.For | a32c11285 | 与旧标量逐位一致，真机 9 条命令输出逐字节一致 | 已完成 |
| P4 语义检索 | VectorMath.Dot 4 路 Vector256 累加器；BruteForceAnn 平铺快照（按字典引用失效重建）+ 有界小顶堆 + 规模阈值 PLINQ 局部选 top-K 再归并；HnswAnn 同查询复用查询范数 | c1117cedc | 与旧实现得分一致（容差 <= 2e-4），top-K 结果同分按入库序号确定，维度/取消/写入语义一致 | 已完成 |
| P5 布隆过滤器 | BloomFilter 内存换 ulong[] 打包位图 + 去 yield 迭代器，Serialize / bool[] 还原构造保持一字节一位外部形态 | 5b0f8d667 | 位数组逐位一致、探针误判模式一致、SSTable 落盘格式不变 | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| BclPng 编码 CRC32 slicing-by-8 + 预分配（642d83720） | jcc-tool-media 图片编解码命令 | 是 | 是（perfcheck 对拍 + 真机 9 条命令输出 9/9 IDENTICAL + 1920x1080 encode 10.45->5.07ms） |
| BclPng 解码重构（74d01d8d4） | jcc-tool-media 图片解码/缩放/裁剪命令 | 是 | 是（perfcheck 对拍 + 真机 9 条命令 9/9 IDENTICAL + decode filter0 20.93->4.29ms、mixed 26.24->9.17ms） |
| MediaPixelOps 三个像素核（a32c11285） | screenshot_diff / temporal_stable_contour / dib_to_image 命令 | 是 | 是（perfcheck 72/147/7 组全等 + 真机 9 条命令 9/9 IDENTICAL + 1920x1080 diff 9.58~10.34->1.24~1.78ms、temporal 5 帧 28.47->2.43ms、DIB 5.35->2.15ms） |
| VectorMath.Dot + BruteForceAnn + HnswAnn 距离优化（c1117cedc） | EmbeddingIndex.SearchAsync / HnswAnn 搜索 | 是 | 是（annprobe 960 组小规模 + 大规模并行路径对拍 failures=0；code_index_tests 全量 791 通过；10K×384 topK10 4.9~8.6->0.74~1.32ms，50K×384 40~55->3.7~8.5ms） |
| BloomFilter 打包位图（5b0f8d667） | SSTableReader.MightContain / SSTableWriter 写布隆段 | 是 | 是（pithosprobe 9 组配置逐位与探测行为一致 failures=0；PithosKvStore 测试 8 通过；capacity=100000 探测 14.58->8.29ms、插入 48.71->4.04ms） |

## 4. 已执行验证（2026-12-31）

- 真机（P1~P3）：`jcc tool call media <tool>` 走宿主 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe` 启动 `jcc-tool-media.exe`，9 条命令退出码 0，输出与基线 exe 逐字节一致（goldens：baseline_mediaexe → commit1_crc / commit2_decode / commit3_pixels 均 9/9 IDENTICAL）；另 `screenshot --scope region --x 0 --y 0 --width 128 --height 64` 冒烟 exit=0 输出 1034 字节 PNG（IHDR 128x64 colorType 6）。
- 探针对拍（P4）：`annprobe`（Release，引用真实 CodeIndex 工程）`CHECK small cases=960 failures=0`、`CHECK total failures=0`；大规模 dim=8/384/768 × count 5000+ × topK=1/10/50 全部 ok=True 且 top1 一致；`cancel large threw=True`、`dimMismatch threw=True`。
- 测试（P4）：`dotnet test modules/perception/code_index_tests/CodeIndex.Tests.csproj -c Debug` → `已通过! - 失败: 0，通过: 791，已跳过: 0，总计: 791`。
- 探针基准（P4，预热后中位，多轮）：10K×384 topK10 4.9~8.6ms → 0.74~1.32ms；50K×384 40~55ms → 3.7~8.5ms；10K×768 6.2~9.3ms → 1.2~1.9ms；10K×1536 10.2~16.2ms → 2.4~3.6ms；Dot dim768 9.0~13.5ms → 5.6~7.8ms（10 万次）；首次冷搜索（含建快照）与旧实现首次冷搜索同量级。
- 探针对拍（P5）：`pithosprobe` 9 组配置 bitMismatch=0、probeDiff=0、rtDiff=0、postAddMismatch=0、failures=0。测试：`dotnet test test/unit/infra.tests/io/Infra.IO.Tests.csproj -c Debug --filter Pithos` → 8 通过 0 失败。
- 编译：jcc_tool_media Debug、CodeIndex Debug、PithosDB.Core 及两个探针均 0 警告 0 错误。
- 门禁：每次提交前 `Verify-LineEndings.py` / `Verify-ConstClassification.py` / `Verify-NoLockPrimitives.py` / `Verify-JccaRegulation.py` 均 exit=0；`Verify-StyleGate.py` 基线即有 2 处无关 S3（`HttpUrl.cs:98`、`SemanticVersion.cs:103`）；`test/aot/aot_pithosdb_probe` 存在 8 处既有 JCC9001（与本任务无关，未改动）。

## 5. 未验证路径与说明

- 未跑全仓 278 工程编译：五批改动均在各自模块内部，无公开签名/协议/共享 DTO 变更，已编译受影响模块与测试工程。
- BruteForceAnn 首次冷搜索需构建平铺快照，与旧实现首次冷搜索同量级（10K×384：旧约 4.9ms / 新约 5.1ms），热查询显著更快；改写在搜索前发生会触发一次重建，与旧实现同批写入后的首次搜索成本相当。

<!-- 🤖 Auto Decision: P5 不做落盘格式版本升级而选择内存位图 + Serialize 保持 bool[] 形态 / 原因: 避免 SSTable 旧文件兼容风险与版本字段改动，同时拿到位图缓存局部性与零分配探测收益 / 替代方案: 修改落盘格式为位图（需版本兼容，风险大）/ 验证: 逐位对拍 + 还原重构后继续 Add 再序列化逐位一致 + PithosKvStore 落盘读写测试通过 -->
