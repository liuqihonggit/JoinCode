namespace Infra.Utils.Tests;

/// <summary>工具执行 trace（DSG071）：脱敏、持久化读取、保留清理、摘要与 XML 转义。</summary>
public sealed class ToolTraceTests {
    [Fact]
    public void Sanitizer_RedactsSensitiveKeysAndKnownTokenPatterns() {
        using var doc = JsonDocument.Parse("""
            {"api_key":"sk-secret-value-123456","max_tokens":100,"authorization":"Bearer abc.def.ghi","note":"token=plain"}
            """);
        var args = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());

        var capture = ToolTraceSanitizer.CaptureArguments(args, 1000);

        capture.TotalChars.Should().BeGreaterThan(0);
        capture.Preview.Should().NotContain("sk-secret-value-123456");
        capture.Preview.Should().NotContain("abc.def.ghi");
        capture.Preview.Should().NotContain("plain");
        capture.Preview.Should().Contain("api_key=[REDACTED]");
        capture.Preview.Should().Contain("authorization=[REDACTED]");
        capture.Preview.Should().Contain("max_tokens=100");
    }

    [Fact]
    public void Sanitizer_TruncatesAndMarksOmittedChars() {
        var text = new string('a', 20) + "sk-secret-value-123456";

        var capture = ToolTraceSanitizer.CaptureOutput(text, 8);

        capture.TotalChars.Should().Be(text.Length);
        capture.Preview.Should().StartWith("aaaaaaaa");
        capture.Preview.Should().Contain("…(+");
    }

    [Fact]
    public void Store_WriteThenReadRecent_ReturnsChronologicalOrderAndRespectsLimit() {
        var fs = new InMemoryFileSystem();
        var store = new ToolTraceStore("/trace-test", fs);
        store.Write(Record("read", "ok", 10));
        store.Write(Record("bash", "error", 30, "E1"));

        var all = store.ReadRecent(10);
        var latestOne = store.ReadRecent(1);

        all.Should().HaveCount(2);
        all[0].Tool.Should().Be("read");
        all[1].Tool.Should().Be("bash");
        all[1].Status.Should().Be("error");
        latestOne.Should().ContainSingle().Which.Tool.Should().Be("bash");
    }

    [Fact]
    public async Task CleanupExpired_DeletesOnlyOldTraceFiles() {
        var fs = new InMemoryFileSystem();
        var store = new ToolTraceStore("/trace-retention", fs);
        fs.CreateDirectory(store.DirectoryPath);
        var oldFile = Path.Combine(store.DirectoryPath, "tool-trace-20260101.jsonl");
        var keepFile = Path.Combine(store.DirectoryPath, "tool-trace-20260119.jsonl");
        var unrelated = Path.Combine(store.DirectoryPath, "keep.txt");
        await fs.WriteAllText(oldFile, "{}\n");
        await fs.WriteAllText(keepFile, "{}\n");
        await fs.WriteAllText(unrelated, "x");

        store.CleanupExpired(new DateTime(2026, 1, 20, 0, 0, 0, DateTimeKind.Utc));

        fs.FileExists(oldFile).Should().BeFalse();
        fs.FileExists(keepFile).Should().BeTrue();
        fs.FileExists(unrelated).Should().BeTrue();
    }

    [Fact]
    public void Analyzer_AggregatesAndEscapesXml() {
        var records = new List<ToolTraceRecord> {
            Record("read", "ok", 10, outputChars: 100),
            Record("read", "error", 30, "E_BAD", outputChars: 50, preview: "<bad & \"quoted\">"),
            Record("bash", "ok", 25, outputChars: 400),
        };

        var summary = ToolTraceAnalyzer.Summarize(records);
        var xml = ToolTraceAnalyzer.RenderSummaryXml(summary);

        summary.Count.Should().Be(3);
        summary.Errors.Should().Be(1);
        summary.Tools.Should().HaveCount(2);
        summary.Tools.Single(t => t.Tool == "read").Calls.Should().Be(2);
        summary.Tools.Single(t => t.Tool == "read").Errors.Should().Be(1);
        summary.RecentErrors.Should().ContainSingle();
        xml.Should().Contain("count=\"3\"");
        xml.Should().Contain("errors=\"1\"");
        xml.Should().Contain("&lt;bad &amp; &quot;quoted&quot;&gt;");
        xml.Should().NotContain("<bad");
    }

    private static ToolTraceRecord Record(
        string tool, string status, double ms, string? errorCode = null,
        int outputChars = 10, string preview = "ok") => new() {
        Ts = "2026-12-21T00:00:00.0000000+00:00",
        TraceId = TraceId.From("0123456789abcdef"),
        Tool = tool,
        Group = "file",
        Tier = "primary",
        Status = status,
        ErrorCode = errorCode,
        DurationMs = ms,
        ArgsChars = 4,
        ArgsPreview = "path=x",
        OutputChars = outputChars,
        OutputPreview = preview,
    };
}