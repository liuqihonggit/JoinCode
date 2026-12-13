namespace Pipelines.Tests;

/// <summary>
/// 默认 onError 日志级别 — 上游模型失败（HTTP/超时）在 CLI 默认日志配置下不应把完整堆栈倒给用户；
/// 真正的未知中间件异常仍须保留 Error 级日志。
/// </summary>
public sealed class PipelineBuilderExtensionsTest {
    private static (PipelineBuilder<object> Builder, CapturingLogger<object> Logger) Arrange() {
        var logger = new CapturingLogger<object>();
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<object>>(logger);
        var builder = new PipelineBuilder<object>().WithHooks(services.BuildServiceProvider());
        return (builder, logger);
    }

    [Fact]
    public void DefaultOnError_HttpRequestException_LogsDebugWithoutError() {
        var (builder, logger) = Arrange();

        builder.OnErrorHandler!(new object(), new HttpRequestException("HTTP 400: 凭据已被上游拒绝"));

        logger.Entries.Should().OnlyContain(e => e.Level == LogLevel.Debug,
            "默认 ConsoleLogger 会打印 Error 堆栈，上游凭据/网络失败不应淹没用户输出");
        logger.Entries.Should().Contain(e => e.Message.Contains("预期失败"));
    }

    [Fact]
    public void DefaultOnError_TimeoutException_LogsDebug() {
        var (builder, logger) = Arrange();

        builder.OnErrorHandler!(new object(), new TimeoutException("upstream timeout"));

        logger.Entries.Should().OnlyContain(e => e.Level == LogLevel.Debug);
    }

    [Fact]
    public void DefaultOnError_UnknownException_StillLogsError() {
        var (builder, logger) = Arrange();

        builder.OnErrorHandler!(new object(), new InvalidOperationException("middleware bug"));

        logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error && e.Message.Contains("异常被捕获"));
    }
}
