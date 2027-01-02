namespace Abstractions.Protocol.Tests;

/// <summary>P3 协议目录字段（子命令分类/别名、退出码、环境变量）与帮助渲染器。</summary>
public sealed class ProtocolHelpRendererTests {
    [Fact]
    public void RoundTrip_PreservesCatalogMetadata() {
        var protocol = BuildProtocol();
        var parsed = JccProtocolJson.Parse(JccProtocolJson.Serialize(protocol));

        var sub = Assert.Single(parsed.Root.SubCommands);
        Assert.Equal("Schema", sub.Id);
        Assert.Equal("自省", sub.Category);
        Assert.True(sub.SelfHelp);
        Assert.Equal("Rc", Assert.Single(sub.Aliases).Id);
        var exit = Assert.Single(parsed.ExitCodes);
        Assert.Equal(3, exit.Value);
        Assert.Equal("参数错误", exit.Summary);
        var env = Assert.Single(parsed.EnvVars);
        Assert.Equal("JCC_DEMO", env.Name);
        Assert.Equal("运行时配置", env.Category);
    }

    [Fact]
    public void Text_UsesLegacyCatalogLayoutAndAliases() {
        var protocol = BuildProtocol();
        var categories = ProtocolHelpRenderer.RenderSubCommands(protocol, null, null, HelpFormat.Text);
        var detail = ProtocolHelpRenderer.RenderSubCommands(protocol, "rc", null, HelpFormat.Text);
        var env = ProtocolHelpRenderer.RenderEnvVars(protocol, null, null, HelpFormat.Text);
        var exit = ProtocolHelpRenderer.RenderExitCodes(protocol, null, null, HelpFormat.Text);

        Assert.Contains("自省 (1 个)", categories, StringComparison.Ordinal);
        Assert.Contains("别名 of: schema", detail, StringComparison.Ordinal);
        Assert.Contains("运行时配置 (1 个)", env, StringComparison.Ordinal);
        Assert.Contains("3", exit, StringComparison.Ordinal);
        Assert.Contains("参数错误", exit, StringComparison.Ordinal);
        Assert.True(ProtocolHelpRenderer.IsSelfHelpCommand(protocol, "schema"));
    }

    [Fact]
    public void TextOverview_RendersRootOptionsSubcommandsAndExamples() {
        var text = ProtocolHelpRenderer.RenderOverview(BuildProtocol(), HelpFormat.Text);

        Assert.Contains("demo — 演示", text, StringComparison.Ordinal);
        Assert.Contains("--verbose", text, StringComparison.Ordinal);
        Assert.Contains("详细输出", text, StringComparison.Ordinal);
        Assert.Contains("schema", text, StringComparison.Ordinal);
        Assert.Contains("demo schema", text, StringComparison.Ordinal);
    }

    [Fact]
    public void MarkdownAndMan_RenderFromSameModel() {
        var protocol = BuildProtocol();
        var markdown = ProtocolHelpRenderer.RenderSubCommands(protocol, "自省", null, HelpFormat.Markdown);
        var man = ProtocolHelpRenderer.RenderExitCodes(protocol, null, null, HelpFormat.Man);
        var overview = ProtocolHelpRenderer.RenderOverview(protocol, HelpFormat.Markdown);

        Assert.Contains("## 自省", markdown, StringComparison.Ordinal);
        Assert.Contains("`schema`", markdown, StringComparison.Ordinal);
        Assert.Contains(".SH COMMANDS", man, StringComparison.Ordinal);
        Assert.Contains("## 退出码", overview, StringComparison.Ordinal);        Assert.True(ProtocolHelpRenderer.TryParseFormat("markdown", out var format));
        Assert.Equal(HelpFormat.Markdown, format);
        Assert.False(ProtocolHelpRenderer.TryParseFormat("pdf", out _));
    }

    [Fact]
    public void RenderCommand_GroupNodeRendersChildrenAndLeafRendersProtocolHelp() {
        var protocol = BuildProtocol();
        var group = ProtocolHelpRenderer.RenderCommand(protocol, "schema", HelpFormat.Text);
        var nested = ProtocolHelpRenderer.RenderCommand(protocol, "demo schema", HelpFormat.Markdown);
        var leaf = ProtocolHelpRenderer.RenderCommand(protocol, "schema view", HelpFormat.Text);
        var unknown = ProtocolHelpRenderer.RenderCommand(protocol, "missing", HelpFormat.Text);

        Assert.NotNull(group);
        Assert.Contains("demo schema", group, StringComparison.Ordinal);
        Assert.Contains("view", group, StringComparison.Ordinal);
        Assert.Contains("查看详情", group, StringComparison.Ordinal);
        Assert.NotNull(nested);
        Assert.Contains("## 子命令", nested, StringComparison.Ordinal);
        Assert.NotNull(leaf);
        Assert.Contains("查看详情", leaf, StringComparison.Ordinal);
        Assert.Null(unknown);
    }

    [Fact]
    public void RenderCommand_LeafWithParameters_RendersProtocolHelpInEveryFormat() {
        var protocol = BuildProtocol();
        var text = ProtocolHelpRenderer.RenderCommand(protocol, "schema edit", HelpFormat.Text);
        var markdown = ProtocolHelpRenderer.RenderCommand(protocol, "schema edit", HelpFormat.Markdown);
        var man = ProtocolHelpRenderer.RenderCommand(protocol, "schema edit", HelpFormat.Man);

        Assert.NotNull(text);
        Assert.Contains("demo schema edit — 编辑参数", text, StringComparison.Ordinal);
        Assert.Contains("--dry-run", text, StringComparison.Ordinal);
        Assert.Contains("## 选项", markdown, StringComparison.Ordinal);
        Assert.Contains("--dry-run", markdown, StringComparison.Ordinal);
        Assert.Contains(".SH OPTIONS", man, StringComparison.Ordinal);
    }

    [Fact]
    public void Overview_WithConfigEntries_AppendsConfigSection() {
        var codingMap = new CodingMap {
            Layers = [new ConfigLayer { Name = "default", Rank = 0, Origin = "嵌入默认值" }],
            Entries = [new ConfigEntry { Key = "deploy.timeout", Type = ProtocolValueType.Int, Summary = "超时秒数", DefaultValue = "30" }],
        };
        var withConfig = BuildProtocol(codingMap);

        var text = ProtocolHelpRenderer.RenderOverview(withConfig, HelpFormat.Text);
        var markdown = ProtocolHelpRenderer.RenderOverview(withConfig, HelpFormat.Markdown);

        Assert.Contains("配置项", text, StringComparison.Ordinal);
        Assert.Contains("deploy.timeout", text, StringComparison.Ordinal);
        Assert.Contains("## 配置空间（codingMap）", markdown, StringComparison.Ordinal);
        Assert.Contains("deploy.timeout", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Overview_WithoutConfigEntries_OmitsConfigSection() {
        var withoutConfig = BuildProtocol();

        var text = ProtocolHelpRenderer.RenderOverview(withoutConfig, HelpFormat.Text);

        Assert.DoesNotContain("配置项:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("配置层级", text, StringComparison.Ordinal);
    }

    private static JccProtocol BuildProtocol(CodingMap? codingMap = null) => new() {
        ProtocolVersion = new ProtocolVersion("1.1"),
        Exe = new ExeDescriptor { Name = "demo", Version = SemanticVersion.Parse("1.0.0"), Summary = "演示" },
        CodingMap = codingMap ?? new CodingMap(),
        Root = new CommandNode {
            Name = "demo",
            Summary = "根",
            Parameters = [
                new Parameter { Name = "--verbose", Type = ProtocolValueType.Bool, Summary = "详细输出" },
            ],
            Examples = [
                new Example { Description = "运行子命令", CommandLine = CommandLine.Parse("demo schema") },
            ],
            SubCommands = [
                new CommandNode {
                    Id = "Schema",
                    Name = "schema",
                    Summary = "输出协议",
                    Category = "自省",
                    SelfHelp = true,
                    Examples = [new Example { Description = "示例", CommandLine = CommandLine.Parse("demo schema") }],
                    Aliases = [new CommandAlias { Id = "Rc", Name = "rc", Summary = "别名" }],
                    SubCommands = [
                        new CommandNode {
                            Id = "View",
                            Name = "view",
                            Summary = "查看详情",
                            Examples = [new Example { Description = "查看", CommandLine = CommandLine.Parse("demo schema view") }],
                        },
                        new CommandNode {
                            Id = "Edit",
                            Name = "edit",
                            Summary = "编辑参数",
                            Parameters = [
                                new Parameter { Name = "--dry-run", Type = ProtocolValueType.Bool, Summary = "试运行" },
                            ],
                            Examples = [new Example { Description = "编辑", CommandLine = CommandLine.Parse("demo schema edit") }],
                        },
                    ],
                },
            ],
        },
        ExitCodes = [new ExitCodeEntry { Id = "Arg", Value = 3, Summary = "参数错误", Category = "退出码" }],
        EnvVars = [new EnvVarEntry { Id = "Demo", Name = "JCC_DEMO", Summary = "演示开关", Category = "运行时配置" }],
    };
}
