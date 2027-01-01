namespace Host.Tests.ChatCommands;

public sealed class ThemeCommandTests {
    [Fact]
    public void Name_Should_Be_theme() {
        var cmd = new ThemeCommand();
        cmd.Name.Should().Be("theme");
    }

    [Fact]
    public void Description_Should_Not_Be_Empty() {
        var cmd = new ThemeCommand();
        cmd.Description.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Usage_Should_Start_With_Slash() {
        var cmd = new ThemeCommand();
        cmd.Usage.Should().StartWith("/theme");
    }

    [Fact]
    public void IsHidden_Should_Be_False() {
        var cmd = new ThemeCommand();
        cmd.IsHidden.Should().BeFalse();
    }

    [Fact]
    public void Aliases_Should_Contain_Color() {
        var cmd = new ThemeCommand();
        cmd.Aliases.Should().BeEquivalentTo(["color"], "/color 已并入 /theme 作为别名（TASK185 B5）");
    }

    [Fact]
    public async Task Execute_Show_Should_Return_Continue() {
        var cmd = new ThemeCommand();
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

    [Fact]
    public async Task Execute_Show_With_Invalid_Theme_Should_Return_Continue() {
        var cmd = new ThemeCommand();
        var context = new ChatCommandContext {
            Arguments = "invalid",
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
    [InlineData("dark-daltonized")]
    [InlineData("light-daltonized")]
    [InlineData("dark-ansi")]
    [InlineData("light-ansi")]
    [InlineData("catppuccin")]
    [InlineData("tokyo-night")]
    [InlineData("nord")]
    [InlineData("rose-pine")]
    [InlineData("gruvbox")]
    public void KnownThemeNames_ParseToEnum(string value) {
        ThemeKindExtensions.FromValue(value).Should().NotBeNull();
    }

    [Fact]
    public void Usage_ListsAllAdaptiveThemeNames() {
        var cmd = new ThemeCommand();
        cmd.Usage.Should().Contain("catppuccin");
        cmd.Usage.Should().Contain("tokyo-night");
        cmd.Usage.Should().Contain("nord");
        cmd.Usage.Should().Contain("rose-pine");
        cmd.Usage.Should().Contain("gruvbox");
    }
}