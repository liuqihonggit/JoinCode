namespace Core.Tests.Query.Gate;

/// <summary>
/// plugins.redirects 重定向表解析测试 — 对齐 Claude Code pluginRedirects：
/// 旧名→新名（不区分大小写）命中即返回目标；格式不对的条目忽略；空表返回 null。
/// </summary>
public sealed class PluginRedirectMapTests {
    [Fact]
    public void ResolveTarget_Hit_ReturnsTarget() {
        var entries = new[] { "old-plugin=new-plugin", "a=b" };

        PluginRedirectMap.ResolveTarget(entries, "old-plugin").Should().Be("new-plugin");
        PluginRedirectMap.ResolveTarget(entries, "OLD-PLUGIN").Should().Be("new-plugin");
        PluginRedirectMap.ResolveTarget(entries, "a").Should().Be("b");
    }

    [Fact]
    public void ResolveTarget_MissOrEmpty_ReturnsNull() {
        var entries = new[] { "old-plugin=new-plugin" };

        PluginRedirectMap.ResolveTarget(entries, "other").Should().BeNull();
        PluginRedirectMap.ResolveTarget([], "old-plugin").Should().BeNull();
        PluginRedirectMap.ResolveTarget(null, "old-plugin").Should().BeNull();
    }

    [Fact]
    public void ResolveTarget_MalformedEntries_AreIgnored() {
        var entries = new[] { "noequals", "=target", "source=", "  ", "old = new " };

        PluginRedirectMap.ResolveTarget(entries, "noequals").Should().BeNull();
        PluginRedirectMap.ResolveTarget(entries, "old").Should().Be("new");
    }
}
