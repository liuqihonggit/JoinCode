namespace Abs.Tests.Constants;

/// <summary>
/// TrashDirectoryCatalog 确定性测试 — 归档目录名是固定常量 <c>.xxx</c>，不是用户配置项。
/// 验证: 常量值 / 路径工具 / 与排除集的一致性。
/// </summary>
[Trait("Category", "Deterministic")]
public sealed class TrashDirectoryCatalogTests {
    [Fact]
    public void Name_IsTheArchiveDirectory() {
        TrashDirectoryCatalog.Name.Should().Be(".xxx");
    }

    [Fact]
    public void Name_IsAPlainDirectoryName() {
        // 必须是纯目录名：不含分隔符、不是相对路径片段，才能安全地 Path.Combine 到任意目录下
        TrashDirectoryCatalog.Name.Should().NotContain("/");
        TrashDirectoryCatalog.Name.Should().NotContain(@"\");
        TrashDirectoryCatalog.Name.Should().NotBe(".");
        TrashDirectoryCatalog.Name.Should().NotBe("..");
    }

    [Fact]
    public void ResolveIn_PlacesTrashBesideTarget() {
        var dir = Path.Combine("root", "sub");
        TrashDirectoryCatalog.ResolveIn(dir).Should().Be(Path.Combine("root", "sub", ".xxx"));
    }

    [Fact]
    public void ResolveIn_IsAlwaysSibling_NeverParentOrRoot() {
        var targetDir = Path.Combine("repo", "src", "nested");
        var resolved = TrashDirectoryCatalog.ResolveIn(targetDir);
        Path.GetDirectoryName(resolved).Should().Be(targetDir);
        resolved.Should().NotContain("..");
    }

    [Fact]
    public void IsTrashSegment_MatchesWholeSegment_CaseInsensitive() {
        TrashDirectoryCatalog.IsTrashSegment(".xxx").Should().BeTrue();
        TrashDirectoryCatalog.IsTrashSegment(".XXX").Should().BeTrue();
        TrashDirectoryCatalog.IsTrashSegment(".xxx.bak").Should().BeFalse();
        // 旧名 .x 已淘汰（ADR 0192）：有人把它改回去会在这里当场红。
        TrashDirectoryCatalog.IsTrashSegment(".x").Should().BeFalse();
        TrashDirectoryCatalog.IsTrashSegment("").Should().BeFalse();
    }

    [Fact]
    public void ExclusionCatalog_TreatsArchiveDirectoryAsCoreExcluded() {
        ExcludedDirectoryCatalog.CodeIndexExcluded.Should().Contain(TrashDirectoryCatalog.Name);
        ExcludedDirectoryCatalog.IsInExcludedDirectory($"src/{TrashDirectoryCatalog.Name}/old.cs").Should().BeTrue();
    }
}
