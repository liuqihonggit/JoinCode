namespace NativeTui.Tests.Core;

/// <summary>
/// TUI 可调参数目录测试 — 内嵌 tui_params.yml 默认值读取、类型/未知 key 的 fail-closed 行为、
/// 解析器对重复 key 与非法类型的拒绝（ADR 0213 / TASK234）。
/// </summary>
public sealed class TuiParamsTests
{
    /// <summary>内嵌 YAML 默认值与源码原常量一致（抽样覆盖 int / long / double）。</summary>
    [Fact]
    public void Defaults_ReadFromEmbeddedYaml()
    {
        Assert.Equal(120, TuiParams.GetInt("Spinner.GlyphFrameMs"));
        Assert.Equal(3000d, TuiParams.GetDouble("Spinner.StallThresholdMs"));
        Assert.Equal(30_000L, TuiParams.GetLong("SpinnerItem.ShowTokensAfterMs"));
        Assert.Equal(50, TuiParams.GetInt("ReplShell.TickMs"));
        Assert.Equal(100, TuiParams.GetInt("History.Capacity"));
    }

    /// <summary>未登记 key 立即抛错（不静默返回 0）。</summary>
    [Fact]
    public void UnknownKey_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => TuiParams.GetInt("No.Such.Key"));
        Assert.Contains("TUI-PARAM-UNKNOWN", ex.Message);
    }

    /// <summary>读取类型与声明类型不一致立即抛错。</summary>
    [Fact]
    public void TypeMismatch_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => TuiParams.GetInt("Spinner.StallThresholdMs"));
        Assert.Contains("TUI-PARAM-TYPE", ex.Message);
    }

    /// <summary>环境变量名规则：前缀 + 大写下划线。</summary>
    [Fact]
    public void EnvNameOf_UsesPrefixAndUpperSnake()
    {
        Assert.Equal("JCC_TUI_PARAM_SPINNER_GLYPHFRAMEMS", TuiParams.EnvNameOf("Spinner.GlyphFrameMs"));
    }

    /// <summary>解析器拒绝重复 key 与非法 type。</summary>
    [Fact]
    public void Parse_RejectsDuplicateKeyAndBadType()
    {
        const string duplicate = """
            params:
              - key: Demo.Value
                type: int
                default: 1
              - key: Demo.Value
                type: int
                default: 2
            """;
        Assert.Throws<InvalidOperationException>(() => TuiParams.Parse(duplicate, "test"));

        const string badType = """
            params:
              - key: Demo.Value
                type: string
                default: x
            """;
        Assert.Throws<InvalidOperationException>(() => TuiParams.Parse(badType, "test"));
    }
}
