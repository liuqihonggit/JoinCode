namespace Gh.Tests;

public sealed partial class GitHubToolHandlersTests {
    private const string TwoFailedJobsJson = """{"jobs":[{"id":11,"name":"alpha","status":"completed","conclusion":"failure"},{"id":22,"name":"beta","status":"completed","conclusion":"failure"}]}""";

    /// <summary>缺陷回归: --log-failed 配合 --job 只拉指定失败 job（此前 job_id 被忽略，仍汇总全部失败 job）。</summary>
    [Fact]
    public async Task RunView_LogFailed_WithJobId_FiltersSingleFailedJob() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = """{"id":42}""" });
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = TwoFailedJobsJson });
        _api.NextLogLines = "##[error] beta failed\nline".Split('\n');

        var result = await _handler.GhRunViewAsync("42", job_id: "22", log_failed: true, max_lines: 40, common: new GitHubCommonOptions { Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText();
        text.Should().Contain("beta");
        text.Should().NotContain("alpha", "指定单个失败 job 时不应再汇总/下载其他失败 job");
    }

    /// <summary>--log-failed + --job 传入非失败 job 时给出失败 job 清单与下一步引导，而不是空结果。</summary>
    [Fact]
    public async Task RunView_LogFailed_JobIdNotInFailed_ReturnsFailedListGuidance() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = """{"id":42}""" });
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = TwoFailedJobsJson });
        _api.NextLogLines = "##[error] unused".Split('\n');

        var result = await _handler.GhRunViewAsync("42", job_id: "99", log_failed: true, max_lines: 40, common: new GitHubCommonOptions { Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText();
        text.Should().Contain("不在本 run 的失败 job");
        text.Should().Contain("alpha").And.Contain("beta");
        text.Should().Contain("expand=steps job_id=");
    }

    /// <summary>--job 非数字时明确报错，避免静默忽略。</summary>
    [Fact]
    public async Task RunView_LogFailed_InvalidJobId_FailsWithGuidance() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = """{"id":42}""" });
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = TwoFailedJobsJson });
        _api.NextLogLines = "##[error] unused".Split('\n');

        var result = await _handler.GhRunViewAsync("42", job_id: "not-a-number", log_failed: true, max_lines: 40, common: new GitHubCommonOptions { Repo = "owner/repo" });

        result.IsError.Should().BeTrue();
        result.GetFirstText().Should().Contain("job_id 无法解析为数字 ID");
    }
}
