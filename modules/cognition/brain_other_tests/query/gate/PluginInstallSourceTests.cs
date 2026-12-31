namespace Core.Tests.Query.Gate;

/// <summary>
/// /plugin install git 来源解析测试 — 对齐 Claude Code 2.1.337：
/// git@ / https:// / ssh:// / git:// 与 owner/repo 简写归一化；本地路径形态不当作 git 来源。
/// </summary>
public sealed class PluginInstallSourceTests {
    [Theory]
    [InlineData("owner/repo", "https://github.com/owner/repo", "repo")]
    [InlineData("owner/repo.git", "https://github.com/owner/repo.git", "repo")]
    [InlineData("https://github.com/acme/tool", "https://github.com/acme/tool", "tool")]
    [InlineData("https://github.com/acme/tool.git", "https://github.com/acme/tool.git", "tool")]
    [InlineData("https://github.com/acme/tool/", "https://github.com/acme/tool/", "tool")]
    [InlineData("ssh://git@example.com:22/acme/tool.git", "ssh://git@example.com:22/acme/tool.git", "tool")]
    [InlineData("git://github.com/acme/tool.git", "git://github.com/acme/tool.git", "tool")]
    [InlineData("git@github.com:acme/tool.git", "git@github.com:acme/tool.git", "tool")]
    public void TryParseGit_GitSources_NormalizedToCloneTargetAndRepoName(string target, string expectedCloneTarget, string expectedName) {
        var ok = PluginInstallSource.TryParseGit(target, out var cloneTarget, out var repoName);

        ok.Should().BeTrue();
        cloneTarget.Should().Be(expectedCloneTarget);
        repoName.Should().Be(expectedName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/abs/path/tool.exe")]
    [InlineData("./plugins/x.exe")]
    [InlineData("plugins/tool.exe/extra")]
    [InlineData("..\\plugins\\x.exe")]
    [InlineData("-owner/repo")]
    [InlineData("owner/..")]
    [InlineData("owner/")]
    [InlineData("/owner/repo")]
    [InlineData("https://github.com/")]
    public void TryParseGit_LocalPathsAndInvalidInput_ReturnFalse(string target) {
        var ok = PluginInstallSource.TryParseGit(target, out var cloneTarget, out var repoName);

        ok.Should().BeFalse();
        cloneTarget.Should().BeEmpty();
        repoName.Should().BeEmpty();
    }
}
