namespace Gh.Tests;

public sealed partial class GitHubToolHandlersTests {
    [Fact]
    public async Task PrCreate_BodyWithAiAttribution_StripsAttributionLines() {
        var previous = Environment.GetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD");
        try {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", "1");
            _api.NextResponse = new GitHubApiResponse {
                Success = true,
                StatusCode = 201,
                Body = """{"number":46,"title":"feat","state":"open"}""",
            };
            var body = "## 变更\n说明正文\n\nCo-Authored-By: Claude Opus 4.5 <noreply@anthropic.com>\nGenerated with [Claude Code](https://claude.com/claude-code)";

            var result = await _handler.GhPrCreateAsync("feat", "feature-branch", @base: "main", body: body, common: new GitHubCommonOptions { Repo = "owner/repo" });

            result.IsError.Should().BeFalse();
            _api.LastBody.Should().Contain("说明正文");
            _api.LastBody.Should().NotContain("Co-Authored-By");
            _api.LastBody.Should().NotContain("Generated with");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", previous);
        }
    }

    [Fact]
    public async Task PrCreate_BodyWithAiAttribution_FlagOff_KeepsAttribution() {
        var previous = Environment.GetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD");
        try {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", "0");
            _api.NextResponse = new GitHubApiResponse {
                Success = true,
                StatusCode = 201,
                Body = """{"number":46,"title":"feat","state":"open"}""",
            };
            var body = "## 变更\n说明正文\n\nCo-Authored-By: Claude Opus 4.5 <noreply@anthropic.com>";

            var result = await _handler.GhPrCreateAsync("feat", "feature-branch", @base: "main", body: body, common: new GitHubCommonOptions { Repo = "owner/repo" });

            result.IsError.Should().BeFalse();
            _api.LastBody.Should().Contain("Co-Authored-By: Claude");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", previous);
        }
    }

    [Fact]
    public async Task PrEdit_TitleAndBodyWithAiAttribution_StripsAttributionLines() {
        var previous = Environment.GetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD");
        try {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", "1");
            _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = "{}" });

            await _handler.GhPrEditAsync(
                "42",
                title: "feat: 正常标题 🤖 Generated with Claude Code",
                body: "更新正文\n\nCo-Authored-By: Claude <noreply@anthropic.com>\nClaude-Session: abc",
                common: new GitHubCommonOptions { Repo = "owner/repo" });

            _api.LastMethod.Should().Be(HttpMethod.Patch);
            _api.LastPath.Should().Be("repos/owner/repo/pulls/42");
            _api.LastBody.Should().Contain("feat: 正常标题");
            _api.LastBody.Should().Contain("更新正文");
            _api.LastBody.Should().NotContain("Co-Authored-By");
            _api.LastBody.Should().NotContain("Claude-Session");
            _api.LastBody.Should().NotContain("Generated with");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", previous);
        }
    }
}