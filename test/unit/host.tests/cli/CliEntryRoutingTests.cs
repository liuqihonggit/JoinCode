namespace Host.Tests.Cli;

/// <summary>已复现的入口级回归：参数值不是命令；前置选项不丢，失败边界不静默改路由。</summary>
public sealed class CliEntryRoutingTests {
    [Theory]
    [InlineData("-p schema --await 5")]
    [InlineData("--prompt mcp_search --await 5")]
    [InlineData("--model schema -p hello")]
    [InlineData("-m mcp_list --version")]
    [InlineData("--settings schema -p hello")]
    public void OptionValueMatchingSubCommand_IsNotRouted(string input) {
        FlatSubCommandRouter.FindSubCommandIndex(input.Split(' ')).Should().BeNull();
    }

    [Theory]
    [InlineData("schema", 0)]
    [InlineData("--format text mcp_search schema", 2)]
    [InlineData("--trust -m schema mcp_list", 3)]
    [InlineData("-p schema mcp_search", 2)]
    public void FirstPositionalSubCommand_IsRoutedAfterOptionValues(string input, int expectedIndex) {
        FlatSubCommandRouter.FindSubCommandIndex(input.Split(' ')).Should().Be(expectedIndex);
    }

    [Theory]
    [InlineData("unknown schema")]
    [InlineData("--bad-option schema mcp_list")]
    public void LaterSubCommand_DoesNotHideEarlierInvalidInput(string input) {
        FlatSubCommandRouter.FindSubCommandIndex(input.Split(' ')).Should().BeNull();
    }

    [Theory]
    [InlineData("hello", "hello")]
    [InlineData("-p hi extra", "extra")]
    [InlineData("--model gpt-4o hello world", "hello")]
    [InlineData("--trust -p hello extra", "extra")]
    public void UnexpectedPositional_IsReported(string input, string expected) {
        FlatSubCommandRouter.FindUnexpectedPositional(input.Split(' ')).Should().Be(expected);
    }

    [Theory]
    [InlineData("-p hello")]
    [InlineData("--model gpt-4o -p hello")]
    [InlineData("--trust -m gpt-4o")]
    [InlineData("--format json --await 5")]
    public void ConsumedOptionsAndValues_AreNotReported(string input) {
        FlatSubCommandRouter.FindUnexpectedPositional(input.Split(' ')).Should().BeNull();
    }

    [Theory]
    [InlineData("--format text mcp_search query", "mcp_search --format text query")]
    [InlineData("--model gpt-4o mcp_search query", "mcp_search --model gpt-4o query")]
    [InlineData("--trust tool base", "tool base")]
    [InlineData("--trust rg pattern file", "rg pattern file")]
    [InlineData("--format json rg pattern file", "rg --format json pattern file")]
    [InlineData("-h gh", "gh --help")]
    [InlineData("-h rg", "rg --help")]
    [InlineData("-h tool", "tool --help")]
    public void PrefixOptions_RespectEachCommandShape(string input, string reordered) {
        var args = input.Split(' ');
        var index = FlatSubCommandRouter.FindSubCommandIndex(args);
        if (index is not int commandIndex)
            throw new InvalidOperationException($"应识别子命令: {input}");
        Program.ReorderSubCommandToFront(args, commandIndex).Should().Equal(reordered.Split(' '));
    }

    [Theory]
    [InlineData("doctor", "slash_call doctor")]
    [InlineData("/doctor", "slash_call doctor")]
    [InlineData("doctor params 1", "slash_call doctor params 1")]
    public void DoctorAlias_ReusesSlashCallRoute(string input, string expected) {
        Program.RewriteDoctorAlias(input.Split(' '), false)!.Should().Equal(expected.Split(' '));
    }

    [Theory]
    [InlineData("-h doctor", true)]
    [InlineData("--help doctor", true)]
    [InlineData("doctor", true)]
    public void DoctorAlias_DoesNotOverrideHelp(string input, bool hasHelp) {
        Program.RewriteDoctorAlias(input.Split(' '), hasHelp).Should().BeNull();
    }
}
