namespace Gh.Tests;

/// <summary>
/// GitHubRunLogFilterRunner LSM 缓存命中测试 — 验证 GetOrFetchSummaryAsync/GetOrFetchSectionAsync
/// 首次调用下载+写缓存,二次调用从 LSM 缓存读(不调 API)。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class GitHubRunLogFilterRunnerCacheTests {

    private static readonly string[] SampleLogLines = [
        "##[group]Run dotnet test",
        "##[endgroup]",
        "##[error] Test failed",
        "Test output line 1",
        "Test output line 2",
    ];

    [Fact]
    public async Task GetOrFetchSummaryAsync_CacheMiss_ThenHit_SecondCallFromCache() {
        var api = new FakeGitHubApiClient { NextLogLines = SampleLogLines };
        await using var kv = new InMemoryKvStore();
        var runner = new GitHubRunLogFilterRunner(api, true, new GhCacheService(kv, null));

        var summary1 = await runner.GetOrFetchSummaryAsync("owner", "repo", "123", "456", false, CancellationToken.None);
        summary1.Should().NotBeNull();
        summary1!.StepLineCounts.Should().NotBeEmpty();

        api.NextLogLines = Array.Empty<string>();
        var summary2 = await runner.GetOrFetchSummaryAsync("owner", "repo", "123", "456", false, CancellationToken.None);
        summary2.Should().NotBeNull();
        summary2!.StepLineCounts.Should().BeEquivalentTo(summary1.StepLineCounts);
    }

    [Fact]
    public async Task GetOrFetchSummaryAsync_WantRefresh_SkipsCacheRead() {
        var api = new FakeGitHubApiClient { NextLogLines = SampleLogLines };
        await using var kv = new InMemoryKvStore();
        var runner = new GitHubRunLogFilterRunner(api, true, new GhCacheService(kv, null));

        var summary1 = await runner.GetOrFetchSummaryAsync("owner", "repo", "123", "456", false, CancellationToken.None);
        summary1!.StepLineCounts.Should().NotBeEmpty();

        api.NextLogLines = new[] { "##[group]Run dotnet build", "##[endgroup]", "##[error] Build failed" };
        var summary2 = await runner.GetOrFetchSummaryAsync("owner", "repo", "123", "456", true, CancellationToken.None);
        summary2!.StepLineCounts.Should().ContainKey("dotnet build");
        summary2.StepLineCounts.Should().NotContainKey("dotnet test");
    }

    [Fact]
    public async Task GetOrFetchSectionAsync_ReturnsSectionLines() {
        var api = new FakeGitHubApiClient { NextLogLines = SampleLogLines };
        await using var kv = new InMemoryKvStore();
        var runner = new GitHubRunLogFilterRunner(api, true, new GhCacheService(kv, null));

        var lines = await runner.GetOrFetchSectionAsync("owner", "repo", "123", "456", "dotnet test", "error", false, CancellationToken.None);
        lines.Should().NotBeNull();
        lines!.Should().ContainSingle(l => l.Contains("##[error]"));
    }

    [Fact]
    public async Task GetOrFetchSectionAsync_CacheHit_SecondCallFromCache() {
        var api = new FakeGitHubApiClient { NextLogLines = SampleLogLines };
        await using var kv = new InMemoryKvStore();
        var runner = new GitHubRunLogFilterRunner(api, true, new GhCacheService(kv, null));

        var lines1 = await runner.GetOrFetchSectionAsync("owner", "repo", "123", "456", "dotnet test", "error", false, CancellationToken.None);
        lines1.Should().NotBeEmpty();

        api.NextLogLines = Array.Empty<string>();
        var lines2 = await runner.GetOrFetchSectionAsync("owner", "repo", "123", "456", "dotnet test", "error", false, CancellationToken.None);
        lines2.Should().BeEquivalentTo(lines1);
    }

    [Fact]
    public async Task GetOrFetchSectionAsync_NonExistentSection_ReturnsNull() {
        var api = new FakeGitHubApiClient { NextLogLines = SampleLogLines };
        await using var kv = new InMemoryKvStore();
        var runner = new GitHubRunLogFilterRunner(api, true, new GhCacheService(kv, null));

        var lines = await runner.GetOrFetchSectionAsync("owner", "repo", "123", "456", "nonexistent", "error", false, CancellationToken.None);
        lines.Should().BeNull();
    }

    [Fact]
    public async Task GetOrFetchSummaryAsync_NoJobId_UsesRunLogs() {
        var api = new FakeGitHubApiClient { NextLogLines = SampleLogLines };
        await using var kv = new InMemoryKvStore();
        var runner = new GitHubRunLogFilterRunner(api, true, new GhCacheService(kv, null));

        var summary = await runner.GetOrFetchSummaryAsync("owner", "repo", "123", null, false, CancellationToken.None);
        summary.Should().NotBeNull();
        summary!.StepLineCounts.Should().NotBeEmpty();
    }

    /// <summary>缺陷回归: 进行中 run 的 job 列表部分快照不得缓存 7 天，否则 run 完成后仍读旧失败集合。</summary>
    [Fact]
    public async Task TryGetOrFetchJobsAsync_InProgress_NotCached_SecondCallRefetches() {
        var api = new FakeGitHubApiClient();
        api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200,
            Body = """{"jobs":[{"id":1,"name":"static-gates","status":"completed","conclusion":"failure"},{"id":2,"name":"tool-nodes","status":"in_progress"}]}""" });
        api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200,
            Body = """{"jobs":[{"id":1,"name":"static-gates","status":"completed","conclusion":"failure"},{"id":2,"name":"tool-nodes","status":"completed","conclusion":"failure"}]}""" });
        await using var kv = new InMemoryKvStore();
        var runner = new GitHubRunLogFilterRunner(api, true, new GhCacheService(kv, null));

        var (first, err1) = await runner.TryGetOrFetchJobsAsync("owner", "repo", "42", false, CancellationToken.None);
        err1.Should().BeNull();
        first.Should().Contain(j => j.Status == "in_progress");

        var (second, err2) = await runner.TryGetOrFetchJobsAsync("owner", "repo", "42", false, CancellationToken.None);
        err2.Should().BeNull();
        second.Should().HaveCount(2);
        second.Should().OnlyContain(j => j.Status == "completed" && j.Conclusion == "failure");
        api.CallLog.Should().HaveCount(2, "进行中快照不落缓存，第二次必须重新拉取");
    }

    /// <summary>终态 run 的 job 列表仍走 7 天缓存（不破坏既有缓存复用）。</summary>
    [Fact]
    public async Task TryGetOrFetchJobsAsync_TerminalRun_Cached() {
        var api = new FakeGitHubApiClient();
        api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200,
            Body = """{"jobs":[{"id":1,"name":"unit","status":"completed","conclusion":"failure"}]}""" });
        await using var kv = new InMemoryKvStore();
        var runner = new GitHubRunLogFilterRunner(api, true, new GhCacheService(kv, null));

        var (first, _) = await runner.TryGetOrFetchJobsAsync("owner", "repo", "77", false, CancellationToken.None);
        var (second, _) = await runner.TryGetOrFetchJobsAsync("owner", "repo", "77", false, CancellationToken.None);
        first.Should().HaveCount(1);
        second.Should().BeEquivalentTo(first);
        api.CallLog.Should().HaveCount(1, "终态 job 列表命中缓存，不应二次请求");
    }

    /// <summary>自愈: 旧版本写入的「非终态脏缓存」读取时被丢弃并重新拉取。</summary>
    [Fact]
    public async Task TryGetOrFetchJobsAsync_StaleInProgressCacheEntry_IgnoredAndRefetched() {
        var api = new FakeGitHubApiClient();
        api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200,
            Body = """{"jobs":[{"id":1,"name":"static-gates","status":"completed","conclusion":"failure"},{"id":2,"name":"tool-nodes","status":"completed","conclusion":"failure"}]}""" });
        await using var kv = new InMemoryKvStore();
        var cache = new GhCacheService(kv, null);
        var poisoned = """{"jobs":[{"id":1,"name":"static-gates","status":"completed","conclusion":"failure"},{"id":2,"name":"tool-nodes","status":"in_progress"}]}""";
        await cache.WriteJobsAsync(42, System.Text.Encoding.UTF8.GetBytes(poisoned), CancellationToken.None);
        var runner = new GitHubRunLogFilterRunner(api, true, cache);

        var (jobs, err) = await runner.TryGetOrFetchJobsAsync("owner", "repo", "42", false, CancellationToken.None);
        err.Should().BeNull();
        jobs.Should().OnlyContain(j => j.Status == "completed");
        api.CallLog.Should().ContainSingle("脏缓存应被判定为 miss 并重新拉取");
    }
}
