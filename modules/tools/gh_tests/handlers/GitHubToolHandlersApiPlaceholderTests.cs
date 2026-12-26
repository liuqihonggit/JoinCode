namespace Gh.Tests;

/// <summary>gh api 路径占位符扩展 — 对齐官方 gh 的 {owner}/{repo} 替换。</summary>
public sealed class GitHubToolHandlersApiPlaceholderTests {
    [Fact]
    public async Task GhApi_ExpandsOwnerRepoPlaceholders_FromRepoOption() {
        var api = new FakeGitHubApiClient {
            NextResponse = new GitHubApiResponse { Success = true, StatusCode = 200, Body = "[]" },
        };
        var handler = new GitHubToolHandlers(new FakeDownloader(), new InMemoryFileSystem(), api, null, NullLogger<GitHubToolHandlers>.Instance);

        var result = await handler.GhApiAsync("repos/{owner}/{repo}/actions/runs/42/jobs",
            common: new GitHubCommonOptions { Repo = "liuqihonggit/JoinCode" });

        result.IsError.Should().BeFalse();
        api.LastPath.Should().Be("repos/liuqihonggit/JoinCode/actions/runs/42/jobs");
    }

    [Fact]
    public async Task GhApi_UnresolvablePlaceholder_ReturnsRepoGuidance() {
        var api = new FakeGitHubApiClient();
        var handler = new GitHubToolHandlers(new FakeDownloader(), new InMemoryFileSystem(), api, null, NullLogger<GitHubToolHandlers>.Instance);

        var result = await handler.GhApiAsync("repos/{owner}/{repo}/actions/runs/42/jobs");

        result.IsError.Should().BeTrue();
        var text = result.GetFirstText();
        text.Should().Contain("{owner}/{repo}");
        text.Should().Contain("--repo owner/repo");
    }
}
