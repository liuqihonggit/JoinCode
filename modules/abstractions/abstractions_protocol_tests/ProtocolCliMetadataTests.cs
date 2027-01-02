namespace Abstractions.Protocol.Tests;

/// <summary>P2 CLI 元数据字段（id/category/riskLevel/envVar/example/alias/early）JSON 往返与线名。</summary>
public sealed class ProtocolCliMetadataTests {
    [Fact]
    public void RoundTrip_PreservesCliOptionMetadata() {
        var protocol = new JccProtocol {
            ProtocolVersion = new ProtocolVersion("1.1"),
            Exe = new ExeDescriptor {
                Name = "root",
                Version = SemanticVersion.Parse("1.0.0"),
                Summary = "根",
            },
            Root = new CommandNode {
                Name = "root",
                Summary = "根",
                Examples = [new Example { Description = "示例", CommandLine = CommandLine.Parse("root") }],
                Parameters = [
                    new Parameter {
                        Name = "--bypass",
                        ShortName = "-b",
                        Id = "Bypass",
                        Type = ProtocolValueType.Bool,
                        Summary = "跳过许可确认",
                        Category = "权限",
                        RiskLevel = "dangerous",
                        EnvironmentBinding = "JCC_DEMO_FLAG",
                        Example = "root --bypass",
                        AliasOf = "--permission-mode",
                        AliasValue = "bypass",
                        IsNegation = true,
                        Early = true,
                    },
                ],
            },
        };

        var wire = JccProtocolJson.Serialize(protocol);
        var parsed = JccProtocolJson.Parse(wire);
        var option = Assert.Single(parsed.Root.Parameters);

        Assert.Contains("\"envVar\": \"JCC_DEMO_FLAG\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"isNegation\": true", wire, StringComparison.Ordinal);
        Assert.Contains("\"early\": true", wire, StringComparison.Ordinal);
        Assert.Equal("Bypass", option.Id);
        Assert.Equal("-b", option.ShortName);
        Assert.Equal("权限", option.Category);
        Assert.Equal("dangerous", option.RiskLevel);
        Assert.Equal("JCC_DEMO_FLAG", option.EnvironmentBinding);
        Assert.Equal("root --bypass", option.Example);
        Assert.Equal("--permission-mode", option.AliasOf);
        Assert.Equal("bypass", option.AliasValue);
        Assert.True(option.IsNegation);
        Assert.True(option.Early);
    }
}
