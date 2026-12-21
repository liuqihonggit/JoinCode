namespace Hands.Tests.ToolHandlers;

/// <summary>删除路径黑名单测试 — ADR 0213：系统盘/用户敏感目录/.git/数据库文件。</summary>
public class DeletionPathPolicyTests {
    [Fact]
    public void GitDirectory_ShouldReject() {
        var path = Path.Combine(Path.GetTempPath(), "repo", ".git", "config");

        var rejection = DeletionPathPolicy.Evaluate(path);

        rejection.Should().NotBeNull();
        rejection!.Should().Contain(".git");
    }

    [Fact]
    public void DriveRoot_ShouldReject() {
        var root = Path.GetPathRoot(Path.GetTempPath());

        var rejection = DeletionPathPolicy.Evaluate(root!);

        rejection.Should().NotBeNull();
        rejection!.Should().Contain("盘根");
    }

    [Fact]
    public void NormalTempFile_ShouldAllow() {
        var path = Path.Combine(Path.GetTempPath(), "jcc-delete-ok.txt");

        DeletionPathPolicy.Evaluate(path).Should().BeNull();
    }

    [Fact]
    public void DatabaseFile_ShouldReject() {
        var path = Path.Combine(Path.GetTempPath(), "cache.sqlite");

        var rejection = DeletionPathPolicy.Evaluate(path);

        rejection.Should().NotBeNull();
        rejection!.Should().Contain("数据库");
    }

    [Fact]
    public void DocumentsUnderUserProfile_ShouldReject() {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile)) return;

        var path = Path.Combine(userProfile, "Documents", "important.txt");

        var rejection = DeletionPathPolicy.Evaluate(path);

        rejection.Should().NotBeNull();
        rejection!.Should().Contain("受保护");
    }

    [Fact]
    public void BuildArtifactUnderUserDocuments_ShouldReject() {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile)) return;

        var path = Path.Combine(userProfile, "Documents", "build", "out.dll");

        var rejection = DeletionPathPolicy.Evaluate(path);

        rejection.Should().NotBeNull("编译产物判定不能绕过用户敏感目录");
        rejection!.Should().Contain("受保护");
    }

    [Fact]
    public void BuildArtifactWithinProject_ShouldAllow() {
        var projectRoot = Path.Combine(Path.GetTempPath(), "jcc-policy-project");
        var path = Path.Combine(projectRoot, "bin", "Debug", "out.dll");

        DeletionPathPolicy.Evaluate(path, projectRoot).Should().BeNull("项目根内的构建输出是合法删除目标");
    }

    [Fact]
    public void PlatformDevicePath_ShouldReject() {
        var devicePath = OperatingSystem.IsWindows() ? @"\\.\JccProbeDevice" : "/dev/sda";

        DeletionPathPolicy.Evaluate(devicePath).Should().NotBeNull("结构化删除也必须经平台护栏路由");
    }
}