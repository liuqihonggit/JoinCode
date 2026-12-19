namespace Core.Tests.Permission;

/// <summary>DSG062 P1-4 / TASK317：路径权限策略链轨迹与 YAML 严格校验测试。</summary>
public sealed class PathPermissionPolicyChainTests {
    private static PathPermissionChecker CreateSut(string workingDir) {
        var fs = new Mock<IFileSystem>();
        fs.Setup(x => x.GetCurrentDirectory()).Returns(workingDir);
        fs.Setup(x => x.FileExists(It.IsAny<string>())).Returns(false);
        fs.Setup(x => x.DirectoryExists(It.IsAny<string>())).Returns(false);
        return new PathPermissionChecker(fs.Object, workingDir);
    }

    [Fact]
    public async Task ReadInsideWorkingDir_StopsAtWorkingDirectory_WithTrace() {
        var workingDir = Path.Combine(Path.GetTempPath(), "p1_4_probe");
        await using var sut = CreateSut(workingDir);

        var result = sut.CheckReadPermission(Path.Combine(workingDir, "a.txt"));

        result.Decision.Should().Be(PermissionBehavior.Allow);
        result.PolicyId.Should().Be("write-implies-read");
        result.PolicyTrace.Should().ContainInOrder("unc-path", "suspicious-windows-path", "read-deny-override", "read-ask-override", "write-implies-read");
        result.PolicyTrace.Should().NotContain("default-ask");
    }

    [Fact]
    public void Parse_ReorderedOrMissingPolicy_Throws() {
        var yaml = "version: 1\nread_chain: [unc-path]\nwrite_chain: [unc-path]\ninternal_readable_dirs: []\n";
        Assert.Throws<InvalidOperationException>(() => PathPermissionPolicyData.Parse(yaml, "test"));
    }

    [Fact]
    public void Parse_AbsoluteOrTraversalDir_Throws() {
        var yaml = "version: 1\nread_chain: [unc-path, suspicious-windows-path, read-deny-override, read-ask-override, write-implies-read, working-directory, internal-readable-dirs, read-allow-rule, external-path-existence, default-ask]\n"
            + "write_chain: [unc-path, suspicious-windows-path, edit-deny-override, edit-ask-override, working-directory, edit-allow-rule, default-ask]\n"
            + "internal_readable_dirs:\n  - id: bad\n    relative_path: ../escape\n    reason: bad\n";
        Assert.Throws<InvalidOperationException>(() => PathPermissionPolicyData.Parse(yaml, "test"));
    }
}