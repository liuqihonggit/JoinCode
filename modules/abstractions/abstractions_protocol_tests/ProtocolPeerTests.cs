namespace Abstractions.Protocol.Tests;

/// <summary>P7 版本协商与跨 exe 发现列表模型测试。</summary>
public sealed class ProtocolPeerTests {
    [Fact]
    public void Negotiate_HigherRequestDegradesToSupported() {
        var result = ProtocolNegotiation.Negotiate(new ProtocolVersion("1.1"), "2.0");

        Assert.Equal("1.1", result.Agreed.Value);
        Assert.True(result.Degraded);
        Assert.Null(result.Error);
        Assert.Contains("已降级为 1.1", result.Warning, StringComparison.Ordinal);
    }

    [Fact]
    public void Negotiate_EqualOrLowerUsesSupportedWithoutWarning() {
        foreach (var requested in new[] { "1.1", "1.0", "1.1.0" }) {
            var result = ProtocolNegotiation.Negotiate(new ProtocolVersion("1.1"), requested);

            Assert.Equal("1.1", result.Agreed.Value);
            Assert.False(result.Degraded);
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
    public void DiscoveryPolicy_RoundTripsAndPeerViewUsesWireNames() {
        var protocol = new JccProtocol {
            ProtocolVersion = new ProtocolVersion("1.1"),
            Exe = new ExeDescriptor { Name = "jcc", Version = SemanticVersion.Parse("1.0.0"), Summary = "宿主" },
            Root = new CommandNode { Name = "jcc", Summary = "根", Examples = [new Example { Description = "根示例", CommandLine = CommandLine.Parse("jcc") }] },
            CodingMap = new CodingMap(),
            Registry = new ObjectRegistry(),
            Discovery = new DiscoveryPolicy { Exes = ["jcc-gh", "jcc-rg"] },
        };

        var parsed = JccProtocolJson.Parse(JccProtocolJson.Serialize(protocol));
        Assert.Equal(["jcc-gh", "jcc-rg"], parsed.Discovery?.Exes ?? Array.Empty<string>());

        var view = ProtocolDiscoveryProjector.FromProtocol(protocol, "/bin/jcc.exe");
        var unavailable = ProtocolDiscoveryProjector.Unavailable("jcc-rg", "/bin/jcc-rg.exe", "可执行文件不存在");
        var wire = JccProtocolJson.Serialize(ProtocolDiscoveryProjector.Project(protocol, [view, unavailable]));
        Assert.Contains("\"exe\": \"jcc\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"protocolVersion\": \"1.1\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"commands\": []", wire, StringComparison.Ordinal);
        Assert.Contains("\"path\": \"/bin/jcc.exe\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"available\": false", wire, StringComparison.Ordinal);
        Assert.Contains("\"error\": \"可执行文件不存在\"", wire, StringComparison.Ordinal);
    }
}
