namespace Gh.Tests;

/// <summary>
/// 仓库大小写体检纯逻辑测试 — 只验证分组与建议文案，不访问文件系统
/// </summary>
public sealed class CaseSensitivityAuditTests {
    [Fact]
    public void FindCaseOnlyConflicts_NoConflicts_ReturnsEmpty() {
        var conflicts = CaseSensitivityAudit.FindCaseOnlyConflicts(["src/Foo.cs", "src/Bar.cs"]);

        conflicts.Should().BeEmpty();
    }

    [Fact]
    public void FindCaseOnlyConflicts_CaseOnlyPaths_GroupsThem() {
        var conflicts = CaseSensitivityAudit.FindCaseOnlyConflicts(["src/Foo.cs", "src/foo.cs", "README.md"]);

        conflicts.Should().HaveCount(1);
        conflicts[0].Paths.Should().Equal("src/Foo.cs", "src/foo.cs");
    }

    [Fact]
    public void FindCaseOnlyConflicts_ExactDuplicates_DoNotCount() {
        var conflicts = CaseSensitivityAudit.FindCaseOnlyConflicts(["src/Foo.cs", "src/Foo.cs"]);

        conflicts.Should().BeEmpty();
    }

    [Fact]
    public void BuildAdvisory_WithConflict_ListsPathsAndGitMv() {
        var result = new RepoCaseAuditResult {
            FileSystemCaseInsensitive = true,
            CoreIgnoreCase = true,
            Conflicts = CaseSensitivityAudit.FindCaseOnlyConflicts(["src/Foo.cs", "src/foo.cs"]),
        };

        var text = CaseSensitivityAudit.BuildAdvisory(result);

        text.Should().Contain("src/Foo.cs ↔ src/foo.cs");
        text.Should().Contain("[A] 规范化冲突路径");
        text.Should().Contain("git mv 两步法");
        text.Should().Contain("不要把 core.ignorecase 直接改成 false");
    }

    [Fact]
    public void BuildAdvisory_NoConflict_GivesCiCheckAdvice() {
        var result = new RepoCaseAuditResult {
            FileSystemCaseInsensitive = true,
            CoreIgnoreCase = true,
            Conflicts = [],
        };

        var text = CaseSensitivityAudit.BuildAdvisory(result);

        text.Should().Contain("仅大小写差异路径: 无");
        text.Should().Contain("git ls-files | sort -f | uniq -di");
        text.Should().Contain("不默认执行");
    }
}