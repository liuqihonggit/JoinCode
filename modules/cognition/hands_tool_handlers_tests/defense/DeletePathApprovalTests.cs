namespace Hands.Tests.ToolHandlers;

/// <summary>
/// delete_path 授权闸门测试 — ADR 0214：人类 Ask 直通、无人值守由主管审核、指纹可选。
/// <para>走真实 FileToolHandlers + InMemoryFileSystem 路径，验证主管结论与指纹共同决定是否真删。</para>
/// </summary>
public class DeletePathApprovalTests {
    private const string Target = "/work/cache/a.txt";

    [Fact]
    public async Task Unattended_WithApprovingSupervisor_ShouldDelete() {
        using var setup = await Setup.CreateAsync(new StubSupervisor(DeletionReviewVerdict.Approve));
        using var mode = JoinCode.Abstractions.Security.Permission.PermissionModeScope.Enter(JoinCode.Abstractions.Security.PermissionMode.Bypass);

        var result = await setup.Handlers.DeletePathAsync(Target);

        result.IsError.Should().BeFalse();
        setup.FileSystem.FileExists(Target).Should().BeFalse("主管通过即可删除，不要求二次调用指纹");
    }

    [Fact]
    public async Task Unattended_WithRejectingSupervisor_ShouldKeepFile() {
        using var setup = await Setup.CreateAsync(new StubSupervisor(DeletionReviewVerdict.Reject));
        using var mode = JoinCode.Abstractions.Security.Permission.PermissionModeScope.Enter(JoinCode.Abstractions.Security.PermissionMode.Unattended);

        var result = await setup.Handlers.DeletePathAsync(Target);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("主管");
        setup.FileSystem.FileExists(Target).Should().BeTrue("主管拒绝不得删除");
    }

    [Fact]
    public async Task Unattended_WithMismatchedFingerprint_ShouldPreviewAndKeepFile() {
        using var setup = await Setup.CreateAsync(new StubSupervisor(DeletionReviewVerdict.Approve));
        using var mode = JoinCode.Abstractions.Security.Permission.PermissionModeScope.Enter(JoinCode.Abstractions.Security.PermissionMode.Bypass);

        var result = await setup.Handlers.DeletePathAsync(Target, expected_fingerprint: "sha256:deadbeef");

        result.GetTextContent().Should().Contain("不一致");
        setup.FileSystem.FileExists(Target).Should().BeTrue("指纹不一致说明清单已变化，不得删除");
    }

    [Fact]
    public async Task Unattended_WithMatchingFingerprint_ShouldDelete() {
        using var setup = await Setup.CreateAsync(new StubSupervisor(DeletionReviewVerdict.Approve));
        var preview = await setup.Handlers.DeletePathAsync(Target, dry_run: true);
        var fingerprint = ExtractFingerprint(preview.GetTextContent());

        using var mode = JoinCode.Abstractions.Security.Permission.PermissionModeScope.Enter(JoinCode.Abstractions.Security.PermissionMode.Bypass);
        var result = await setup.Handlers.DeletePathAsync(Target, expected_fingerprint: fingerprint);

        result.IsError.Should().BeFalse();
        setup.FileSystem.FileExists(Target).Should().BeFalse("指纹一致且主管通过才执行删除");
    }

    [Fact]
    public async Task NoApproval_ShouldRequireAuthorizationAndKeepFile() {
        using var setup = await Setup.CreateAsync(new StubSupervisor(DeletionReviewVerdict.Approve));

        var result = await setup.Handlers.DeletePathAsync(Target);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("需要人类授权");
        setup.FileSystem.FileExists(Target).Should().BeTrue();
    }

    [Fact]
    public async Task HumanApproval_ShouldDeleteWithoutSupervisor() {
        using var setup = await Setup.CreateAsync(supervisor: null);
        using var approval = JoinCode.Abstractions.Security.Permission.PermissionApprovalScope.EnterApprovedOnce();

        var result = await setup.Handlers.DeletePathAsync(Target);

        result.IsError.Should().BeFalse();
        setup.FileSystem.FileExists(Target).Should().BeFalse("人类 Ask 批准后直接执行");
    }

    [Fact]
    public async Task Unattended_FileDelete_WithApprovingSupervisor_ShouldDelete() {
        using var setup = await Setup.CreateAsync(new StubSupervisor(DeletionReviewVerdict.Approve));
        using var mode = JoinCode.Abstractions.Security.Permission.PermissionModeScope.Enter(
            JoinCode.Abstractions.Security.PermissionMode.Bypass);

        var result = await setup.Handlers.FileDeleteAsync(Target);

        result.IsError.Should().BeFalse();
        setup.FileSystem.FileExists(Target).Should().BeFalse("file_delete 也必须走主管审核并执行");
    }

    [Fact]
    public async Task Unattended_FileDelete_WithRejectingSupervisor_ShouldKeepFile() {
        using var setup = await Setup.CreateAsync(new StubSupervisor(DeletionReviewVerdict.Reject));
        using var mode = JoinCode.Abstractions.Security.Permission.PermissionModeScope.Enter(
            JoinCode.Abstractions.Security.PermissionMode.Unattended);

        var result = await setup.Handlers.FileDeleteAsync(Target);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("主管");
        setup.FileSystem.FileExists(Target).Should().BeTrue("file_delete 主管拒绝不得删除");
    }

    private static string ExtractFingerprint(string text) {
        var match = Regex.Match(text, @"sha256:[0-9a-f]{64}");
        if (!match.Success) throw new InvalidOperationException("预览文本缺少指纹：" + text);
        return match.Value;
    }

    /// <summary>固定结论的主管替身。</summary>
    private sealed class StubSupervisor(DeletionReviewVerdict verdict) : IDeletionSupervisor {
        public Task<DeletionSupervisorDecision?> ReviewAsync(DeletionSupervisorRequest request, CancellationToken ct = default)
            => Task.FromResult<DeletionSupervisorDecision?>(new DeletionSupervisorDecision {
                Verdict = verdict,
                Reason = "stub",
                Confidence = 0.9,
            });
    }

    /// <summary>每个用例独立内存文件系统，零磁盘读写。</summary>
    private sealed class Setup : IDisposable {
        private bool _disposed;

        public IO.FileSystem.InMemoryFileSystem FileSystem { get; }
        public FileToolHandlers Handlers { get; }

        private Setup(IO.FileSystem.InMemoryFileSystem fileSystem, FileToolHandlers handlers) {
            FileSystem = fileSystem;
            Handlers = handlers;
        }

        public static async Task<Setup> CreateAsync(IDeletionSupervisor? supervisor) {
            var fileSystem = new IO.FileSystem.InMemoryFileSystem();
            fileSystem.CreateDirectory("/work/cache");
            await fileSystem.WriteAllText(Target, "ab");
            var context = new FileToolHandlersContext { DeletionSupervisor = supervisor };
            var handlers = new FileToolHandlers(
                new Testing.Common.Services.InMemoryFileOperationService(), fileSystem, context);
            return new Setup(fileSystem, handlers);
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            Handlers.Dispose();
        }
    }
}