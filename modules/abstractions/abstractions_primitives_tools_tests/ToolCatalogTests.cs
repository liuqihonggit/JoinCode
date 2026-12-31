namespace CliNodes.Tests;

/// <summary>
/// 统一工具目录契约 — 锁定 680 条工具（9 个基础 + 671 个 CLI）的数量、canonical 名称、分组与说明，
/// 防止 tool_search / mcp_search / jcc tool find 出现少工具、丢描述或分组漂移。
/// </summary>
public sealed class ToolCatalogTests {
    [Fact]
    public void LoadDefault_Has679UniqueSnakeCaseTools() {
        var catalog = ToolCatalog.LoadDefault();

        Assert.Equal(680, catalog.Count);
        Assert.Equal(catalog.Count, catalog.All.Select(entry => entry.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(catalog.All, entry => {
            Assert.Matches("^[a-z][a-z0-9_]*$", entry.Id);
            Assert.False(string.IsNullOrWhiteSpace(entry.Summary), $"工具 '{entry.Id}' 缺说明，搜索内容会为空");
            Assert.False(string.IsNullOrWhiteSpace(entry.Group), $"工具 '{entry.Id}' 缺分组");
        });
    }

    [Fact]
    public void LoadDefault_GroupsMatchCliGroupIndexPlusPrimary() {
        var catalog = ToolCatalog.LoadDefault();
        var groups = CliGroupIndex.LoadDefault();

        var expected = groups.Groups.ToDictionary(group => group.Id, group => group.ToolCount, StringComparer.OrdinalIgnoreCase);
        expected["primary"] = 9;
        var actual = catalog.All.GroupBy(entry => entry.Group, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(expected.OrderBy(pair => pair.Key), actual.OrderBy(pair => pair.Key));
    }

    [Fact]
    public void LoadDefault_PrimaryToolsAreExactlyTheNineBaseTools() {
        var catalog = ToolCatalog.LoadDefault();
        var primary = catalog.All.Where(entry => entry.Group == "primary").ToArray();

        Assert.Equal(["bash", "compact_context", "edit", "exec", "find_tools", "read", "swarm", "todo", "write"], primary.Select(entry => entry.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray());
        Assert.All(primary, entry => {
            Assert.Equal(ToolTier.Primary, entry.Tier);
            Assert.Equal("base", entry.Mode);
        });
    }

    [Fact]
    public void LoadDefault_KeepsAliasesAndCanonicalResolution() {
        var catalog = ToolCatalog.LoadDefault();

        var addDir = catalog.Get("add-dir");
        Assert.NotNull(addDir);
        Assert.Equal("add_dir", addDir.Id);
        Assert.Equal("slash", addDir.Group);
        Assert.Equal("add_dir", catalog.Get("/add-dir")?.Id);

        var pr = catalog.Get("gh_pr_create");
        Assert.NotNull(pr);
        Assert.Equal("github", pr.Group);
        Assert.Equal(ToolTier.Plugin, pr.Tier);
        Assert.Contains("PR", pr.Summary);
    }

    [Fact]
    public void FromText_MissingSummary_IsRejected() {
        const string yaml = """
            version: 1
            tools:
              - id: probe
                group: agent
                tier: secondary
                mode: host
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => ToolCatalog.FromText(yaml, "probe.yaml"));
        Assert.Contains("缺少 summary", ex.Message);
    }

    [Fact]
    public void FromText_DuplicateId_IsRejected() {
        const string yaml = """
            version: 1
            tools:
              - id: probe
                group: agent
                tier: secondary
                mode: host
                summary: one
              - id: probe
                group: file
                tier: secondary
                mode: local
                summary: two
            """;

        var ex = Assert.Throws<InvalidOperationException>(() => ToolCatalog.FromText(yaml, "probe.yaml"));
        Assert.Contains("重复工具 id", ex.Message);
    }
}