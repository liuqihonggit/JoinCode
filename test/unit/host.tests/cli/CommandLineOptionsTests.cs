namespace Host.Tests.Cli;

public sealed class CommandLineOptionsTests {
    [Fact]
    public void DefaultOptions_ShouldHaveExpectedDefaults() {
        var options = new CommandLineOptions();

        options.ShowHelp.Should().BeFalse();
        options.ShowVersion.Should().BeFalse();
        options.PipeName.Should().BeNull();
        options.IsPipeMode.Should().BeFalse();
        options.NonInteractive.Should().BeFalse();
        options.TrustWorkspace.Should().BeFalse();
        options.Prompt.Should().BeNull();
        options.Model.Should().BeNull();
        options.ForceInteractive.Should().BeFalse();
        options.AwaitTimeoutSeconds.Should().BeNull();
        options.DebugLog.Should().BeFalse();
    }

    [Fact]
    public void IsNonInteractiveMode_WithPrompt_ShouldBeTrue() {
        var options = new CommandLineOptions { Prompt = "hello" };

        options.IsNonInteractiveMode.Should().BeTrue();
    }

    [Fact]
    public void IsNonInteractiveMode_WithNonInteractiveFlag_ShouldBeTrue() {
        var options = new CommandLineOptions { NonInteractive = true };

        options.IsNonInteractiveMode.Should().BeTrue();
    }

    [Fact]
    public void IsNonInteractiveMode_WithForceInteractive_ShouldOverrideNonInteractive() {
        var options = new CommandLineOptions { NonInteractive = true, ForceInteractive = true };

        options.IsNonInteractiveMode.Should().BeFalse();
    }

    [Fact]
    public void NeedsConfigHotReload_WithPrompt_ShouldBeFalse() {
        // 一次性 -p 进程跑完即退出：热重载没有消费者，watch root 的 Dispose 反而卡在退出链上
        var options = new CommandLineOptions { Prompt = "并行编写三个模块的文档" };

        options.NeedsConfigHotReload.Should().BeFalse();
    }

    [Fact]
    public void NeedsConfigHotReload_WithNonInteractiveFlag_ShouldBeFalse() {
        var options = new CommandLineOptions { NonInteractive = true };

        options.NeedsConfigHotReload.Should().BeFalse();
    }

    [Fact]
    public void NeedsConfigHotReload_Interactive_ShouldBeTrue() {
        var options = new CommandLineOptions();

        options.NeedsConfigHotReload.Should().BeTrue();
    }

    [Fact]
    public void NeedsConfigHotReload_WithForceInteractive_ShouldBeTrue() {
        var options = new CommandLineOptions { NonInteractive = true, ForceInteractive = true };

        options.NeedsConfigHotReload.Should().BeTrue();
    }

    [Fact]
    public void IsPipeMode_WithPipeName_ShouldBeTrue() {
        var options = new CommandLineOptions { PipeName = "test-pipe" };

        options.IsPipeMode.Should().BeTrue();
    }

    [Fact]
    public void IsPipeMode_WithEmptyPipeName_ShouldBeFalse() {
        var options = new CommandLineOptions { PipeName = "" };

        options.IsPipeMode.Should().BeFalse();
    }

    [Fact]
    public void AwaitTimeoutSeconds_WithValidValue_ShouldBeSet() {
        var options = new CommandLineOptions { AwaitTimeoutSeconds = 5 };

        options.AwaitTimeoutSeconds.Should().Be(5);
    }

    [Fact]
    public void CliArgParser_ParseHelp_ShouldSetHelp() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Help });

        result.Help.Should().BeTrue();
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseVersion_ShouldSetVersion() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Version });

        result.Version.Should().BeTrue();
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParsePrompt_ShouldSetPrompt() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Prompt, "hello world" });

        result.Prompt.Should().Be("hello world");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseShortPrompt_ShouldSetPrompt() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.PromptAlias__p, "test" });

        result.Prompt.Should().Be("test");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseModel_ShouldSetModel() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Model, "gpt-4o" });

        result.Model.Should().Be("gpt-4o");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseTrust_ShouldSetTrust() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Trust });

        result.Trust.Should().BeTrue();
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseNonInteractive_ShouldSetNonInteractive() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.NonInteractive });

        result.NonInteractive.Should().BeTrue();
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseForceInteractive_ShouldSetForceInteractive() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.ForceInteractive });

        result.ForceInteractive.Should().BeTrue();
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseAwait_ShouldSetAwait() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Await, "10" });

        result.Await.Should().Be("10");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseDebugLog_ShouldSetDebugLog() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.DebugLog });

        result.DebugLog.Should().BeTrue();
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParsePipe_ShouldSetPipe() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Pipe, "my-pipe" });

        result.Pipe.Should().Be("my-pipe");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseMultipleOptions_ShouldSetAll() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Trust, JccCliArgEnumConstants.Model, "gpt-4o" });

        result.Trust.Should().BeTrue();
        result.Model.Should().Be("gpt-4o");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseEmpty_ShouldHaveNoErrors() {
        var result = CliArgParser.Parse(Array.Empty<string>());

        result.HasError.Should().BeFalse();
        result.Help.Should().BeFalse();
        result.Version.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseContinue_ShouldSetContinue() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Continue });

        result.Continue.Should().BeTrue();
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseShortContinue_ShouldSetContinue() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.ContinueAlias__c });

        result.Continue.Should().BeTrue();
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseResume_ShouldSetResume() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Resume, "session-abc" });

        result.Resume.Should().Be("session-abc");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseShortResume_ShouldSetResume() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.ResumeAlias__r, "abc-123" });

        result.Resume.Should().Be("abc-123");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParsePermissionMode_ShouldSetPermissionMode() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.PermissionMode, "plan" });

        result.PermissionMode.Should().Be("plan");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseSettings_ShouldSetSettings() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.Settings, "./flag-settings.json" });

        result.Settings.Should().Be("./flag-settings.json");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseDangerouslySkipPermissions_ShouldSetFlag() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.DangerouslySkipPermissions });

        result.DangerouslySkipPermissions.Should().BeTrue();
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CommandLineOptions_DefaultPermissionMode_ShouldBeNull() {
        var options = new CommandLineOptions();

        options.PermissionMode.Should().BeNull();
        options.DangerouslySkipPermissions.Should().BeFalse();
    }

    [Fact]
    public void CommandLineOptions_DefaultContinueSession_ShouldBeFalse() {
        var options = new CommandLineOptions();

        options.ContinueSession.Should().BeFalse();
        options.ResumeSessionId.Should().BeNull();
    }

    [Fact]
    public void CliArgParser_ParseAllowedTools_ShouldSetAllowedTools() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.AllowedTools, "Read,Edit,Bash(git:*)" });

        result.AllowedTools.Should().Be("Read,Edit,Bash(git:*)");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseDisallowedTools_ShouldSetDisallowedTools() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.DisallowedTools, "WebFetch Write" });

        result.DisallowedTools.Should().Be("WebFetch Write");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CommandLineOptions_DefaultAllowedTools_ShouldBeEmpty() {
        var options = new CommandLineOptions();

        options.Tools.Allowed.Should().NotBeNull();
        options.Tools.Allowed.Should().BeEmpty();
        options.Tools.Denied.Should().NotBeNull();
        options.Tools.Denied.Should().BeEmpty();
    }

    [Fact]
    public void CliArgParser_ParseSystemPrompt_ShouldSetSystemPrompt() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.SystemPrompt, "你是一个测试助手" });

        result.SystemPrompt.Should().Be("你是一个测试助手");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CliArgParser_ParseAppendSystemPrompt_ShouldSetAppendSystemPrompt() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.AppendSystemPrompt, "使用简洁回复" });

        result.AppendSystemPrompt.Should().Be("使用简洁回复");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CommandLineOptions_DefaultSystemPrompt_ShouldBeNull() {
        var options = new CommandLineOptions();

        options.SystemPrompt.Should().BeNull();
        options.AppendSystemPrompt.Should().BeNull();
    }

    [Fact]
    public void CliArgParser_ParseFile_ShouldSetPromptFile() {
        var result = CliArgParser.Parse(new[] { JccCliArgEnumConstants.PromptFile, "./prompt.txt" });

        result.PromptFile.Should().Be("./prompt.txt");
        result.HasError.Should().BeFalse();
    }

    [Fact]
    public void CommandLineOptions_DefaultPromptFile_ShouldBeNull() {
        var options = new CommandLineOptions();

        options.PromptFile.Should().BeNull();
    }

    [Fact]
    public void IsNonInteractiveMode_WithPromptFile_ShouldBeTrue() {
        var options = new CommandLineOptions { PromptFile = "./prompt.txt" };

        options.IsNonInteractiveMode.Should().BeTrue();
    }
}
