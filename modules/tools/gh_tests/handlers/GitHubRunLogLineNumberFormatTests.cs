// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Gh.Tests;

/// <summary>
/// gh 日志行号前缀格式测试 — 验证 GitHubRunLogFilterRunner 输出的行号格式
/// 统一到 LineNumberFormatter（紧凑 tab 或箭头 →），对齐 TS addLineNumbers。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class GitHubRunLogLineNumberFormatTests {

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task StreamAndFilterAsync_CompactLinePrefix_UsesTabSeparator() {
        var api = new FakeGitHubApiClient {
            NextLogLines = new[] { "line one", "line two" }
        };
        var runner = new GitHubRunLogFilterRunner(api, true);

        var result = await runner.StreamAndFilterAsync(
            new RunLogStreamRequest(
                new RunLogTarget("owner", "repo", "123", "123", false),
                new RunLogFilterSpec("test", null, null),
                new RunLogPageSpec(10)),
            CancellationToken.None);

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText()!;
        text.Should().Contain("1\tline one");
        text.Should().Contain("2\tline two");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task StreamAndFilterAsync_WideLinePrefix_UsesArrowSeparator() {
        var api = new FakeGitHubApiClient {
            NextLogLines = new[] { "line one", "line two" }
        };
        var runner = new GitHubRunLogFilterRunner(api, false);

        var result = await runner.StreamAndFilterAsync(
            new RunLogStreamRequest(
                new RunLogTarget("owner", "repo", "123", "123", false),
                new RunLogFilterSpec("test", null, null),
                new RunLogPageSpec(10)),
            CancellationToken.None);

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText()!;
        text.Should().Contain("     1\u2192line one");
        text.Should().Contain("     2\u2192line two");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task StreamAndFilterAsync_DefaultCompactLinePrefix_UsesTabSeparator() {
        var api = new FakeGitHubApiClient {
            NextLogLines = new[] { "content" }
        };
        var runner = new GitHubRunLogFilterRunner(api, true);

        var result = await runner.StreamAndFilterAsync(
            new RunLogStreamRequest(
                new RunLogTarget("owner", "repo", "123", "123", false),
                new RunLogFilterSpec("test", null, null),
                new RunLogPageSpec(10)),
            CancellationToken.None);

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText()!;
        text.Should().Contain("1\tcontent");
        text.Should().NotContain("1: content");
    }
}
