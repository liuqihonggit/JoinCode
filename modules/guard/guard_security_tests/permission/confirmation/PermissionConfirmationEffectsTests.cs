namespace JoinCode.Security.Tests.Permission;

/// <summary>
/// TASK158 — 权限确认副作用唯一实现测试：
/// Allow → 临时批准 1 分钟；AlwaysAllow → 处理器不本地批准（作用域规则归执行器）；Deny → 无批准；
/// 允许类动作保留会话级危险等级批准。
/// </summary>
public sealed class PermissionConfirmationEffectsTests {
    /// <summary>记录批准调用的假权限管理器。</summary>
    private sealed class FakePermissionManager : IToolPermissionManager {
        /// <summary>临时批准记录。</summary>
        public List<(string Tool, TimeSpan Duration)> Approvals { get; } = [];

        /// <summary>等级批准记录。</summary>
        public List<CommandDangerLevel> LevelApprovals { get; } = [];

        /// <summary>永久批准记录 — TASK158 断言处理器不调用。</summary>
        public List<(string Tool, string? RuleContent)> PermanentApprovals { get; } = [];

        /// <inheritdoc />
        public Task<PermissionResult> CheckPermissionAsync(PermissionRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(PermissionResult.Granted());

        /// <inheritdoc />
        public Task SetPermissionModeAsync(PermissionMode mode, CancellationToken cancellationToken = default) => Task.CompletedTask;

        /// <inheritdoc />
        public Task<PermissionMode> GetCurrentModeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(PermissionMode.Auto);

        /// <inheritdoc />
        public Task AddAllowedPromptAsync(string prompt, CancellationToken cancellationToken = default) => Task.CompletedTask;

        /// <inheritdoc />
        public Task<int> StripDangerousRulesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);

        /// <inheritdoc />
        public Task RestoreDangerousRulesAsync(int ruleCount, CancellationToken cancellationToken = default) => Task.CompletedTask;

        /// <inheritdoc />
        public void ApproveToolTemporarily(string toolName, TimeSpan duration) => Approvals.Add((toolName, duration));

        /// <inheritdoc />
        public Task ApproveToolPermanentlyAsync(string toolName, string? ruleContent, CancellationToken cancellationToken = default) {
            PermanentApprovals.Add((toolName, ruleContent));
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public void ApproveLevelTemporarily(CommandDangerLevel level) => LevelApprovals.Add(level);

        /// <inheritdoc />
        public void RemoveTemporaryApproval(string toolName) { }

        /// <inheritdoc />
        public Task ClearCacheAsync() => Task.CompletedTask;
    }

    /// <summary>Allow — 临时批准工具 1 分钟 + 同等级会话批准。</summary>
    [Fact]
    public void Apply_Allow_TemporarilyApprovesOneMinuteAndLevel() {
        var manager = new FakePermissionManager();

        PermissionConfirmationEffects.Apply(manager, "Bash", "[红灯ask] run build", PermissionConfirmAction.Allow);

        Assert.Equal([("Bash", TimeSpan.FromMinutes(1))], manager.Approvals);
        Assert.Contains(manager.LevelApprovals, l => l == CommandDangerLevel.Execution);
    }

    /// <summary>AlwaysAllow — 不做临时/永久本地批准，只保留会话级危险等级批准。</summary>
    [Fact]
    public void Apply_AlwaysAllow_DoesNotApproveLocally() {
        var manager = new FakePermissionManager();

        PermissionConfirmationEffects.Apply(manager, "Bash", "[红灯ask] unknown command", PermissionConfirmAction.AlwaysAllow);

        Assert.Empty(manager.Approvals);
        Assert.Empty(manager.PermanentApprovals);
        Assert.Contains(manager.LevelApprovals, l => l == CommandDangerLevel.Execution);
    }

    /// <summary>Deny — 无任何批准副作用。</summary>
    [Fact]
    public void Apply_Deny_DoesNothing() {
        var manager = new FakePermissionManager();

        PermissionConfirmationEffects.Apply(manager, "Bash", "[红灯ask] rm -rf /", PermissionConfirmAction.Deny);

        Assert.Empty(manager.Approvals);
        Assert.Empty(manager.PermanentApprovals);
        Assert.Empty(manager.LevelApprovals);
    }

    /// <summary>无权限管理器 — 静默跳过，不影响确认结果。</summary>
    [Fact]
    public void Apply_NullManager_DoesNotThrow() {
        PermissionConfirmationEffects.Apply(null, "Bash", "run tests", PermissionConfirmAction.Allow);
    }
}
