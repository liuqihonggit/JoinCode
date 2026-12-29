namespace CliNodes.Tests;

/// <summary>
/// 基础工具统一入口规则 — jcc tool find/help/call 与首轮 tools 字段共用同一份基础工具描述：
/// 搜得到、调得动、拼错给相近建议，避免「示例写得能调、入口报未找到工具」的漂移（ADR 0265）。
/// </summary>
public sealed class BaseToolSurfaceTests {
    [Fact]
    public void Find_ById_ReturnsMatchingBaseToolOnly() {
        var registry = BaseToolRegistry.LoadDefault();

        var hits = BaseToolSurface.Find(registry, "read");

        var read = Assert.Single(hits);
        Assert.Equal("read", read.Id);
    }

    [Fact]
    public void Find_EmptyQuery_ReturnsAllBaseTools() {
        var registry = BaseToolRegistry.LoadDefault();

        var hits = BaseToolSurface.Find(registry, "  ");

        Assert.Equal(registry.Count, hits.Count);
    }

    [Fact]
    public void Find_UnknownKeyword_ReturnsEmpty() {
        var registry = BaseToolRegistry.LoadDefault();

        Assert.Empty(BaseToolSurface.Find(registry, "zzz_none"));
    }

    [Fact]
    public void Resolve_IsCaseInsensitive_AndUnknownReturnsNull() {
        var registry = BaseToolRegistry.LoadDefault();

        Assert.Equal("bash", BaseToolSurface.Resolve(registry, "BASH")?.Id);
        Assert.Null(BaseToolSurface.Resolve(registry, "file_read"));
    }

    [Fact]
    public void ExampleInvocation_SpellsRequiredParameters() {
        var registry = BaseToolRegistry.LoadDefault();

        var readEntry = BaseToolSurface.Resolve(registry, "read");
        var bashEntry = BaseToolSurface.Resolve(registry, "bash");
        ArgumentNullException.ThrowIfNull(readEntry);
        ArgumentNullException.ThrowIfNull(bashEntry);
        var read = BaseToolSurface.ExampleInvocation(readEntry);
        var bash = BaseToolSurface.ExampleInvocation(bashEntry);

        Assert.Equal("jcc tool call read --file_path <file_path>", read);
        Assert.Equal("jcc tool call bash --command <command>", bash);
    }

    [Fact]
    public void RenderFindHits_IsCallableAsWritten() {
        var registry = BaseToolRegistry.LoadDefault();

        var text = BaseToolSurface.RenderFindHits(BaseToolSurface.Find(registry, "read"));

        Assert.Contains("基础工具命中 1 个", text);
        Assert.Contains("jcc tool call read --file_path <file_path>", text);
        Assert.Contains("jcc tool help", text);
    }

    [Theory]
    [InlineData("reed", "read")]
    [InlineData("wrte", "write")]
    [InlineData("bsh", "bash")]
    public void Suggest_Typos_PointAtBaseToolWithDirectInvocation(string typo, string expected) {
        var registry = BaseToolRegistry.LoadDefault();

        var suggestions = BaseToolSurface.Suggest(registry, [], typo);

        Assert.NotEmpty(suggestions);
        Assert.Contains(suggestions, item => item.StartsWith(expected + "（基础工具", StringComparison.Ordinal));
    }

    [Fact]
    public void Suggest_EmptyInput_ReturnsEmpty() {
        var registry = BaseToolRegistry.LoadDefault();

        Assert.Empty(BaseToolSurface.Suggest(registry, [], "  "));
    }

    [Fact]
    public void Help_RendersBaseToolWithUnifiedInvocationInsteadOfNodeHint() {
        var registry = BaseToolRegistry.LoadDefault();

        var readEntry = BaseToolSurface.Resolve(registry, "read");
        ArgumentNullException.ThrowIfNull(readEntry);
        var help = CliToolHelp.Render(readEntry);

        Assert.Contains("入口: 首轮 tools 字段直接暴露", help);
        Assert.Contains("用法:", help);
        Assert.Contains("jcc tool call read --file_path <file_path> [--offset <offset>]", help);
        Assert.Contains("--offset", help);
    }

    [Fact]
    public void UsageHint_GivesCopyableCallThenHelpCommand() {
        var registry = BaseToolRegistry.LoadDefault();

        var read = BaseToolSurface.Resolve(registry, "read");
        ArgumentNullException.ThrowIfNull(read);

        Assert.Equal("jcc tool help read", BaseToolSurface.HelpCommand(read));
        Assert.Equal("正确写法: jcc tool call read --file_path <file_path>；参数详情: jcc tool help read",
            BaseToolSurface.UsageHint(read));
    }
}
