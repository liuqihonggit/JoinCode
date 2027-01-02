namespace Abstractions.Protocol.Tests;

/// <summary>TASK425 P16：2.0 wire 演化协商（大版本降级标记）与能力字段往返。</summary>
public sealed class ProtocolEvolutionTests {
    [Fact]
    public void Negotiate_MajorRequestDegradesWithMajorFlag() {
        var result = ProtocolNegotiation.Negotiate(new ProtocolVersion("1.1"), "2.0");

        Assert.Equal("1.1", result.Agreed.Value);
        Assert.True(result.Degraded);
        Assert.True(result.MajorDowngrade);
        Assert.Null(result.Error);
        Assert.Contains("主版本", result.Warning, StringComparison.Ordinal);
        Assert.Contains("忽略", result.Warning, StringComparison.Ordinal);
    }

    [Fact]
    public void Negotiate_MinorUpgradeDegradesWithoutMajorFlag() {
        var result = ProtocolNegotiation.Negotiate(new ProtocolVersion("1.1"), "1.9");

        Assert.True(result.Degraded);
        Assert.False(result.MajorDowngrade);
        Assert.Equal("1.1", result.Agreed.Value);
    }

    [Fact]
    public void Negotiate_EqualOrLowerUsesSupported() {
        foreach (var requested in new[] { "1.1", "1.0", "1.1.0" }) {
            var result = ProtocolNegotiation.Negotiate(new ProtocolVersion("1.1"), requested);

            Assert.False(result.Degraded);
            Assert.False(result.MajorDowngrade);
            Assert.Null(result.Warning);
            Assert.Null(result.Error);
        }
    }

    [Fact]
    public void Negotiate_InvalidRequestReturnsError() {
        foreach (var requested in new[] { "abc", "2..0", "1.x" }) {
            var result = ProtocolNegotiation.Negotiate(new ProtocolVersion("1.1"), requested);

            Assert.False(result.Degraded);
            Assert.NotNull(result.Error);
            Assert.Contains("版本格式非法", result.Error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RoundTrip_PreservesCapabilities() {
        var protocol = new JccProtocol {
            ProtocolVersion = new ProtocolVersion("1.1"),
            Exe = new ExeDescriptor { Name = "demo", Version = SemanticVersion.Parse("1.0.0"), Summary = "演示" },
            Root = new CommandNode { Name = "demo", Summary = "根", Examples = [new Example { Description = "根示例", CommandLine = CommandLine.Parse("demo") }] },
            CodingMap = new CodingMap(),
            Registry = new ObjectRegistry(),
            Capabilities = ["prompt-catalog", "peer-discovery"],
        };

        var parsed = JccProtocolJson.Parse(JccProtocolJson.Serialize(protocol));

        Assert.Equal(["prompt-catalog", "peer-discovery"], parsed.Capabilities);
        Assert.Contains("\"capabilities\": [", JccProtocolJson.Serialize(protocol), StringComparison.Ordinal);
    }

    [Fact]
    public void RoundTrip_EmptyCapabilitiesStayEmpty() {
        var protocol = new JccProtocol {
            ProtocolVersion = new ProtocolVersion("1.1"),
            Exe = new ExeDescriptor { Name = "demo", Version = SemanticVersion.Parse("1.0.0"), Summary = "演示" },
            Root = new CommandNode { Name = "demo", Summary = "根", Examples = [new Example { Description = "根示例", CommandLine = CommandLine.Parse("demo") }] },
            CodingMap = new CodingMap(),
            Registry = new ObjectRegistry(),
        };

        var parsed = JccProtocolJson.Parse(JccProtocolJson.Serialize(protocol));

        Assert.Empty(parsed.Capabilities);
    }
}
