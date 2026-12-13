namespace Gh.Tests;

public sealed partial class GitHubToolHandlersTests {
    [Fact]
    public async Task RepoCreate_WithSource_InitsGitAndAddsRemote() {
        var api = new FakeGitHubApiClient { NextResponse = new GitHubApiResponse { Success = true, StatusCode = 201, Body = """{"full_name":"o/myrepo"}""" } };
        var git = new FakeGitCommandRunner();
        var handler = CreateHandlerWithGitAndApi(git, api);

        await handler.GhRepoCreateAsync("myrepo", source: "/some/path");

        git.ExecutedCommands.Should().Contain("init");
        git.ExecutedCommands.Should().Contain(c => c.Contains("remote add origin") && c.Contains("myrepo"));
    }

    [Fact]
    public async Task RepoCreate_WithSourceAndPush_PushesToRemote() {
        var api = new FakeGitHubApiClient { NextResponse = new GitHubApiResponse { Success = true, StatusCode = 201, Body = """{"full_name":"o/myrepo"}""" } };
        var git = new FakeGitCommandRunner();
        var handler = CreateHandlerWithGitAndApi(git, api);

        await handler.GhRepoCreateAsync("myrepo", source: "/some/path", push: true);

        git.ExecutedCommands.Should().Contain("init");
        git.ExecutedCommands.Should().Contain(c => c.Contains("remote add origin"));
        git.ExecutedCommands.Should().Contain("push -u origin HEAD");
    }

    [Fact]
    public async Task RepoCreate_WithSourceEmpty_UsesWorkingDir() {
        var api = new FakeGitHubApiClient { NextResponse = new GitHubApiResponse { Success = true, StatusCode = 201, Body = """{"full_name":"o/myrepo"}""" } };
        var git = new FakeGitCommandRunner();
        var handler = CreateHandlerWithGitAndApi(git, api);

        await handler.GhRepoCreateAsync("myrepo", source: "", common: new GitHubCommonOptions { WorkingDir = "/my/work" });

        git.ExecutedCommands.Should().Contain("init");
    }

    [Fact]
    public async Task RepoCreate_WithSource_NoPush_DoesNotPush() {
        var api = new FakeGitHubApiClient { NextResponse = new GitHubApiResponse { Success = true, StatusCode = 201, Body = """{"full_name":"o/myrepo"}""" } };
        var git = new FakeGitCommandRunner();
        var handler = CreateHandlerWithGitAndApi(git, api);

        await handler.GhRepoCreateAsync("myrepo", source: "/some/path");

        git.ExecutedCommands.Should().NotContain("push -u origin HEAD");
    }

    [Fact]
    public async Task RepoCreate_WithSource_CaseConflict_AppendsAdvisory() {
        var api = new FakeGitHubApiClient { NextResponse = new GitHubApiResponse { Success = true, StatusCode = 201, Body = """{"full_name":"o/myrepo"}""" } };
        var git = new FakeGitCommandRunner();
        git.Results["config --get core.ignorecase"] = new GitCommandResult { Success = true, Output = "true", ExitCode = 0 };
        git.Results["ls-files -z"] = new GitCommandResult { Success = true, Output = "src/Foo.cs\0src/foo.cs\0", ExitCode = 0 };
        var handler = CreateHandlerWithGitAndApi(git, api);

        var result = await handler.GhRepoCreateAsync("myrepo", source: "/some/path");

        var text = result.GetFirstText();
        text.Should().Contain("仅大小写差异路径: 1 组");
        text.Should().Contain("src/Foo.cs ↔ src/foo.cs");
        text.Should().Contain("git mv 两步法");
    }

    [Fact]
    public async Task RepoCreate_WithSource_NoConflict_AppendsCleanAdvisory() {
        var api = new FakeGitHubApiClient { NextResponse = new GitHubApiResponse { Success = true, StatusCode = 201, Body = """{"full_name":"o/myrepo"}""" } };
        var git = new FakeGitCommandRunner();
        git.Results["config --get core.ignorecase"] = new GitCommandResult { Success = true, Output = "true", ExitCode = 0 };
        var handler = CreateHandlerWithGitAndApi(git, api);

        var result = await handler.GhRepoCreateAsync("myrepo", source: "/some/path");

        result.GetFirstText().Should().Contain("仅大小写差异路径: 无");
    }

    [Fact]
    public async Task RepoCreate_WithSource_AuditDisabled_NoAdvisory() {
        using var env = EnvVarScope.Set("JCC_REPO_CASE_AUDIT", "0");
        var api = new FakeGitHubApiClient { NextResponse = new GitHubApiResponse { Success = true, StatusCode = 201, Body = """{"full_name":"o/myrepo"}""" } };
        var git = new FakeGitCommandRunner();
        var handler = CreateHandlerWithGitAndApi(git, api);

        var result = await handler.GhRepoCreateAsync("myrepo", source: "/some/path");

        result.GetFirstText().Should().NotContain("仓库大小写体检");
    }
}
