namespace Gh.Tests;

/// <summary>
/// GitHub 工具解析降级诊断测试 — 回退值不变且结构化诊断可见。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class GitHubToolFallbackTests {
    [Fact]
    public void RawJson_RecordsStructuredDiagnosticAndReturnsOriginalJson() {
        var events = new ConcurrentQueue<string>();
        void Handler(object? sender, string line) => events.Enqueue(line);
        JoinCode.Abstractions.Utils.Diagnostics.Diag.DiagnosticLineWritten += Handler;
        try {
            const string raw = "{\"unparsed\":true}";

            var result = GitHubToolFallback.RawJson("summarize_x", raw, new InvalidOperationException("boom"));

            result.Should().Be(raw);
            events.Should().Contain(line => line.Contains("[GH-TOOL] degraded", StringComparison.Ordinal)
                && line.Contains("op=summarize_x", StringComparison.Ordinal)
                && line.Contains("category=raw-json", StringComparison.Ordinal)
                && line.Contains("error=InvalidOperationException", StringComparison.Ordinal)
                && line.Contains("reason=boom", StringComparison.Ordinal));
        } finally {
            JoinCode.Abstractions.Utils.Diagnostics.Diag.DiagnosticLineWritten -= Handler;
        }
    }

    [Fact]
    public void SummarizeRunList_InvalidJson_ReturnsOriginalAndRecordsDiagnostic() {
        var events = new ConcurrentQueue<string>();
        void Handler(object? sender, string line) => events.Enqueue(line);
        JoinCode.Abstractions.Utils.Diagnostics.Diag.DiagnosticLineWritten += Handler;
        try {
            const string raw = "{not-json";

            var result = GitHubRunListSummarizer.SummarizeRunList(raw);

            result.Should().Be(raw);
            events.Should().Contain(line => line.Contains("op=summarize_run_list", StringComparison.Ordinal));
        } finally {
            JoinCode.Abstractions.Utils.Diagnostics.Diag.DiagnosticLineWritten -= Handler;
        }
    }
}