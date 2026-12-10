namespace Host.Tests.Cli;

/// <summary>
/// jcc -h 主题渲染测试 — 回归：exit 主题曾只打印「退出码 (10 个)」分类标题，全部退出码不可见
/// </summary>
public sealed class CliHelpTopicsTests {
    private static string CaptureShowHelp(string topic) {
        var original = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try {
            ApplicationBuilder.ShowHelp(topic);
        } finally {
            Console.SetOut(original);
        }
        return writer.ToString();
    }

    [Fact]
    public void ShowHelp_ExitTopic_ListsAllExitCodes() {
        var output = CaptureShowHelp("exit");

        output.Should().Contain("成功");
        output.Should().Contain("LLM 调用失败");
        output.Should().Contain("1234", "--await 超时退出码应可见");
        output.Should().NotContain("用 jcc -h <分类> 查看该分类下的命令");
    }
}
