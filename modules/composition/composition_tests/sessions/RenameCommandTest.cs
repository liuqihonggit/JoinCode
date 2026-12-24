namespace Composition.Tests.Commands;

/// <summary>
/// /rename 会话边界 — slash_call 无活跃会话时不能把空 sessionId 传给 TranscriptService。
/// </summary>
[Collection("command-output")]
public sealed class RenameCommandTest {
    [Fact]
    public async Task Execute_WithoutSession_ShowsNoActiveSessionWithoutRawException() {
        var services = CommandTestHarness.CreateServices();
        var context = CommandTestHarness.CreateContext(services, arguments: "新名字", sessionId: SessionId.Empty);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new RenameCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("当前无活跃会话，无法重命名");
        output.Should().Contain("/resume");
        output.Should().NotContain("sessionId", "不应把 .NET 参数异常原文抛给用户");
    }

    [Fact]
    public async Task Execute_QuotedEmptyName_ShowsUsage() {
        var services = CommandTestHarness.CreateServices();
        var context = CommandTestHarness.CreateContext(services, arguments: "\"\"");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new RenameCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /rename <new-name>");
    }
}
