namespace Gh.Tests;

/// <summary>
/// DSG064 D1 分类映射表 — 瞬态 / 限流 / 终态三类 GitHub API 响应的结构化错误码。
/// </summary>
public sealed class GitHubApiFailuresTests {
    [Theory]
    [InlineData(0)]
    [InlineData(408)]
    [InlineData(425)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public void TransientStatus_MapsToUpstreamTransient(int statusCode) {
        var response = new GitHubApiResponse { Success = false, StatusCode = statusCode, Error = "upstream failed" };

        GitHubApiFailures.IsTransientResponse(response).Should().BeTrue();
        GitHubApiFailures.ErrorCodeFor(response).Should().Be(ToolErrorCode.UpstreamTransient);

        var result = GitHubToolHandlers.FailFromResponse(response);
        result.IsError.Should().BeTrue();
        result.ErrorCode.Should().Be(ToolErrorCode.UpstreamTransient.ToValue());
        result.GetFirstText().Should().Contain("upstream failed");
    }

    [Fact]
    public void TooManyRequests_MapsToUpstreamRateLimited() {
        var response = new GitHubApiResponse { Success = false, StatusCode = 429, Error = "GitHub rate limit exceeded" };

        GitHubApiFailures.IsTransientResponse(response).Should().BeTrue();
        GitHubApiFailures.ErrorCodeFor(response).Should().Be(ToolErrorCode.UpstreamRateLimited);
        GitHubToolHandlers.FailFromResponse(response).ErrorCode.Should().Be(ToolErrorCode.UpstreamRateLimited.ToValue());
    }

    [Fact]
    public void ForbiddenWithRateLimitSignal_MapsToUpstreamRateLimited() {
        var response = new GitHubApiResponse {
            Success = false, StatusCode = 403, Error = "You have exceeded a secondary rate limit."
        };

        GitHubApiFailures.IsRateLimited(response).Should().BeTrue();
        GitHubApiFailures.ErrorCodeFor(response).Should().Be(ToolErrorCode.UpstreamRateLimited);
        GitHubToolHandlers.FailFromResponse(response).ErrorCode.Should().Be(ToolErrorCode.UpstreamRateLimited.ToValue());
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(422)]
    public void DeterministicStatus_IsTerminalWithoutTransientCode(int statusCode) {
        var response = new GitHubApiResponse { Success = false, StatusCode = statusCode, Error = "Not Found" };

        GitHubApiFailures.IsTransientResponse(response).Should().BeFalse();
        GitHubApiFailures.ErrorCodeFor(response).Should().BeNull();
        GitHubToolHandlers.FailFromResponse(response).ErrorCode.Should().BeNull();
    }
}