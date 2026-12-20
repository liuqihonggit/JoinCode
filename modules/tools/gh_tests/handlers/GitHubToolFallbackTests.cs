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

    [Fact]
    public void BeginScope_RecordsDegradationAndAppendsModelVisibleMarker() {
        using var scope = GitHubToolFallback.BeginScope();
        const string raw = "{not-json";

        var returned = GitHubToolFallback.RawJson("summarize_x", raw, new InvalidOperationException("boom"));
        var output = scope.Complete(returned);

        returned.Should().Be(raw, "summarizer 直接返回契约不变");
        output.Should().StartWith(raw);
        output.Should().Contain("[⚠ 工具降级]")
            .And.Contain("summarize_x/raw-json")
            .And.Contain("error=InvalidOperationException")
            .And.Contain("reason=boom")
            .And.Contain("勿当作正常汇总");
    }

    [Fact]
    public void BeginScope_NormalOutputUnchangedAndNestedScopeDoesNotLeak() {
        using var outer = GitHubToolFallback.BeginScope();
        string innerOutput;
        using (var inner = GitHubToolFallback.BeginScope()) {
            GitHubToolFallback.RawJson("inner_fail", "{}", new InvalidOperationException("inner boom"));
            innerOutput = inner.Complete("inner ok");
        }

        innerOutput.Should().Contain("inner_fail/raw-json");
        outer.Complete("outer ok").Should().Be("outer ok", "内层降级记录不能泄漏到外层正常输出");
    }

    [Fact]
    public async Task Handler_RunListMalformedBody_AppendsModelVisibleDegradationMarker() {
        var api = new FakeGitHubApiClient {
            NextResponse = new GitHubApiResponse { Success = true, StatusCode = 200, Body = "{not-json" },
        };
        var handler = CreateHandler(api);

        var result = await handler.GhRunListAsync(
            common: new GitHubCommonOptions { Repo = "owner/repo", Verbosity = 0 });

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText();
        text.Should().Contain("{not-json")
            .And.Contain("[⚠ 工具降级]")
            .And.Contain("summarize_run_list_brief/raw-json");
    }

    [Fact]
    public async Task Handler_RunViewMalformedBody_AppendsModelVisibleDegradationMarker() {
        var api = new FakeGitHubApiClient {
            NextResponse = new GitHubApiResponse { Success = true, StatusCode = 200, Body = "{not-json" },
        };
        var handler = CreateHandler(api);

        var result = await handler.GhRunViewAsync(
            "50506152240", common: new GitHubCommonOptions { Repo = "owner/repo", Verbosity = 0 });

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText();
        text.Should().Contain("{not-json")
            .And.Contain("[⚠ 工具降级]")
            .And.Contain("summarize_run_view/raw-json");
    }

    [Fact]
    public async Task Handler_PrViewMalformedBody_FormatGhOutputAddsSingleMarker() {
        var api = new FakeGitHubApiClient {
            NextResponse = new GitHubApiResponse { Success = true, StatusCode = 200, Body = "{not-json" },
        };
        var handler = CreateHandler(api);

        var result = await handler.GhPrViewAsync(
            "123", new GitHubCommonOptions { Repo = "owner/repo", Verbosity = 0 });

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText();
        text.Should().Contain("{not-json")
            .And.Contain("[⚠ 工具降级]")
            .And.Contain("summarize_pr/raw-json");
        CountOccurrences(text, "[⚠ 工具降级]").Should().Be(1, "内层 FormatGhOutput 已装饰，外层 Ok 不得重复追加");
    }

    [Fact]
    public async Task Handler_VariableGetMalformedBody_RecordAddsModelVisibleMarker() {
        var api = new FakeGitHubApiClient {
            NextResponse = new GitHubApiResponse { Success = true, StatusCode = 200, Body = "{not-json" },
        };
        var handler = CreateHandler(api);

        var result = await handler.GhVariableGetAsync(
            "MY_VAR", new GitHubCommonOptions { Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText();
        text.Should().Contain("{not-json")
            .And.Contain("[⚠ 工具降级]")
            .And.Contain("variable_get_parse/raw-body")
            .And.Contain("勿当作正常汇总");
    }

    [Fact]
    public async Task Handler_RepoGitignoreViewMalformedBody_DirectSummarizeAddsSingleMarker() {
        var api = new FakeGitHubApiClient {
            NextResponse = new GitHubApiResponse { Success = true, StatusCode = 200, Body = "{not-json" },
        };
        var handler = CreateHandler(api);

        var result = await handler.GhRepoGitignoreViewAsync("Java");

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText();
        text.Should().Contain("{not-json")
            .And.Contain("[⚠ 工具降级]")
            .And.Contain("summarize_gitignore_template/raw-json");
        CountOccurrences(text, "[⚠ 工具降级]").Should().Be(1);
    }

    [Fact]
    public async Task Handler_ValidRunListBody_DoesNotAddDegradationMarker() {
        var api = new FakeGitHubApiClient {
            NextResponse = new GitHubApiResponse {
                Success = true, StatusCode = 200, Body = """{"total_count":0,"workflow_runs":[]}""",
            },
        };
        var handler = CreateHandler(api);

        var result = await handler.GhRunListAsync(
            common: new GitHubCommonOptions { Repo = "owner/repo", Verbosity = 0 });

        result.IsError.Should().BeFalse();
        result.GetFirstText().Should().NotContain("[⚠ 工具降级]");
    }

    private static GitHubToolHandlers CreateHandler(FakeGitHubApiClient api) =>
        new(new FakeDownloader(), new InMemoryFileSystem(), api, null, NullLogger<GitHubToolHandlers>.Instance);

    private static int CountOccurrences(string text, string value) {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0) {
            count++;
            index += value.Length;
        }
        return count;
    }
}