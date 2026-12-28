namespace McpToolRegistry.Tests;

/// <summary>
/// GitCommitAttributionGuardMiddleware 单元测试 — 验证 git_commit 的 AI 署名守卫与父开关覆盖。
/// </summary>
[Collection("ProjectFootprintGuardEnv")]
public class GitCommitAttributionGuardMiddlewareTest {
    private static ToolExecutionContext CommitContext(string message) => new() {
        ToolName = "git_commit",
        Arguments = new Dictionary<string, JsonElement> {
            ["message"] = JsonSerializer.SerializeToElement(message)
        }
    };

    [Fact]
    public void IsAiAttributionCommit_ClaudeTrailer_ReturnsTrue() {
        GitCommitAttributionGuardMiddleware.IsAiAttributionCommit(
            CommitContext("feat: x\n\nCo-Authored-By: Claude Opus 4.5 <noreply@anthropic.com>")).Should().BeTrue();
    }

    [Fact]
    public void IsAiAttributionCommit_NormalOrNonCommit_ReturnsFalse() {
        GitCommitAttributionGuardMiddleware.IsAiAttributionCommit(CommitContext("feat: 添加新功能")).Should().BeFalse();
        var bash = new ToolExecutionContext {
            ToolName = "bash",
            Arguments = new Dictionary<string, JsonElement> {
                ["message"] = JsonSerializer.SerializeToElement("Co-Authored-By: Claude <noreply@anthropic.com>")
            }
        };
        GitCommitAttributionGuardMiddleware.IsAiAttributionCommit(bash).Should().BeFalse();
    }

    [Fact]
    public async Task InvokeAsync_FlagOn_DeniesAiAttribution() {
        var previous = Environment.GetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD");
        try {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", null);
            await using var middleware = new GitCommitAttributionGuardMiddleware();
            var context = CommitContext("feat: x\n\nGenerated with Claude Code");
            var nextCalled = false;

            await middleware.InvokeAsync(context, (_, _) => {
                nextCalled = true;
                return Task.CompletedTask;
            }, CancellationToken.None);

            nextCalled.Should().BeFalse("命中 AI 署名应短路管道");
            context.Result.Should().NotBeNull();
            context.Result!.IsError.Should().BeTrue();
            context.PermissionDecision.Should().Be(PermissionDecision.Denied);
        } finally {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", previous);
        }
    }

    [Fact]
    public async Task InvokeAsync_SubFlagOff_AllowsAiAttribution() {
        var previous = Environment.GetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD");
        try {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", "0");
            await using var middleware = new GitCommitAttributionGuardMiddleware();
            var context = CommitContext("feat: x\n\nCo-Authored-By: Claude <noreply@anthropic.com>");
            var nextCalled = false;

            await middleware.InvokeAsync(context, (_, _) => {
                nextCalled = true;
                return Task.CompletedTask;
            }, CancellationToken.None);

            nextCalled.Should().BeTrue("子开关关闭应放行旧行为");
            context.Result.Should().BeNull();
        } finally {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", previous);
        }
    }

    [Fact]
    public async Task InvokeAsync_MasterOff_OverridesSubFlagOn() {
        var previousMaster = Environment.GetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_GUARD");
        var previousSub = Environment.GetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD");
        try {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_GUARD", "0");
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", "1");
            await using var middleware = new GitCommitAttributionGuardMiddleware();
            var context = CommitContext("feat: x 🤖 Generated with Claude Code");
            var nextCalled = false;

            await middleware.InvokeAsync(context, (_, _) => {
                nextCalled = true;
                return Task.CompletedTask;
            }, CancellationToken.None);

            nextCalled.Should().BeTrue("总开关关闭时子开关应回退旧行为");
            context.Result.Should().BeNull();
        } finally {
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_GUARD", previousMaster);
            Environment.SetEnvironmentVariable("JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD", previousSub);
        }
    }
}