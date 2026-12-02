// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="SearchScopeData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class SearchScopeDataTests {
    private const string MinimalYaml = """
        search_commands:
          - "rg"
        dangerous_flags:
          rg:
            - "--no-ignore"
          find: []
        excessive_path_prefixes:
          - "/"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        SearchScopeData.Default.SearchCommands.Should().Contain("rg");
        SearchScopeData.Default.DangerousFlags["rg"].Should().Contain("--no-ignore");
        SearchScopeData.Default.DangerousFlags["find"].Should().BeEmpty();
        SearchScopeData.Default.ExcessivePathPrefixes.Should().Contain("C:\\");
    }

    [Fact]
    public void Parse_Should_Map_Tables() {
        var data = SearchScopeData.Parse(MinimalYaml, "test");

        data.SearchCommands.Should().ContainSingle().Which.Should().Be("rg");
        data.DangerousFlags.Should().ContainKey("rg");
        data.DangerousFlags["rg"].Should().Contain("--no-ignore");
        data.DangerousFlags["find"].Should().BeEmpty("空序列表示该命令当前没有危险标志");
        data.ExcessivePathPrefixes.Should().Contain("/");
    }

    [Fact]
    public void Parse_Should_Reject_Missing_SearchCommands() {
        var act = () => SearchScopeData.Parse("version: 1", "missing.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少必填字段 'search_commands'*");
    }

    [Fact]
    public void Parse_Should_Reject_Duplicate_Flag_Ignoring_Case() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n").Replace(
            "    - \"--no-ignore\"",
            "    - \"--no-ignore\"\n    - \"--NO-IGNORE\"");

        var act = () => SearchScopeData.Parse(yaml, "dup-flag.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*标志 '--NO-IGNORE' 重复*");
    }

    [Fact]
    public void Parse_Should_Reject_NonSequence_Flags() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n").Replace(
            "  rg:\n    - \"--no-ignore\"",
            "  rg: \"--no-ignore\"");

        var act = () => SearchScopeData.Parse(yaml, "non-sequence.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*必须是序列*");
    }

    [Fact]
    public void Parse_Should_Reject_Empty_DangerousFlags() {
        var yaml = MinimalYaml.ReplaceLineEndings("\n")
            .Replace("dangerous_flags:\n  rg:\n    - \"--no-ignore\"\n  find: []", "dangerous_flags: {}");

        var act = () => SearchScopeData.Parse(yaml, "empty-flags.yml");

        act.Should().Throw<InvalidOperationException>().WithMessage("*'dangerous_flags' 不能为空*");
    }
}
