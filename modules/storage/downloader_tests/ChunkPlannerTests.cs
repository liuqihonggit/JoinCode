namespace Downloader.Tests;

/// <summary>
/// ChunkPlanner 单元测试 — 验证分片规划:单分片/多分片/不能整除/钳制/连续性/边界
/// </summary>
public sealed class ChunkPlannerTests {
    private const long OneMb = 1024 * 1024;
    private const long SixteenMb = 16 * OneMb;

    // === 单线程 ===

    [Fact]
    public void Plan_SingleThread_ReturnsOneChunkCoveringAll() {
        var chunks = ChunkPlanner.Plan(10 * OneMb, maxThreads: 1);
        chunks.Should().HaveCount(1);
        chunks[0].Index.Should().Be(0);
        chunks[0].Start.Should().Be(0);
        chunks[0].End.Should().Be(10 * OneMb - 1);
        chunks[0].Length.Should().Be(10 * OneMb);
    }

    // === 多线程 ===

    [Fact]
    public void Plan_MultiThread_ChunkCountMatchesThreads() {
        var chunks = ChunkPlanner.Plan(8 * OneMb, maxThreads: 4);
        chunks.Should().HaveCount(4);
    }

    [Fact]
    public void Plan_MultiThread_EachChunkSizeEqualsAuto() {
        var chunks = ChunkPlanner.Plan(8 * OneMb, maxThreads: 4);
        var expectedSize = 2 * OneMb;
        foreach (var c in chunks)
            c.Length.Should().Be(expectedSize);
    }

    // === 不能整除:最后分片包含余数 ===

    [Fact]
    public void Plan_NotDivisible_LastChunkHasRemainder() {
        var total = 10 * OneMb + 100;
        var chunks = ChunkPlanner.Plan(total, maxThreads: 4, chunkSize: 2 * OneMb);

        chunks.Should().HaveCount(6);
        chunks[^1].End.Should().Be(total - 1);

        var sum = chunks.Sum(c => c.Length);
        sum.Should().Be(total);
    }

    // === 钳制:自动分片大小最小 1MB ===

    [Fact]
    public void Plan_AutoSize_ClampedToMin1Mb() {
        var chunks = ChunkPlanner.Plan(2 * OneMb, maxThreads: 8);
        var minSize = chunks.Min(c => c.Length);
        minSize.Should().BeGreaterThanOrEqualTo(OneMb, "自动分片大小应钳制到最小 1MB");
    }

    // === 钳制:自动分片大小最大 16MB ===

    [Fact]
    public void Plan_AutoSize_ClampedToMax16Mb() {
        var chunks = ChunkPlanner.Plan(1024 * OneMb, maxThreads: 4);
        var maxSize = chunks.Max(c => c.Length);
        maxSize.Should().BeLessThanOrEqualTo(SixteenMb, "自动分片大小应钳制到最大 16MB");
    }

    // === 指定分片大小 ===

    [Fact]
    public void Plan_ExplicitChunkSize_SplitsByGivenSize() {
        var chunks = ChunkPlanner.Plan(5 * OneMb, maxThreads: 2, chunkSize: OneMb);
        chunks.Should().HaveCount(5);
        foreach (var c in chunks)
            c.Length.Should().Be(OneMb);
    }

    // === 连续无间隙无重叠 ===

    [Fact]
    public void Plan_ChunksAreContiguous_NoGapNoOverlap() {
        var chunks = ChunkPlanner.Plan(7 * OneMb + 333, maxThreads: 3, chunkSize: OneMb);

        chunks[0].Start.Should().Be(0);
        for (var i = 1; i < chunks.Count; i++)
            chunks[i].Start.Should().Be(chunks[i - 1].End + 1, "分片应连续无间隙");

        var indices = chunks.Select(c => c.Index).ToArray();
        indices.Should().BeInAscendingOrder();
        indices.Should().BeEquivalentTo(Enumerable.Range(0, chunks.Count));
    }

    // === 总字节覆盖 ===

    [Fact]
    public void Plan_SumOfChunkLengths_EqualsContentLength() {
        var total = 13 * OneMb + 777;
        var chunks = ChunkPlanner.Plan(total, maxThreads: 5);
        chunks.Sum(c => c.Length).Should().Be(total);
    }

    // === 边界:抛异常 ===

    [Fact]
    public void Plan_ZeroContentLength_Throws() {
        var act = () => ChunkPlanner.Plan(0, maxThreads: 1);
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*[DOWN007]*");
    }

    [Fact]
    public void Plan_NegativeContentLength_Throws() {
        var act = () => ChunkPlanner.Plan(-1, maxThreads: 1);
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*[DOWN007]*");
    }

    [Fact]
    public void Plan_ZeroMaxThreads_Throws() {
        var act = () => ChunkPlanner.Plan(OneMb, maxThreads: 0);
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*[DOWN003]*");
    }

    [Fact]
    public void Plan_ZeroChunkSize_Throws() {
        var act = () => ChunkPlanner.Plan(OneMb, maxThreads: 2, chunkSize: 0);
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*[DOWN004]*");
    }

    // === 小文件:分片下限决定能否并发 ===

    [Fact]
    public void Plan_SmallFile_DefaultMinChunkSize_OneChunk() {
        var chunks = ChunkPlanner.Plan(500 * 1024, maxThreads: 8);
        chunks.Should().HaveCount(1, "默认 1MB 下限下,500KB 文件不足一片");
    }

    [Fact]
    public void Plan_SmallFile_WithLowerMinChunkSize_ReallySplits() {
        // 回归:CI job 日志常见几百 KB,曾因下限固定 1MB 导致"调大分片数"完全不并发。
        var chunks = ChunkPlanner.Plan(500 * 1024, maxThreads: 8, minChunkSize: 32 * 1024);
        chunks.Should().HaveCount(8, "下限降到 32KB 后 500KB 应该真正切成 8 片");
        // autoSize = 500KB/8 = 64KB,高于 32KB 下限,故每片 64KB(最后一片含余数)
        chunks.Should().OnlyContain(c => c.Length <= 64 * 1024);
        // 覆盖完整且无重叠
        chunks[0].Start.Should().Be(0);
        chunks[^1].End.Should().Be(500 * 1024 - 1);
        for (var i = 1; i < chunks.Count; i++)
            chunks[i].Start.Should().Be(chunks[i - 1].End + 1);
    }

    [Fact]
    public void Plan_TinyFile_WithLowMinChunkSize_StaysOneChunk() {
        // 30KB 文件:32KB 下限 → 仍是一片,避免为一堆几十毫秒的小请求付固定开销
        var chunks = ChunkPlanner.Plan(30 * 1024, maxThreads: 8, minChunkSize: 32 * 1024);
        chunks.Should().HaveCount(1);
    }

    [Fact]
    public void Plan_MinChunkSizeLargerThanMax_DoesNotThrow() {
        // 下限大于 16MB 上限时按上限处理,不应抛 ArgumentException
        var chunks = ChunkPlanner.Plan(64 * OneMb, maxThreads: 4, minChunkSize: 32 * OneMb);
        chunks.Should().HaveCount(4);
    }

    // === 自动并发度(MaxThreads=0):按文件大小自适应,但永不退化成单流 ===

    [Theory]
    [InlineData(1)]                 // 1 字节
    [InlineData(200 * 1024)]        // 200KB
    [InlineData(415 * 1024)]        // 真实 CI job 日志大小
    public void ResolveThreads_SmallFile_AtLeastTwo(int size) {
        ChunkPlanner.ResolveThreads(size).Should().BeGreaterThanOrEqualTo(2,
            "再小的文件也不该退化成单流 —— 单流的上限就是一条 TCP 窗口");
    }

    [Fact]
    public void ResolveThreads_HugeFile_CappedAtSixteen() {
        ChunkPlanner.ResolveThreads(4L * OneMb * 1024).Should().BeLessThanOrEqualTo(16,
            "分片再多只是排队,还容易触发服务端二级限速");
    }

    [Fact]
    public void ResolveThreads_GrowsWithFileSize() {
        var small = ChunkPlanner.ResolveThreads(512 * 1024);
        var large = ChunkPlanner.ResolveThreads(64 * OneMb);
        large.Should().BeGreaterThan(small);
    }

    [Fact]
    public void ResolveThreads_UnknownLength_ReturnsOne() {
        ChunkPlanner.ResolveThreads(0).Should().Be(1, "长度未知只能单流");
        ChunkPlanner.ResolveThreads(-1).Should().Be(1);
    }

    [Fact]
    public void Plan_WithResolvedThreads_SmallFileSplitsIntoMultipleChunks() {
        // 端到端语义:默认选项(MaxThreads=0 / MinChunkSize=64KB)下,415KB 日志必须真的切成多片
        const int size = 415 * 1024;
        var options = new DownloadOptions();
        var threads = ChunkPlanner.ResolveThreads(size);
        var chunks = ChunkPlanner.Plan(size, threads, options.ChunkSize?.Value, options.MinChunkSize.Value);
        chunks.Should().HaveCountGreaterThan(1, "自动模式下小文件也必须分片并发");
        chunks.Should().HaveCount(threads);
        chunks[0].Start.Should().Be(0);
        chunks[^1].End.Should().Be(size - 1);
    }
}