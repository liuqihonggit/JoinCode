namespace Core.Tests.Configuration.Core;

/// <summary>
/// <see cref="DirtyReadRetry"/> 回归测试 — 区分「脏读（内容在变）」与「永久损坏（内容稳定）」。
/// </summary>
public sealed class DirtyReadRetryTests {
    private static int CountProperties(string json) => JsonDocument.Parse(json).RootElement.EnumerateObject().Count();

    /// <summary>内容稳定且无法解析：第二次失败即返回默认值，不得退避满 16 次（约 7 秒）。</summary>
    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ReadWithRetryAsync_PermanentlyBrokenFile_ReturnsDefaultWithoutBackingOff() {
        var reads = 0;
        var sw = Stopwatch.StartNew();

        var result = await DirtyReadRetry.ReadWithRetryAsync(
            () => {
                reads++;
                return Task.FromResult("{ not json");
            },
            CountProperties,
            "broken.json");

        result.Should().Be(0, "永久损坏的文件返回 default(T)（int 为 0）");
        reads.Should().Be(2, "两次读到一字不差的内容即可判定非脏读");
        sw.ElapsedMilliseconds.Should().BeLessThan(100, "只付一次 1ms 退避");
    }

    /// <summary>真正的脏读：写入方边写边读，内容在变化，必须重试直到读到完整内容。</summary>
    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ReadWithRetryAsync_ChangingContent_RetriesUntilParseable() {
        var reads = 0;

        var result = await DirtyReadRetry.ReadWithRetryAsync(
            () => {
                reads++;
                return Task.FromResult(reads switch {
                    1 => "{",
                    2 => "{\"a\":",
                    _ => "{\"a\":1}",
                });
            },
            CountProperties,
            "torn.json");

        result.Should().Be(1, "内容变化 = 脏读，第 3 次读到完整 JSON");
        reads.Should().Be(3);
    }

    /// <summary>合法 JSON 一次通过，不做任何重试。</summary>
    [Fact]
    [Trait("Category", "Deterministic")]
    public async Task ReadWithRetryAsync_ValidJson_ParsesOnce() {
        var reads = 0;

        var result = await DirtyReadRetry.ReadWithRetryAsync(
            () => {
                reads++;
                return Task.FromResult("{\"a\":1,\"b\":2}");
            },
            CountProperties,
            "ok.json");

        result.Should().Be(2);
        reads.Should().Be(1);
    }
}
