namespace NativeTui.Tests.Repl;

/// <summary>
/// 主参数映射 yml 契约测试 — 守内嵌资源可用、12 条映射与归一后的重复 fail-closed。
/// </summary>
public sealed class PrimaryInputDataTests
{
    [Fact]
    public void Default_LoadsEmbeddedTable()
    {
        var data = PrimaryInputData.Default;

        Assert.Equal(12, data.PrimaryInputs.Count);
        Assert.Equal("path", data.PrimaryInputs["notebookedit"].Label);
        Assert.Equal("args", data.PrimaryInputs["tmux"].ArrayField);
        Assert.Equal("path", data.PrimaryInputs["read"].Label);
    }

    [Fact]
    public void Parse_DuplicateAfterNormalize_Throws()
    {
        const string yaml = """
            primary_inputs:
              WebFetch:
                label: url
                string_fields:
                  - "url"
              web_fetch:
                label: url
                string_fields:
                  - "url"
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => PrimaryInputData.Parse(yaml, "unit"));
        Assert.Contains("归一后重复", ex.Message);
    }

    [Fact]
    public void Parse_MissingSection_Throws()
    {
        const string yaml = """
            version: 1
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => PrimaryInputData.Parse(yaml, "unit"));
        Assert.Contains("primary_inputs", ex.Message);
    }
}
