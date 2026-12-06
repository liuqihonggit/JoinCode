namespace Abs.Tests.Constants;

/// <summary>
/// TrashDirectoryCatalog 确定性测试 — 归档目录名是用户偏好，不是代码常量。
/// 验证: 默认值 / 配置覆盖 / 非法值回落 / 排除集随之重建 / 路径工具。
/// </summary>
[Trait("Category", "Deterministic")]
[Collection("TrashDirectoryGlobalState")]
public sealed class TrashDirectoryCatalogTests {
    [Fact]
    public void Default_IsUsedWhenNotConfigured() {
        try {
            TrashDirectoryCatalog.Configure(null);
            TrashDirectoryCatalog.Name.Should().Be(TrashDirectoryCatalog.DefaultName);
        } finally {
            TrashDirectoryCatalog.Configure(null);
        }
    }

    [Theory]
    [InlineData("my-trash")]
    [InlineData("_deleted")]
    [InlineData(".recycle")]
    public void Configure_AppliesUserDefinedName(string configured) {
        try {
            TrashDirectoryCatalog.Configure(configured).Should().Be(configured);
            TrashDirectoryCatalog.Name.Should().Be(configured);
        } finally {
            TrashDirectoryCatalog.Configure(null);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData("drv:trash")]
    public void Configure_RejectsIllegalNames_FallsBackToDefault(string configured) {
        try {
            TrashDirectoryCatalog.Configure(configured).Should().Be(TrashDirectoryCatalog.DefaultName);
            TrashDirectoryCatalog.Name.Should().Be(TrashDirectoryCatalog.DefaultName);
        } finally {
            TrashDirectoryCatalog.Configure(null);
        }
    }

    [Fact]
    public void Configure_TrimsSurroundingWhitespace() {
        try {
            TrashDirectoryCatalog.Configure("  custom-trash  ").Should().Be("custom-trash");
        } finally {
            TrashDirectoryCatalog.Configure(null);
        }
    }

    [Fact]
    public void ExclusionCatalog_FollowsConfiguredName() {
        try {
            TrashDirectoryCatalog.Configure("custom-trash");

            // 归档目录始终属于核心排除集，重命名后旧的默认名不再被排除
            ExcludedDirectoryCatalog.CodeIndexExcluded.Should().Contain("custom-trash");
            ExcludedDirectoryCatalog.CodeIndexExcluded.Should().NotContain(TrashDirectoryCatalog.DefaultName);
            ExcludedDirectoryCatalog.IsInExcludedDirectory("src/custom-trash/old.cs").Should().BeTrue();
        } finally {
            TrashDirectoryCatalog.Configure(null);
            ExcludedDirectoryCatalog.CodeIndexExcluded.Should().Contain(TrashDirectoryCatalog.DefaultName);
        }
    }

    [Fact]
    public void ResolveIn_PlacesTrashBesideTarget() {
        try {
            TrashDirectoryCatalog.Configure("custom-trash");
            var dir = Path.Combine("root", "sub");
            TrashDirectoryCatalog.ResolveIn(dir).Should().Be(Path.Combine("root", "sub", "custom-trash"));
        } finally {
            TrashDirectoryCatalog.Configure(null);
        }
    }

    [Fact]
    public void IsTrashSegment_MatchesOnlyWholeSegment_CaseInsensitive() {
        try {
            TrashDirectoryCatalog.Configure("custom-trash");
            TrashDirectoryCatalog.IsTrashSegment("custom-trash").Should().BeTrue();
            TrashDirectoryCatalog.IsTrashSegment("Custom-Trash").Should().BeTrue();
            TrashDirectoryCatalog.IsTrashSegment("custom-trash.bak").Should().BeFalse();
            TrashDirectoryCatalog.IsTrashSegment("").Should().BeFalse();
        } finally {
            TrashDirectoryCatalog.Configure(null);
        }
    }
}
