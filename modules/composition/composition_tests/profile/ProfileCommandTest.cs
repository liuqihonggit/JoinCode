namespace Composition.Tests.Commands;

/// <summary>
/// /profile 命令单元测试 — 多余参数不得拼成 Profile 名去找「未知 Profile」。
/// </summary>
[Collection("command-output")]
public sealed class ProfileCommandTest {
    [Fact]
    public async Task Execute_WithExtraArguments_ShowsUnknownArgumentWithoutSwitching() {
        var profileManager = new Mock<IProfileManager>();
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(profileManager.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "base extra");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ProfileCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知参数: extra");
        output.Should().NotContain("未知 Profile: base extra", "多余参数不能被拼成 Profile 名");
        profileManager.Verify(
            p => p.SwitchAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never, "参数有误时不得切换 Profile");
    }

    [Fact]
    public async Task Execute_HelpFlag_ShowsUsageBeforeServiceLookup() {
        var services = CommandTestHarness.CreateServices();
        var context = CommandTestHarness.CreateContext(services, arguments: "--help");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ProfileCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /profile [名称|list]");
        output.Should().NotContain("未知 Profile: --help", "帮助旗标不能当成 Profile 名");
        output.Should().NotContain("ProfileManager 服务未初始化", "查询帮助不需要 ProfileManager");
    }
}
