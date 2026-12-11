namespace Host.Tests.ChatCommands;

public sealed class EnvCommandTests {
    [Fact]
    public void Name_Should_Be_env() {
        var cmd = new EnvCommand();
        cmd.Name.Should().Be("env");
    }

    [Fact]
    public void Description_Should_Not_Be_Empty() {
        var cmd = new EnvCommand();
        cmd.Description.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Usage_Should_Start_With_Slash() {
        var cmd = new EnvCommand();
        cmd.Usage.Should().StartWith("/env");
    }

    [Fact]
    public void IsHidden_Should_Be_False() {
        var cmd = new EnvCommand();
        cmd.IsHidden.Should().BeFalse();
    }

    [Fact]
    public async Task Execute_NoArgs_Should_List_All_Env_Vars() {
        var cmd = new EnvCommand();
        var context = new ChatCommandContext {
            Arguments = "",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }),
        };

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
    }

    [Theory]
    [InlineData("DEEPSEEK_API_KEY", true)]
    [InlineData("OPENAI_API_KEY", true)]
    [InlineData("MY_SECRET", true)]
    [InlineData("GH_TOKEN", true)]
    [InlineData("DB_PASSWORD", true)]
    [InlineData("SSH_AUTH_SOCK", true)]
    [InlineData("CODEARTS_CLI_AK", true)]
    [InlineData("CODEARTS_CLI_SK", true)]
    [InlineData("TASK", false)]
    [InlineData("DISK", false)]
    [InlineData("PATH", false)]
    [InlineData("JCC_MODEL_ID", false)]
    public void IsSensitiveName_Should_Classify_Credentials(string name, bool expected) {
        EnvCommand.IsSensitiveName(name).Should().Be(expected, "凭据类变量必须识别并脱敏");
    }

    [Fact]
    public void MaskSensitiveValue_Should_Keep_Prefix_Suffix_Only() {
        EnvCommand.MaskSensitiveValue("sk-3b4da4db0bf647638e6ef5c3d80a5856")
            .Should().Be("sk-3***5856", "保留首尾 4 位便于识别密钥，中段必须隐藏");
        EnvCommand.MaskSensitiveValue("short").Should().Be("***", "过短的值整体隐藏");
    }

    [Fact]
    public async Task Execute_WithFilter_Should_Filter_Vars() {
        var cmd = new EnvCommand();
        var context = new ChatCommandContext {
            Arguments = "JCC",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }),
        };

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
    }
}