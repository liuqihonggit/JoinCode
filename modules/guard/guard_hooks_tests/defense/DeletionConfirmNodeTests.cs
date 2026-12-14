namespace Guard.Hooks.Tests.Defense;

/// <summary>
/// 删除二阶段确认 node 真机验收测试（ADR 0211 §2.4）。
/// <para>
/// 覆盖：①非空删除触发第一轮拒绝 + 容量事实 + 确认码 ②原样重发 + 正确 hash 放行
/// ③hash 不匹配拒绝 ④命令不一致拒绝 ⑤开关关闭放行 ⑥非删除命令放行 ⑦空目录无嫌疑放行
/// ⑧cmd 风格 /s /q 开关不被当成目标 ⑨多目标不漏第二个 ⑩相对路径按工作目录解析。
/// </para>
/// </summary>
public class DeletionConfirmNodeTests {
    // 两个程序集都有 InMemoryFileSystem，此处用 Testing.Common.Services 版本（IFileSystem 测试替身）
    private readonly Testing.Common.Services.InMemoryFileSystem _fs = new();
    private readonly ArgvHashNode _argvHash = new();

    private DeletionConfirmNode CreateNode(bool enabled = true, long cautionBytes = 1024 * 1024)
        => new(new DeletionFactsProvider(_fs), _argvHash, () => enabled, cautionBytes, 200_000, 1500);

    [Fact]
    public void NonEmptyDelete_FirstRound_ShouldRejectWithFactsAndHash() {
        // 父目录非空且含文件（复刻事故：F:\ai 非空）
        _fs.WriteAllText("/test/ai/build/output.bin", new string('x', 2048));
        var node = CreateNode();
        var cmd = "Remove-Item -Recurse -Force /test/ai";

        var blocked = node.TryEvaluate(cmd, null, null, null, out var msg);

        blocked.Should().BeTrue("非空目录删除有嫌疑，第一轮必须拦截");
        msg.Should().NotBeNull();
        msg!.Should().Contain("删除操作需要二阶段确认");
        msg.Should().Contain("命令未执行", "第一轮只是确认请求，用户/AI 都不能以为目录已经没了");
        msg.Should().Contain("/test/ai", "必须回显客观目标路径");
        msg.Should().Contain("确认码：#", "必须给出确认码供第二轮回传");
        msg.Should().Contain("路径截断", "必须告知路径是否截断");
        msg.Should().Contain("是否非空：是", "必须回显非空事实戳穿 AI 的错误世界模型");
    }

    [Fact]
    public void CorrectHash_SecondRound_ShouldPass() {
        _fs.WriteAllText("/test/ai/output.bin", new string('x', 2048));
        var node = CreateNode();
        var cmd = "Remove-Item -Recurse -Force /test/ai";
        var hash = _argvHash.ComputeArgvHash(cmd);

        var blocked = node.TryEvaluate(cmd, null, cmd, $"#{hash}", out var msg);

        blocked.Should().BeFalse("原样重发 + 正确 hash 应放行");
        msg.Should().BeNull();
    }

    [Fact]
    public void WrongHash_SecondRound_ShouldReject() {
        _fs.WriteAllText("/test/ai/output.bin", new string('x', 2048));
        var node = CreateNode();
        var cmd = "Remove-Item -Recurse -Force /test/ai";

        var blocked = node.TryEvaluate(cmd, null, cmd, "#DEADBEEF", out var msg);

        blocked.Should().BeTrue("hash 不匹配必须拒绝");
        msg.Should().Contain("确认码不匹配");
        msg.Should().Contain("防意图反推");
    }

    [Fact]
    public void ChangedCommand_SecondRound_ShouldReject() {
        _fs.WriteAllText("/test/ai/output.bin", new string('x', 2048));
        var node = CreateNode();
        var first = "Remove-Item -Recurse -Force /test/ai";
        var second = "Remove-Item -Recurse -Force /test";
        var hash = _argvHash.ComputeArgvHash(second);

        var blocked = node.TryEvaluate(second, null, first, $"#{hash}", out var msg);

        blocked.Should().BeTrue("两轮命令不一致必须拒绝");
        msg.Should().Contain("两轮命令不一致");
    }

    [Fact]
    public void FeatureDisabled_ShouldPass() {
        _fs.WriteAllText("/test/ai/output.bin", new string('x', 2048));
        var node = CreateNode(enabled: false);
        var cmd = "Remove-Item -Recurse -Force /test/ai";

        var blocked = node.TryEvaluate(cmd, null, null, null, out var msg);

        blocked.Should().BeFalse("开关关闭时应放行");
        msg.Should().BeNull();
    }

    [Fact]
    public void NonDeleteCommand_ShouldPass() {
        var node = CreateNode();
        var blocked = node.TryEvaluate("Get-ChildItem /test/ai", null, null, null, out var msg);

        blocked.Should().BeFalse("非删除命令不应触发");
        msg.Should().BeNull();
    }

    [Fact]
    public void EmptyDirSmallFile_NoSuspicions_ShouldPass() {
        // 空目录：无嫌疑，直接放行（阈值内、非空=false）
        _fs.CreateDirectory("/test/empty_build");
        var node = CreateNode();

        var blocked = node.TryEvaluate("Remove-Item /test/empty_build", null, null, null, out var msg);

        blocked.Should().BeFalse("空目录无嫌疑应放行，避免误报致用户关防护");
        msg.Should().BeNull();
    }

    [Fact]
    public void TruncatedPath_Suspected_ShouldTriggerConfirm() {
        // path-like token 后跟裸词 → 截断嫌疑，即使目标不存在也触发
        var node = CreateNode();
        var cmd = "Remove-Item /test/ai game 2/build";

        var blocked = node.TryEvaluate(cmd, null, null, null, out var msg);

        blocked.Should().BeTrue("截断嫌疑应触发二阶段确认");
        msg.Should().Contain("路径截断：疑似");
    }

    [Fact]
    public void CmdStyleFlags_ShouldNotBeTreatedAsTargets() {
        _fs.WriteAllText("/test/ai/build/out.bin", new string('x', 2048));
        var node = CreateNode();
        var cmd = "del /f /s /q /test/ai";

        var blocked = node.TryEvaluate(cmd, null, null, null, out var msg);

        blocked.Should().BeTrue("/s /q 是开关不是目标，真正的 /test/ai 非空必须触发");
        msg.Should().Contain("/test/ai");
        msg.Should().NotContain("路径：/s");
    }

    [Fact]
    public void MultipleTargets_SecondNonEmpty_ShouldBlock() {
        _fs.WriteAllText("/test/second/out.bin", new string('x', 2048));
        var node = CreateNode();
        var cmd = "Remove-Item /test/missing /test/second -Recurse -Force";

        var blocked = node.TryEvaluate(cmd, null, null, null, out var msg);

        blocked.Should().BeTrue("第一个目标不存在不得掩盖第二个非空目标");
        msg.Should().Contain("/test/second");
    }

    [Fact]
    public void RelativePath_ShouldUseWorkingDirectory() {
        var workDir = Path.GetTempPath();
        _fs.WriteAllText(Path.Combine(workDir, "ai", "out.bin"), new string('x', 2048));
        var node = CreateNode();

        var blocked = node.TryEvaluate("Remove-Item -Recurse -Force ./ai", workDir, null, null, out var msg);

        blocked.Should().BeTrue("相对路径必须按命令工作目录解析，而不是进程 cwd");
        msg.Should().Contain("ai");
    }

    [Fact]
    public void PipelineRightSideDelete_ShouldBlock() {
        _fs.CreateDirectory("/test/ai");
        var node = CreateNode();

        var blocked = node.TryEvaluate(
            "Get-ChildItem /test/ai | Remove-Item -Recurse -Force", null, null, null, out var msg);

        blocked.Should().BeTrue("管道右侧的删除命令也必须命中二阶段确认");
        msg.Should().Contain("无法从命令解析目标");
    }

    [Fact]
    public void SingleQuoteCommand_MessageShouldNotDoubleEscape() {
        var target = Path.Combine(Path.GetTempPath(), "ai");
        _fs.WriteAllText(Path.Combine(target, "out.bin"), new string('x', 2048));
        var node = CreateNode();
        var cmd = $"Remove-Item '{target}' -Recurse -Force";

        var blocked = node.TryEvaluate(cmd, null, null, null, out var msg);

        blocked.Should().BeTrue();
        msg.Should().NotContain("''", "确认提示不能把单引号转义成 SQL 风格双引号，否则 AI 无法原样重发");
    }

    [Fact]
    public void ExtractDeleteTargets_CmdFlags_Removed() {
        var folder = Path.Combine(Path.GetTempPath(), "folder");
        var parsed = ShellCommand.Parse($"del /f /s /q {folder}");

        DeletionConfirmNode.ExtractDeleteTargets(parsed)
            .Should().BeEquivalentTo([folder]);
    }

    [Fact]
    public void ResolveTargetPath_RootPath_ShouldNotBecomeEmpty() {
        DeletionConfirmNode.ResolveTargetPath("/", null).Should().Be("/");
    }

    [Fact]
    public void Facts_FormatBytes_ShouldUseBinaryUnits() {
        DeletionFacts.FormatBytes(1024).Should().Be("1.00 KiB");
        DeletionFacts.FormatBytes(1024 * 1024).Should().Be("1.00 MiB");
        DeletionFacts.FormatBytes(5L * 1024 * 1024 * 1024).Should().Be("5.00 GiB");
    }

    [Fact]
    public async Task BashDefenseChain_WithDeletionNode_ShouldRejectNonEmptyDelete() {
        // 端到端：删除 node 注入 BashDefenseService，走 ExecuteChainAsync 真机拦截
        _fs.WriteAllText("/test/ai/build/out.bin", new string('x', 4096));
        var dangerous = new DangerousCommandNode(new Core.Security.DangerClassification.CommandDangerClassifier());
        var deletionNode = CreateNode();
        var service = new BashDefenseService(
            dangerous, new RetainedDeviceNode(), _argvHash,
            new RedirectWhitelistNode(), new StrictParseNode(),
            new GitPushCiGuardNode(new NoOpCiChecker()), deletionNode);

        var cmd = "Remove-Item -Recurse -Force /test/ai";
        var rejection = await service.ExecuteChainAsync(
            cmd, "/test", SystemActuatorKind.PowerShell,
            GuardConfirmMode.None, null, null, CancellationToken.None);

        rejection.Should().NotBeNull("防御链接入删除 node 后应拦截非空删除");
        rejection!.IsError.Should().BeTrue();
        var text = string.Concat(rejection.Content.Select(static c => c.Text ?? string.Empty));
        text.Should().Contain("二阶段确认");
        text.Should().Contain("确认码：#");
    }

    /// <summary>CI 状态检查 stub — 恒为未运行。</summary>
    private sealed class NoOpCiChecker : ICiRunStatusChecker {
        public ValueTask<CiRunStatus> CheckBranchCiStatusAsync(
            string workingDirectory,
            string? branch,
            CancellationToken ct)
            => ValueTask.FromResult(new CiRunStatus(false, branch ?? "", 0, null));
    }
}
