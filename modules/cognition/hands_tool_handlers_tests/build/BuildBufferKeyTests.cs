namespace Hands.Tests.Build;

/// <summary>
/// BuildResultBuffer 键归一化测试：同一目标的等价写法必须落到同一键，否则重复提交会被当成两个目标各编一遍。
/// </summary>
public class BuildBufferKeyTests {
    [Fact]
    public void BuildBufferKey_BackslashAndSlash_ProduceSameKey() {
        var root = Path.Combine(Path.GetTempPath(), "repo");
        var windowsStyle = BuildResultBuffer.BuildBufferKey("dotnet build modules\\mcp\\mcp\\mcp.csproj", root.Replace('/', '\\'));
        var posixStyle = BuildResultBuffer.BuildBufferKey("dotnet build modules/mcp/mcp/mcp.csproj", root.Replace('\\', '/'));

        windowsStyle.Should().Be(posixStyle);
    }

    [Fact]
    public void BuildBufferKey_ExtraWhitespace_ProduceSameKey() {
        var tight = BuildResultBuffer.BuildBufferKey("dotnet build  x.csproj   -v q", "/repo");
        var padded = BuildResultBuffer.BuildBufferKey("  dotnet   build x.csproj -v q  ", "/repo");

        tight.Should().Be(padded);
    }

    [Fact]
    public void BuildBufferKey_QuotedPathKeepsInnerWhitespace() {
        var first = BuildResultBuffer.BuildBufferKey("dotnet build \"/tmp/my dir/a.csproj\"", "/repo");
        var second = BuildResultBuffer.BuildBufferKey("dotnet build \"/tmp/my  dir/a.csproj\"", "/repo");

        first.Should().NotBe(second);
    }

    [Fact]
    public void BuildBufferKey_DifferentArguments_StayDistinct() {
        var quiet = BuildResultBuffer.BuildBufferKey("dotnet build x.csproj -v q", "/repo");
        var minimal = BuildResultBuffer.BuildBufferKey("dotnet build x.csproj -v m", "/repo");

        quiet.Should().NotBe(minimal);
    }

    [Fact]
    public void BuildBufferKey_NullOrEmptyArguments_DoNotThrow() {
        BuildResultBuffer.BuildBufferKey("", null).Should().Be("|");
        BuildResultBuffer.BuildBufferKey("   ", "").Should().Be("|");
    }
}
