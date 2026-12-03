namespace Gh.Tests;

/// <summary>
/// gh 子命令数据表契约测试 — 守内嵌 yml 可用、各表规模与 fail-closed 行为。
/// </summary>
public sealed class GhAliasDataTests {
    [Fact]
    public void Default_LoadsEmbeddedTables() {
        var data = JoinCode.Gh.GhAliasData.Default;

        Assert.Equal(4, data.SingleLevelGroups.Count);
        Assert.Single(data.ThreeLevelSubGroups);
        Assert.Single(data.CommandAliases);
        Assert.Equal(51, data.LongAliases.Sum(g => g.Value.Count));
        Assert.Equal(6, data.ShortAliases.Sum(g => g.Value.Count));
        Assert.Equal(168, data.ShortOptions.Sum(g => g.Value.Count));
        Assert.Equal(21, data.ApiTopSegments.Count);
    }

    [Fact]
    public void Parse_FixedValueWithoutValue_Throws() {
        const string yaml = """
            single_level_groups:
              - "api"
            three_level_sub_groups:
              repo:
                - "deploy-key"
            command_aliases:
              gh_repo_gitignore: "gh_repo_gitignore_list"
            long_aliases:
              gh_pr_merge:
                - key: "auto"
                  target: "auto_merge"
                  kind: FixedValue
            short_aliases:
              gh_pr_merge:
                - key: "m"
                  target: "merge_method"
                  kind: FixedValue
                  value: "merge"
            short_options:
              gh_pr_list:
                "d": "draft"
            api_top_segments:
              - "users"
            """;

        var ex = Assert.Throws<InvalidOperationException>(
            () => JoinCode.Gh.GhAliasData.Parse(yaml, "unit"));
        Assert.Contains("FixedValue", ex.Message);
    }

    [Fact]
    public void Parse_UnknownKind_Throws() {
        const string yaml = """
            single_level_groups:
              - "api"
            three_level_sub_groups:
              repo:
                - "deploy-key"
            command_aliases:
              gh_repo_gitignore: "gh_repo_gitignore_list"
            long_aliases:
              gh_pr_merge:
                - key: "auto"
                  target: "auto_merge"
                  kind: UnknownKind
            short_aliases:
              gh_pr_merge:
                - key: "m"
                  target: "merge_method"
                  kind: FixedValue
                  value: "merge"
            short_options:
              gh_pr_list:
                "d": "draft"
            api_top_segments:
              - "users"
            """;

        var ex = Assert.Throws<InvalidOperationException>(
            () => JoinCode.Gh.GhAliasData.Parse(yaml, "unit"));
        Assert.Contains("UnknownKind", ex.Message);
    }
}
