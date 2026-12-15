namespace Composition.Tests.Commands;

/// <summary>
/// /reset-config 命令单元测试 — 覆盖 all(全部重置+文件不存在提示)/空参默认 all/
/// auth 清空/trust 清空/onboarding 删除/未知选项提示
/// <para>jccDir 与命令侧同公式(UserProfile + AppDataFolder),写入经 InMemoryFileSystem 0磁盘IO</para>
/// </summary>
[Collection("command-output")]
public sealed class ResetConfigCommandTest {
    private static readonly string JccDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), AppDataConstants.AppDataFolder);
    private static readonly string AuthFile = Path.Combine(JccDir, AppDataConstants.AuthFileName);
    private static readonly string TrustFile = Path.Combine(JccDir, AppDataConstants.TrustedFoldersFileName);
    private static readonly string OnboardingFile = Path.Combine(JccDir, "onboarding_complete.json");

    /// <summary>确认回调可注入 — TASK214 起 /reset-config 需确认（交互确认或 --yes 显式确认）。</summary>
    private static ChatCommandContext CreateContext(IFileSystem fs, string arguments, Func<string, bool>? confirm = null) {
        var services = CommandTestHarness.CreateServices(fileSystem: fs);
        return CommandTestHarness.CreateContext(services, arguments: arguments, confirm: confirm);
    }

    /// <summary>非交互显式确认（--yes）— 等价于用户在确认框选「是」。</summary>
    private static ChatCommandContext CreateConfirmedContext(IFileSystem fs, string arguments) =>
        CreateContext(fs, arguments.EndsWith("--yes", StringComparison.Ordinal) ? arguments : $"{arguments} --yes".Trim());

    [Fact]
    public async Task Execute_All_ResetsEveryConfigFile() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync(AuthFile, "{\"openai\":\"sk-key\"}");
        await fs.WriteAllTextAsync(TrustFile, "{\"folders\":[\"dir-a\"]}");
        await fs.WriteAllTextAsync(OnboardingFile, "{\"completed\":true}");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateConfirmedContext(fs, "all")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("重置所有配置文件...");
        output.Should().Contain("✓ 所有配置已重置");
        output.Should().Contain("✓ auth.yml 已清空");
        output.Should().Contain("✓ trusted_folders.json 已清空");
        output.Should().Contain("✓ onboarding_complete.json 已删除");
        (await fs.ReadAllTextAsync(AuthFile)).Should().Be("{}");
        (await fs.ReadAllTextAsync(TrustFile)).Should().Be("{\"folders\":[]}");
        fs.FileExists(OnboardingFile).Should().BeFalse("onboarding 完成标记应被删除");
    }

    [Fact]
    public async Task Execute_EmptyArgs_DefaultsToAllScope() {
        var fs = TestFileSystem.Current;

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateConfirmedContext(fs, "")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("重置所有配置文件...", "空参应默认 all 范围");
        output.Should().Contain("· auth.yml 不存在", "auth 文件缺失时应提示而非报错");
    }

    [Fact]
    public async Task Execute_Auth_ClearsAuthFileContent() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync(AuthFile, "{\"openai\":\"sk-key\",\"anthropic\":\"sk-2\"}");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateConfirmedContext(fs, "auth")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("✓ auth.yml 已清空");
        (await fs.ReadAllTextAsync(AuthFile)).Should().Be("{}", "auth 重置应写入空对象");
    }

    [Fact]
    public async Task Execute_Auth_FileMissing_ShowsNotice() {
        var fs = TestFileSystem.Current;

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateConfirmedContext(fs, "auth")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("· auth.yml 不存在");
    }

    [Fact]
    public async Task Execute_Trust_ClearsTrustedFoldersFile() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync(TrustFile, "{\"folders\":[\"dir-a\",\"dir-b\"]}");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateConfirmedContext(fs, "trust")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("✓ trusted_folders.json 已清空");
        (await fs.ReadAllTextAsync(TrustFile)).Should().Be("{\"folders\":[]}");
    }

    [Fact]
    public async Task Execute_Onboarding_DeletesMarkerFile() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync(OnboardingFile, "{\"completed\":true}");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateConfirmedContext(fs, "onboarding")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("✓ onboarding_complete.json 已删除");
        fs.FileExists(OnboardingFile).Should().BeFalse();
    }

    [Fact]
    public async Task Execute_Onboarding_FileMissing_ShowsNotice() {
        var fs = TestFileSystem.Current;

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateConfirmedContext(fs, "onboarding")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("· onboarding_complete.json 不存在");
    }

    [Fact]
    public async Task Execute_UnknownScope_ShowsAvailableOptions() {
        var fs = TestFileSystem.Current;

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateConfirmedContext(fs, "bogus")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知选项: bogus");
        output.Should().Contain("可用选项: all, auth, settings, trust, onboarding",
            "错误提示应引导用户使用正确选项");
    }

    /// <summary>
    /// 未知范围必须在弹确认框前被拒绝：旧实现先问「确认重置 bogus 配置？」，
    /// 用户确认后才发现选项不存在，破坏性操作的确认语义被浪费。
    /// </summary>
    [Fact]
    public async Task Execute_UnknownScope_DoesNotAskForConfirmation() {
        var fs = TestFileSystem.Current;
        var asked = false;

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateContext(fs, "bogus", _ => { asked = true; return true; })));

        result.ShouldContinue.Should().BeTrue();
        asked.Should().BeFalse("非法范围不应进入确认流程");
        output.Should().Contain("未知选项: bogus");
    }

    [Fact]
    public async Task Execute_ScopeIsCaseInsensitive() {
        var fs = TestFileSystem.Current;

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateConfirmedContext(fs, "AUTH")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("auth.yml", "scope 参数应 ToLowerInvariant 归一匹配");
    }

    /// <summary>
    /// TASK214：破坏性命令必须确认 —— 交互确认返回「否」时不改动任何文件。
    /// 修复前 `/reset-config` 一条命令即清空 auth.yml、删 onboarding 标记，无任何确认。
    /// </summary>
    [Fact]
    public async Task Execute_ConfirmRejected_LeavesFilesUntouched() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync(AuthFile, "{\"openai\":\"sk-key\"}");
        var asked = string.Empty;

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateContext(fs, "all", message => { asked = message; return false; })));

        result.ShouldContinue.Should().BeTrue();
        asked.Should().Contain("确认重置", "应先向用户发起确认");
        output.Should().Contain("已取消 — 配置未改动");
        output.Should().Contain("--yes", "取消提示要指出非交互场景的显式确认方式");
        (await fs.ReadAllTextAsync(AuthFile)).Should().Be("{\"openai\":\"sk-key\"}", "确认被拒后 auth.yml 不得变化");
    }

    /// <summary>无确认通道（管道/MCP）默认拒绝，不做静默破坏。</summary>
    [Fact]
    public async Task Execute_NoConfirmChannel_RefusesByDefault() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync(AuthFile, "{\"openai\":\"sk-key\"}");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateContext(fs, "all")));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已取消 — 配置未改动");
        (await fs.ReadAllTextAsync(AuthFile)).Should().Be("{\"openai\":\"sk-key\"}");
    }

    /// <summary>取消提示里的 --yes 示例必须带用户刚输入的范围：照抄 all 会把 settings 重置变成全量重置。</summary>
    [Fact]
    public async Task Execute_NoConfirmChannel_SuggestsSameScopeWithYes() {
        var fs = TestFileSystem.Current;

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateContext(fs, "settings")));

        output.Should().Contain("/reset-config settings --yes");
        output.Should().NotContain("/reset-config all --yes");
    }

    /// <summary>交互确认返回「是」时正常执行。</summary>
    [Fact]
    public async Task Execute_ConfirmAccepted_ResetsFiles() {
        var fs = TestFileSystem.Current;
        await fs.WriteAllTextAsync(AuthFile, "{\"openai\":\"sk-key\"}");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ResetConfigCommand().ExecuteAsync(CreateContext(fs, "auth", _ => true)));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("✓ auth.yml 已清空");
        (await fs.ReadAllTextAsync(AuthFile)).Should().Be("{}");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new ResetConfigCommand();
        cmd.Name.Should().Be("reset-config");
        cmd.Usage.Should().StartWith("/reset-config");
        cmd.Usage.Should().Contain("--yes", "显式确认方式要写进用法，否则非交互用户无法通过");
    }
}
