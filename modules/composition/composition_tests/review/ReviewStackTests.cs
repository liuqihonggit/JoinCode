namespace Composition.Tests.Commands;

/// <summary>
/// 分支栈解析测试 — 对齐 Claude Code 2.1.352 <c>/review --stack</c>：
/// first-parent 装饰收集本地分支层、同提交分支不算层、tag/远端引用被过滤、origin/HEAD 作为根、异常一律空列表。
/// </summary>
public sealed class ReviewStackTests {
    private static Mock<IGitCommandRunner> CreateRunner(
        string head = "feat-b",
        string locals = "main\nfeat-a\nfeat-b\n",
        string log = "HEAD -> feat-b, feat-b\n\nfeat-a\n\nmain\n",
        string? originHead = null,
        int headExit = 0,
        int logExit = 0) {
        var runner = new Mock<IGitCommandRunner>();
        runner.Setup(r => r.ExecuteAsync("rev-parse --abbrev-ref HEAD", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = headExit == 0, ExitCode = headExit, Output = head + "\n" });
        runner.Setup(r => r.ExecuteAsync("for-each-ref --format=%(refname:short) refs/heads", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = true, ExitCode = 0, Output = locals });
        runner.Setup(r => r.ExecuteAsync("log --first-parent -n 2000 --format=%D", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = logExit == 0, ExitCode = logExit, Output = log });
        runner.Setup(r => r.ExecuteAsync("symbolic-ref --short refs/remotes/origin/HEAD", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(originHead is null
                ? new GitCommandResult { Success = false, ExitCode = 1, Output = string.Empty }
                : new GitCommandResult { Success = true, ExitCode = 0, Output = originHead + "\n" });
        return runner;
    }

    [Fact]
    public async Task Resolve_StackedBranches_ReturnsBaseToCurrent() {
        var layers = await ReviewStack.ResolveAsync(CreateRunner().Object, DirectoryPath.From("/repo"));

        layers.Should().Equal("main", "feat-a", "feat-b");
    }

    [Fact]
    public async Task Resolve_BranchSharingCurrentTip_IsNotCountedAsALayer() {
        var runner = CreateRunner(
            locals: "main\nfeat-b\nw1\n",
            log: "HEAD -> feat-b, feat-b, w1\n\nmain, w1\n");

        var layers = await ReviewStack.ResolveAsync(runner.Object, DirectoryPath.From("/repo"));

        layers.Should().Equal("main", "feat-b");
    }

    [Fact]
    public async Task Resolve_TagsAndRemoteRefs_AreIgnored() {
        var runner = CreateRunner(
            locals: "main\nfeat-b\n",
            log: "HEAD -> feat-b, feat-b\n\ntag: v1.0, origin/main, main\n");

        var layers = await ReviewStack.ResolveAsync(runner.Object, DirectoryPath.From("/repo"));

        layers.Should().Equal("main", "feat-b");
    }

    [Fact]
    public async Task Resolve_OriginHeadAsRoot_StopsScanningAtThatBranch() {
        var runner = CreateRunner(
            locals: "trunk\nfeat-a\nfeat-b\n",
            log: "HEAD -> feat-b, feat-b\n\nfeat-a\n\ntrunk\n\nolder\n",
            originHead: "origin/trunk");

        var layers = await ReviewStack.ResolveAsync(runner.Object, DirectoryPath.From("/repo"));

        layers.Should().Equal("trunk", "feat-a", "feat-b");
    }

    [Fact]
    public async Task Resolve_OnBaseBranch_ReturnsOnlyItself() {
        var runner = CreateRunner(head: "main", locals: "main\n", log: "HEAD -> main, main\n\n");

        var layers = await ReviewStack.ResolveAsync(runner.Object, DirectoryPath.From("/repo"));

        layers.Should().Equal("main");
    }

    [Fact]
    public async Task Resolve_DetachedHead_ReturnsEmpty() {
        var layers = await ReviewStack.ResolveAsync(CreateRunner(head: "HEAD").Object, DirectoryPath.From("/repo"));

        layers.Should().BeEmpty();
    }

    [Fact]
    public async Task Resolve_GitFailure_ReturnsEmpty() {
        var headFailed = await ReviewStack.ResolveAsync(CreateRunner(headExit: 128).Object, DirectoryPath.From("/repo"));
        var logFailed = await ReviewStack.ResolveAsync(CreateRunner(logExit: 128).Object, DirectoryPath.From("/repo"));
        var noLocals = await ReviewStack.ResolveAsync(CreateRunner(locals: "\n").Object, DirectoryPath.From("/repo"));

        headFailed.Should().BeEmpty();
        logFailed.Should().BeEmpty();
        noLocals.Should().BeEmpty();
    }

    [Fact]
    public async Task Resolve_GitThrows_ReturnsEmpty() {
        var runner = new Mock<IGitCommandRunner>();
        runner.Setup(r => r.ExecuteAsync(It.IsAny<string>(), It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("git missing"));

        var layers = await ReviewStack.ResolveAsync(runner.Object, DirectoryPath.From("/repo"));

        layers.Should().BeEmpty();
    }
}
