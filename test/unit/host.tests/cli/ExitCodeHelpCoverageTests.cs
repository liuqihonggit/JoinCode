namespace Host.Tests.Cli;

/// <summary>
/// `jcc -h exit` 的退出码清单必须覆盖真实 <see cref="ExitCode"/> 枚举。
/// <para>脚本作者只从这个清单取信息；枚举新增成员却漏写帮助，用户会拿到一个「文档里查不到」的
/// 数字，只能翻源码。这是对外契约，值得一条固定测试（ADR 0194：只守关键点）。</para>
/// </summary>
public sealed class ExitCodeHelpCoverageTests {

    [Fact]
    public void JccExitCodeHelp_ShouldDocumentEveryExitCode() {
        var documented = Enum.GetValues<JccExitCode>()
            .Select(v => int.Parse(v.ToValue(), CultureInfo.InvariantCulture))
            .ToHashSet();
        var actual = Enum.GetValues<ExitCode>().Select(v => (int)v).ToArray();

        var missing = actual.Where(code => !documented.Contains(code)).ToArray();

        missing.Should().BeEmpty(
            "`jcc -h exit` 缺少这些退出码，脚本作者无法从帮助里查到：{0}",
            string.Join(", ", missing));
    }
}
