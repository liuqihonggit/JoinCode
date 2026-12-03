namespace JoinCode.Agents.Tests.Coordinator.Misc;

/// <summary>
/// Swarm 权限工具名单契约测试 — 守内嵌资源可用、名单规模与重叠 fail-closed 行为。
/// </summary>
public sealed class SwarmPermissionDataTests {
    [Fact]
    public void Default_LoadsEmbeddedToolLists() {
        var data = Core.Agents.Coordinator.SwarmPermissionData.Default;

        Assert.Equal(11, data.AutoApprovedTools.Count);
        Assert.Equal(8, data.DangerousTools.Count);
        Assert.Contains("grep", (IEnumerable<string>)data.AutoApprovedTools);
        Assert.Contains("git_push", (IEnumerable<string>)data.DangerousTools);
    }

    [Fact]
    public void Parse_OverlapBetweenLists_Throws() {
        const string yaml = """
            auto_approved_tools:
              - "grep"
            dangerous_tools:
              - "GREP"
            """;

        var ex = Assert.Throws<InvalidOperationException>(
            () => Core.Agents.Coordinator.SwarmPermissionData.Parse(yaml, "unit"));
        Assert.Contains("同时出现", ex.Message);
    }
}
