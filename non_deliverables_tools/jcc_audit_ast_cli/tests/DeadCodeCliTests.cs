namespace JccAuditCli.Tests;

/// <summary>
/// deadcode 子命令参数解析与用法边界测试。
/// </summary>
public sealed class DeadCodeCliTests {
    [Fact]
    public void Parse_Audit_With_Positional_Path_Succeeds() {
        var outcome = DeadCodeOptionsParser.Parse(["audit", "repo.slnx", "--format", "text", "--jobs", "4"]);

        outcome.Status.Should().Be(DeadCodeParseStatus.Ok);
        outcome.Options!.Command.Should().Be("audit");
        outcome.Options.Path.Should().Be("repo.slnx");
        outcome.Options.Format.Should().Be("text");
        outcome.Options.Jobs.Should().Be(4);
        outcome.Options.FailOn.Should().Be("none");
        outcome.Options.Simd.Should().Be("auto");
    }

    [Fact]
    public void Parse_Audit_With_Path_Option_Succeeds() {
        var outcome = DeadCodeOptionsParser.Parse(["analyze", "--path", "proj.csproj", "--fail-on", "new", "--simd", "off"]);

        outcome.Status.Should().Be(DeadCodeParseStatus.Ok);
        outcome.Options!.Path.Should().Be("proj.csproj");
        outcome.Options.FailOn.Should().Be("new");
        outcome.Options.Simd.Should().Be("off");
    }

    [Fact]
    public void Parse_Empty_Is_UsageError() {
        var outcome = DeadCodeOptionsParser.Parse([]);

        outcome.Status.Should().Be(DeadCodeParseStatus.UsageError);
        outcome.Message.Should().Contain("缺少子命令");
    }

    [Fact]
    public void Parse_Help_Is_Help() {
        var outcome = DeadCodeOptionsParser.Parse(["--help"]);

        outcome.Status.Should().Be(DeadCodeParseStatus.Help);
    }

    [Fact]
    public void Parse_Missing_Path_Is_UsageError() {
        var outcome = DeadCodeOptionsParser.Parse(["audit", "--format", "json"]);

        outcome.Status.Should().Be(DeadCodeParseStatus.UsageError);
        outcome.Message.Should().Contain("需要目标路径");
    }

    [Fact]
    public void Parse_Unknown_Option_Is_UsageError() {
        var outcome = DeadCodeOptionsParser.Parse(["audit", "repo.slnx", "--nope", "1"]);

        outcome.Status.Should().Be(DeadCodeParseStatus.UsageError);
        outcome.Message.Should().Contain("未知选项");
    }

    [Fact]
    public void Parse_Invalid_Enum_Is_UsageError() {
        DeadCodeOptionsParser.Parse(["audit", "repo.slnx", "--format", "xml"]).Status.Should().Be(DeadCodeParseStatus.UsageError);
        DeadCodeOptionsParser.Parse(["audit", "repo.slnx", "--fail-on", "maybe"]).Status.Should().Be(DeadCodeParseStatus.UsageError);
        DeadCodeOptionsParser.Parse(["audit", "repo.slnx", "--simd", "on"]).Status.Should().Be(DeadCodeParseStatus.UsageError);
        DeadCodeOptionsParser.Parse(["audit", "repo.slnx", "--jobs", "0"]).Status.Should().Be(DeadCodeParseStatus.UsageError);
    }

    [Fact]
    public void Parse_Explain_Requires_Symbol_And_Path() {
        var missingSymbol = DeadCodeOptionsParser.Parse(["explain", "--path", "repo.slnx"]);
        var missingPath = DeadCodeOptionsParser.Parse(["explain", "FixtureApp.Program.DeadPrivate"]);
        var ok = DeadCodeOptionsParser.Parse(["explain", "FixtureApp.Program.DeadPrivate", "--path", "repo.slnx"]);

        missingSymbol.Status.Should().Be(DeadCodeParseStatus.UsageError);
        missingPath.Status.Should().Be(DeadCodeParseStatus.UsageError);
        ok.Status.Should().Be(DeadCodeParseStatus.Ok);
        ok.Options!.Symbol.Should().Be("FixtureApp.Program.DeadPrivate");
        ok.Options.Path.Should().Be("repo.slnx");
    }

    [Fact]
    public async Task Run_Without_Arguments_Returns_UsageError() {
        var exitCode = await DeadCodeCli.RunAsync([]);

        exitCode.Should().Be(DeadCodeExitCodes.UsageError);
    }

    [Fact]
    public async Task Run_Help_Returns_Ok() {
        var exitCode = await DeadCodeCli.RunAsync(["--help"]);

        exitCode.Should().Be(DeadCodeExitCodes.Ok);
    }
}