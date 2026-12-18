namespace Host.Tests.Cli;

/// <summary>
/// 参数解析失败（未知选项/缺值）在结构化输出模式下必须写 JSON 错误信封到 stdout，
/// 不能退回人类可读 stderr —— 代理参数前的 --json 不能决定错误形状。
/// </summary>
[Collection("ConsoleOutput")]
public sealed class CliArgParseErrorOutputTests {
    /// <summary>捕获 writer 的宿主引用 — 不 Dispose：Console.Out 是进程全局，留引用避免已关闭 writer 被晚到写入触碰。</summary>
    private static StringWriter? _retainedWriter;

    [Fact]
    public void JsonFlag_UnknownOption_WritesStructuredErrorToStdout() {
        var (code, stdout) = Capture(() => JoinCode.Program.ReportArgParseError(
            ["--json", "--does-not-exist"], "未知选项: --does-not-exist"));

        code.Should().Be(3);
        stdout.Should().Contain("\"ok\":false");
        stdout.Should().Contain("ARG_PARSE_ERROR");
        stdout.Should().Contain("未知选项: --does-not-exist");
    }

    [Fact]
    public void FormatJson_MissingOptionValue_WritesStructuredErrorToStdout() {
        var (code, stdout) = Capture(() => JoinCode.Program.ReportArgParseError(
            ["--format", "json", "--model"], "--model 需要一个值"));

        code.Should().Be(3);
        stdout.Should().Contain("\"ok\":false");
        stdout.Should().Contain("--model 需要一个值");
    }

    [Fact]
    public void FormatNdjson_UnknownOption_WritesNdjsonErrorEvent() {
        var (code, stdout) = Capture(() => JoinCode.Program.ReportArgParseError(
            ["--format", "ndjson", "--does-not-exist"], "未知选项: --does-not-exist"));

        code.Should().Be(3);
        stdout.Should().Contain("error_during_execution");
        stdout.Should().Contain("\"is_error\":true");
    }

    private static (int Code, string Stdout) Capture(Func<int> action) {
        var originalOut = Console.Out;
        var writer = new StringWriter();
        _retainedWriter = writer;
        Console.SetOut(writer);
        try {
            var code = action();
            return (code, writer.ToString());
        } finally {
            Console.SetOut(originalOut);
        }
    }
}
