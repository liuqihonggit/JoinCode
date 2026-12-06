namespace Gh.Tests;

/// <summary>
/// gh pr view --json autoMergeRequest 的 GraphQL 模拟字段测试。
/// 背景：REST PR 对象的 auto_merge 字段 GitHub 已废弃且恒为 null，
/// 即使 auto-merge 真开着也读不出来 —— 必须走 GraphQL node(id:) 查询。
/// </summary>
public sealed partial class GitHubToolHandlersTests {
    private const string PrWithNodeId = """{"number":881,"state":"open","node_id":"PR_kwDOTVZE0c8AAAABUkZyFA","title":"TASK182","head":{"sha":"3792544b3"}}""";

    [Fact]
    public async Task PrView_JsonAutoMergeRequest_ReadsFromGraphQL() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = PrWithNodeId });
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = PrWithNodeId });
        _api.EnqueueResponse(new GitHubApiResponse {
            Success = true, StatusCode = 200,
            Body = """{"data":{"node":{"autoMergeRequest":{"enabledAt":"2026-12-06T12:16:43Z","mergeMethod":"SQUASH"}}}}""",
        });

        var result = await _handler.GhPrViewAsync(
            "881", common: new GitHubCommonOptions { Repo = "owner/repo", JsonFields = "number,autoMergeRequest" });

        result.IsError.Should().BeFalse();
        using var doc = JsonDocument.Parse(result.GetFirstText()!);
        doc.RootElement.GetProperty("number").GetInt32().Should().Be(881);
        var am = doc.RootElement.GetProperty("autoMergeRequest");
        am.GetProperty("mergeMethod").GetString().Should().Be("SQUASH");
        am.GetProperty("enabledAt").GetString().Should().Be("2026-12-06T12:16:43Z");
        _api.LastPath.Should().Be("graphql");
        _api.LastBody.Should().Contain("PR_kwDOTVZE0c8AAAABUkZyFA");
        _api.LastBody.Should().Contain("autoMergeRequest");
    }

    /// <summary>增强路径（自建 JSON）也必须应用 --jq —— 此前绕过 FormatGhOutput 导致 jq 静默失效。</summary>
    [Fact]
    public async Task PrView_JsonAutoMergeRequest_WithJq_AppliesJq() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = PrWithNodeId });
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = PrWithNodeId });
        _api.EnqueueResponse(new GitHubApiResponse {
            Success = true, StatusCode = 200,
            Body = """{"data":{"node":{"autoMergeRequest":{"enabledAt":"2026-12-06T12:16:43Z","mergeMethod":"SQUASH"}}}}""",
        });

        var result = await _handler.GhPrViewAsync("881", common: new GitHubCommonOptions {
            Repo = "owner/repo", JsonFields = "autoMergeRequest", Jq = ".autoMergeRequest",
        });

        result.IsError.Should().BeFalse();
        using var doc = JsonDocument.Parse(result.GetFirstText()!);
        doc.RootElement.GetProperty("mergeMethod").GetString().Should().Be("SQUASH");
        doc.RootElement.TryGetProperty("autoMergeRequest", out _).Should().BeFalse();
    }

    [Fact]
    public async Task PrView_JsonAutoMergeRequest_NotEnabled_ReturnsNullNotEmptyObject() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = PrWithNodeId });
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = PrWithNodeId });
        _api.EnqueueResponse(new GitHubApiResponse {
            Success = true, StatusCode = 200,
            Body = """{"data":{"node":{"autoMergeRequest":null}}}""",
        });

        var result = await _handler.GhPrViewAsync(
            "881", common: new GitHubCommonOptions { Repo = "owner/repo", JsonFields = "autoMergeRequest" });

        result.IsError.Should().BeFalse();
        using var doc = JsonDocument.Parse(result.GetFirstText()!);
        doc.RootElement.GetProperty("autoMergeRequest").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task PrView_JsonAutoMergeRequest_WithoutNodeId_FailsExplicitly() {
        _api.EnqueueResponse(new GitHubApiResponse {
            Success = true, StatusCode = 200,
            Body = """{"number":881,"state":"open"}""",   // 无 node_id
        });

        var result = await _handler.GhPrViewAsync(
            "881", common: new GitHubCommonOptions { Repo = "owner/repo", JsonFields = "autoMergeRequest" });

        result.IsError.Should().BeTrue();
        result.GetFirstText().Should().Contain("node_id");
    }

    /// <summary>不请求 autoMergeRequest 时，不得付额外的 GraphQL 调用（按需付费）。</summary>
    [Fact]
    public async Task PrView_JsonWithoutAutoMergeRequest_NoGraphQLCall() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = PrWithNodeId });

        var result = await _handler.GhPrViewAsync(
            "881", common: new GitHubCommonOptions { Repo = "owner/repo", JsonFields = "number,state" });

        result.IsError.Should().BeFalse();
        _api.CallLog.Should().HaveCount(1);
        _api.LastPath.Should().Be("repos/owner/repo/pulls/881");
    }

    /// <summary>两个 GraphQL 模拟字段同时请求时都要补上，不能互相覆盖。</summary>
    [Fact]
    public async Task PrView_JsonBothGraphQLFields_AreMerged() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = PrWithNodeId });
        // statusCheckRollup: check-runs（head.sha 来自第一次 PR 响应 —— 夹具里需带 head）
        _api.EnqueueResponse(new GitHubApiResponse {
            Success = true, StatusCode = 200,
            Body = """{"total_count":1,"check_runs":[{"name":"detect","status":"completed","conclusion":"success"}]}""",
        });
        // autoMergeRequest: node_id + GraphQL
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = PrWithNodeId });
        _api.EnqueueResponse(new GitHubApiResponse {
            Success = true, StatusCode = 200,
            Body = """{"data":{"node":{"autoMergeRequest":{"enabledAt":"2026-12-06T12:16:43Z","mergeMethod":"SQUASH"}}}}""",
        });

        var result = await _handler.GhPrViewAsync(
            "881", common: new GitHubCommonOptions { Repo = "owner/repo", JsonFields = "statusCheckRollup,autoMergeRequest" });

        result.IsError.Should().BeFalse();
        using var doc = JsonDocument.Parse(result.GetFirstText()!);
        doc.RootElement.GetProperty("statusCheckRollup")[0].GetProperty("name").GetString().Should().Be("detect");
        doc.RootElement.GetProperty("autoMergeRequest").GetProperty("mergeMethod").GetString().Should().Be("SQUASH");
    }
}
