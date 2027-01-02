namespace Abstractions.Protocol.Tests;

/// <summary>P4 协议补全：静态命令/参数/枚举候选、动态源降级与白名单策略往返。</summary>
public sealed class ProtocolCompletionTests {
    [Fact]
    public void Complete_StaticCommandsAndEnumValues_FromProtocol() {
        var protocol = BuildProtocol();

        var commands = ProtocolCompletion.Complete(protocol, null, "alp");
        var options = ProtocolCompletion.Complete(protocol, "alpha", "--co");
        var values = ProtocolCompletion.Complete(protocol, "alpha --color", "g");
        var bools = ProtocolCompletion.Complete(protocol, "alpha --verbose", "t");

        Assert.Equal(["alpha"], commands.Candidates);
        Assert.Equal(["--color"], options.Candidates);
        Assert.Equal(["green"], values.Candidates);
        Assert.Equal(["true"], bools.Candidates);
        Assert.False(commands.Degraded);
    }

    [Fact]
    public void Complete_LeafAction_ListsParametersAndEnumValues() {
        var protocol = BuildProtocol();

        var options = ProtocolCompletion.Complete(protocol, "alpha view", "--");
        var values = ProtocolCompletion.Complete(protocol, "alpha view --state", "");

        Assert.Contains("--state", options.Candidates);
        Assert.Contains("--dry-run", options.Candidates);
        Assert.Equal(["open", "closed"], values.Candidates);
    }

    [Fact]
    public void Complete_DynamicSource_UsesResolverAndDegradesGracefully() {
        var protocol = BuildProtocol();
        var dynamicParameter = protocol.Root.SubCommands[0].Parameters.Single(p => p.Name == "--branch");

        var ok = ProtocolCompletion.Complete(protocol, "alpha --branch", "feature/a",
            source => CompletionOutcome.Ok(["feature/a", "feature/beyond", "fix/c"]));
        var timeout = ProtocolCompletion.Complete(protocol, "alpha --branch", "",
            _ => CompletionOutcome.DegradedOutcome("动态候选源超时 (50ms)"));
        var thrown = ProtocolCompletion.Complete(protocol, "alpha --branch", "",
            _ => throw new InvalidOperationException("boom"));
        var nope = ProtocolCompletion.Complete(protocol, "missing", "");

        Assert.Equal(["feature/a"], ok.Candidates);
        Assert.NotNull(dynamicParameter.DynamicSource);
        Assert.Equal(DynamicParser.Lines, dynamicParameter.DynamicSource.Parser);
        Assert.True(timeout.Degraded);
        Assert.Contains("超时", timeout.Reason, StringComparison.Ordinal);
        Assert.True(thrown.Degraded);
        Assert.Contains("boom", thrown.Reason, StringComparison.Ordinal);
        Assert.Empty(nope.Candidates);
        Assert.Equal("未知路径: missing", nope.Reason);
    }

    [Fact]
    public void RoundTrip_PreservesCompletionPolicy() {
        var parsed = JccProtocolJson.Parse(JccProtocolJson.Serialize(BuildProtocol()));

        Assert.NotNull(parsed.Completion);
        Assert.Equal(["jcc"], parsed.Completion.AllowedCommands);
        Assert.Equal(1500, parsed.Completion.DefaultCutoffMs);
        Assert.Contains("\"defaultTimeoutMs\": 1500", JccProtocolJson.Serialize(BuildProtocol()), StringComparison.Ordinal);
    }

    private static JccProtocol BuildProtocol() => new() {
        ProtocolVersion = new ProtocolVersion("1.1"),
        Exe = new ExeDescriptor { Name = "demo", Version = SemanticVersion.Parse("1.0.0"), Summary = "演示" },
        Completion = new CompletionPolicy { AllowedCommands = ["jcc"], DefaultCutoffMs = 1500 },
        Root = new CommandNode {
            Name = "demo",
            Summary = "根",
            SubCommands = [
                new CommandNode {
                    Id = "Alpha",
                    Name = "alpha",
                    Summary = "第一个命令",
                    Aliases = [new CommandAlias { Id = "Al", Name = "al", Summary = "别名" }],
                    Parameters = [
                        new Parameter {
                            Name = "--color",
                            Type = ProtocolValueType.EnumType,
                            Summary = "颜色",
                            EnumValues = ["red", "green"],
                        },
                        new Parameter { Name = "--verbose", Type = ProtocolValueType.Bool, Summary = "详细输出" },
                        new Parameter {
                            Name = "--branch",
                            Type = ProtocolValueType.String,
                            Summary = "分支",
                            DynamicSource = new DynamicSource {
                                Runner = "jcc",
                                Parser = DynamicParser.Lines,
                                CutoffMs = 50,
                            },
                        },
                    ],
                    SubCommands = [
                        new CommandNode {
                            Id = "View",
                            Name = "view",
                            Summary = "叶子动作",
                            Parameters = [
                                new Parameter {
                                    Name = "--state",
                                    Type = ProtocolValueType.EnumType,
                                    Summary = "状态",
                                    EnumValues = ["open", "closed"],
                                },
                                new Parameter { Name = "--dry-run", Type = ProtocolValueType.Bool, Summary = "试运行" },
                            ],
                        },
                    ],
                },
            ],
        },
    };
}
