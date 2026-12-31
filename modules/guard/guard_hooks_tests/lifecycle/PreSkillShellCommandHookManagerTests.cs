namespace Core.Tests.Hooks.Lifecycle;

/// <summary>
/// PreSkillShellCommand hook 管理器与内联命令提取测试 — 对齐 Claude Code 2.1.332：
/// 提取 / 剥离 !`cmd` 内联命令；总开关关闭不派发；hook 阻止时按剥离子开关决定是否从正文移除。
/// </summary>
public class PreSkillShellCommandHookManagerTests {
    private const string Sample = "先看状态：!`git status`，再构建：!`dotnet build`。";

    private static Mock<IHookOrchestrator> SetupOrchestrator(bool blocking, out Func<Dictionary<string, JsonElement>?> captured) {
        Dictionary<string, JsonElement>? payload = null;
        var orchestrator = new Mock<IHookOrchestrator>();
        orchestrator.Setup(o => o.ExecuteHooksAsync(
                HookEvent.PreSkillShellCommand,
                It.IsAny<Dictionary<string, JsonElement>>(),
                It.IsAny<string?>(),
                It.IsAny<SessionId?>(),
                It.IsAny<CancellationToken>()))
            .Returns((HookEvent _, Dictionary<string, JsonElement> body, string? _, SessionId? _, CancellationToken _) => {
                payload = body;
                return blocking
                    ? new[] { new HookResult { Outcome = HookOutcome.Blocking, Message = "禁止执行 shell" } }.ToAsyncEnumerable()
                    : AsyncEnumerable.Empty<HookResult>();
            });
        captured = () => payload;
        return orchestrator;
    }

    [Fact]
    public void InlineShellCommands_ExtractsAndRemovesRefused() {
        SkillInlineShellCommands.Extract(Sample).Should().Equal("git status", "dotnet build");
        SkillInlineShellCommands.Extract("!`ls` 和 !`ls`").Should().Equal("ls");
        SkillInlineShellCommands.Extract("没有内联命令").Should().BeEmpty();
        var cleaned = SkillInlineShellCommands.RemoveRefused(Sample, ["git status"]);
        cleaned.Should().Contain("[已拒绝执行内联 Shell 命令: git status]");
        cleaned.Should().Contain("!`dotnet build`");
    }

    [Fact]
    public async Task CheckAsync_HookBlocks_StripSwitchOn_RemovesRefusedCommands() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK");
        var prevStrip = Environment.GetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK_STRIP");
        try {
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK", "1");
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK_STRIP", "1");
            var orchestrator = SetupOrchestrator(blocking: true, out var captured);
            await using var manager = new PreSkillShellCommandHookManager(orchestrator.Object);

            var decision = await manager.CheckAsync("deploy", Sample);

            decision.Refused.Should().Equal("git status", "dotnet build");
            decision.Message.Should().Be("禁止执行 shell");
            decision.Content.Should().NotContain("!`git status`");
            decision.Content.Should().Contain("已拒绝执行内联 Shell 命令");
            captured()!["skill_name"].GetString().Should().Be("deploy");
        } finally {
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK", prevMaster);
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK_STRIP", prevStrip);
        }
    }

    [Fact]
    public async Task CheckAsync_HookBlocks_StripSwitchOff_KeepsContentButReportsMessage() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK");
        var prevStrip = Environment.GetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK_STRIP");
        try {
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK", "1");
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK_STRIP", "0");
            var orchestrator = SetupOrchestrator(blocking: true, out _);
            await using var manager = new PreSkillShellCommandHookManager(orchestrator.Object);

            var decision = await manager.CheckAsync("deploy", Sample);

            decision.Message.Should().Be("禁止执行 shell");
            decision.Content.Should().Be(Sample);
            decision.Refused.Should().BeEmpty();
        } finally {
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK", prevMaster);
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK_STRIP", prevStrip);
        }
    }

    [Fact]
    public async Task CheckAsync_MasterOff_DoesNotDispatchHooks() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK");
        try {
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK", "0");
            var orchestrator = new Mock<IHookOrchestrator>();
            await using var manager = new PreSkillShellCommandHookManager(orchestrator.Object);

            var decision = await manager.CheckAsync("deploy", Sample);

            decision.Content.Should().Be(Sample);
            decision.Message.Should().BeNull();
            orchestrator.Verify(o => o.ExecuteHooksAsync(
                It.IsAny<HookEvent>(), It.IsAny<Dictionary<string, JsonElement>>(), It.IsAny<string?>(),
                It.IsAny<SessionId?>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK", prevMaster);
        }
    }
}
