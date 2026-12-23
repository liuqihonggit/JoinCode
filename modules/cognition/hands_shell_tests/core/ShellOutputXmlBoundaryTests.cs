namespace Hands.Tests.Shell;

/// <summary>
/// Shell 输出边界标签契约 — stdout/stderr 作为外部数据与执行元数据分开包裹。
/// </summary>
public class ShellOutputXmlBoundaryTests {
    [Fact]
    public void BuildOutputResponse_WrapsStreamsAndMetadataWithBoundaryTags() {
        var result = new SystemActuatorExecutionResult {
            Stdout = "hello",
            Stderr = "oops",
            ExitCode = 1,
            ExecutionTime = TimeSpan.FromMilliseconds(12),
        };

        var output = ShellOutputMiddleware.BuildOutputResponse(result, "echo hello");

        output.Should().Contain("<stdout>\nhello\n</stdout>");
        output.Should().Contain("<stderr>\noops\n</stderr>");
        output.Should().Contain("<exit_code>1</exit_code>");
        output.Should().Contain("<execution_metadata>");
        output.Should().Contain("</execution_metadata>");
    }
}