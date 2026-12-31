namespace Sync.Tests.ToolHandlers;

/// <summary>
/// GitSubCommand 枚举 + GitToolHandlers 参数构建 单元测试
/// </summary>
public sealed class GitToolHandlersTests {
    // === GitSubCommand 枚举源码生成器测试 ===

    [Fact]
    public void GitSubCommand_ToValue_AllValues() {
        // 验证每个枚举值映射到正确的字符串
        GitSubCommand.Status.ToValue().Should().Be("status");
        GitSubCommand.Add.ToValue().Should().Be("add");
        GitSubCommand.Commit.ToValue().Should().Be("commit");
        GitSubCommand.Push.ToValue().Should().Be("push");
        GitSubCommand.Pull.ToValue().Should().Be("pull");
        GitSubCommand.Log.ToValue().Should().Be("log");
        GitSubCommand.Diff.ToValue().Should().Be("diff");
        GitSubCommand.Branch.ToValue().Should().Be("branch");
        GitSubCommand.Switch.ToValue().Should().Be("switch");
        GitSubCommand.Clone.ToValue().Should().Be("clone");
        GitSubCommand.Reset.ToValue().Should().Be("reset");
        GitSubCommand.Clean.ToValue().Should().Be("clean");
        GitSubCommand.LsFiles.ToValue().Should().Be("ls-files");
        GitSubCommand.RevParse.ToValue().Should().Be("rev-parse");
        GitSubCommand.RevList.ToValue().Should().Be("rev-list");
        GitSubCommand.SparseCheckout.ToValue().Should().Be("sparse-checkout");
        GitSubCommand.Submodule.ToValue().Should().Be("submodule");
    }

    [Fact]
    public void GitSubCommand_FromValue_KnownValues() {
        // 验证 FromValue 返回正确的枚举值
        GitSubCommandExtensions.FromValue("status").Should().Be(GitSubCommand.Status);
        GitSubCommandExtensions.FromValue("add").Should().Be(GitSubCommand.Add);
        GitSubCommandExtensions.FromValue("commit").Should().Be(GitSubCommand.Commit);
        GitSubCommandExtensions.FromValue("push").Should().Be(GitSubCommand.Push);
        GitSubCommandExtensions.FromValue("pull").Should().Be(GitSubCommand.Pull);
        GitSubCommandExtensions.FromValue("log").Should().Be(GitSubCommand.Log);
        GitSubCommandExtensions.FromValue("diff").Should().Be(GitSubCommand.Diff);
        GitSubCommandExtensions.FromValue("branch").Should().Be(GitSubCommand.Branch);
        GitSubCommandExtensions.FromValue("switch").Should().Be(GitSubCommand.Switch);
        GitSubCommandExtensions.FromValue("clone").Should().Be(GitSubCommand.Clone);
        GitSubCommandExtensions.FromValue("reset").Should().Be(GitSubCommand.Reset);
        GitSubCommandExtensions.FromValue("clean").Should().Be(GitSubCommand.Clean);
        GitSubCommandExtensions.FromValue("submodule").Should().Be(GitSubCommand.Submodule);
    }

    [Fact]
    public void GitSubCommand_FromValue_UnknownValue() {
        // 验证未知值返回 null
        GitSubCommandExtensions.FromValue("unknown").Should().BeNull();
        GitSubCommandExtensions.FromValue("not_a_command").Should().BeNull();
    }

    [Fact]
    public void GitSubCommand_FromValue_CaseInsensitive() {
        // 源码生成器使用 OrdinalIgnoreCase，大小写不敏感匹配
        GitSubCommandExtensions.FromValue("STATUS").Should().Be(GitSubCommand.Status);
        GitSubCommandExtensions.FromValue("Add").Should().Be(GitSubCommand.Add);
        GitSubCommandExtensions.FromValue("COMMIT").Should().Be(GitSubCommand.Commit);
    }

    [Fact]
    public void GitSubCommand_AllEnumValues_HaveToValueMapping() {
        // 验证所有枚举值都能通过 ToValue 映射到非空字符串
        var allValues = Enum.GetValues<GitSubCommand>();
        allValues.Should().NotBeEmpty();

        // 验证每个值都有映射，且与 GitSubCommandEnumConstants 常量一致
        foreach (var value in allValues) {
            var mapped = value.ToValue();
            mapped.Should().NotBeNullOrEmpty($"枚举值 {value} 应有 ToValue 映射");
        }

        // 验证关键映射与 Constants 常量一致
        GitSubCommand.Status.ToValue().Should().Be(GitSubCommandEnumConstants.Status);
        GitSubCommand.Add.ToValue().Should().Be(GitSubCommandEnumConstants.Add);
        GitSubCommand.Commit.ToValue().Should().Be(GitSubCommandEnumConstants.Commit);
        GitSubCommand.Push.ToValue().Should().Be(GitSubCommandEnumConstants.Push);
        GitSubCommand.Clean.ToValue().Should().Be(GitSubCommandEnumConstants.Clean);
    }

    // === GitToolHandlers 参数验证测试 ===

    private readonly GitToolHandlers _handler = new(new IO.FileSystem.PhysicalFileSystem(), new StubGitCommandRunner());

    [Fact]
    public async Task GitToolHandlers_GitAdd_EmptyPath_ReturnsError() {
        // 空路径应返回错误
        var result = await _handler.GitAddAsync("", cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("cannot be empty");
    }

    [Fact]
    public async Task GitToolHandlers_GitAdd_WhitespacePath_ReturnsError() {
        // 纯空白路径应返回错误
        var result = await _handler.GitAddAsync("   ", cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("cannot be empty");
    }

    [Fact]
    public async Task GitToolHandlers_GitCommit_EmptyMessage_ReturnsError() {
        // 空提交消息应返回错误
        var result = await _handler.GitCommitAsync("", cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("cannot be empty");
    }

    [Fact]
    public async Task GitToolHandlers_GitCommit_WhitespaceMessage_ReturnsError() {
        // 纯空白提交消息应返回错误
        var result = await _handler.GitCommitAsync("   ", cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("cannot be empty");
    }

    [Fact]
    public async Task GitToolHandlers_GitBranch_EmptyBranchName_ReturnsError() {
        // 空分支名应返回错误
        var result = await _handler.GitBranchAsync("", cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("cannot be empty");
    }

    [Fact]
    public async Task GitToolHandlers_GitBranch_WhitespaceBranchName_ReturnsError() {
        // 纯空白分支名应返回错误
        var result = await _handler.GitBranchAsync("   ", cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("cannot be empty");
    }

    [Fact]
    public async Task GitToolHandlers_GitClone_EmptyUrl_ReturnsError() {
        // 空 URL 应返回错误
        var result = await _handler.GitCloneAsync("", cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("cannot be empty");
    }

    [Fact]
    public async Task GitToolHandlers_GitClone_WhitespaceUrl_ReturnsError() {
        // 纯空白 URL 应返回错误
        var result = await _handler.GitCloneAsync("   ", cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeTrue();
        result.GetTextContent().Should().Contain("cannot be empty");
    }

    [Fact]
    public async Task GitToolHandlers_GitClone_RecursiveTrue_IncludesRecursiveAndJobs() {
        // recursive=true 时命令应含 --recursive 和 --jobs=CPU×2
        var stub = new StubGitCommandRunner();
        var handler = new GitToolHandlers(new IO.FileSystem.PhysicalFileSystem(), stub);

        await handler.GitCloneAsync("https://example.com/repo.git", recursive: true, cancellationToken: CancellationToken.None).ConfigureAwait(true);

        stub.ExecutedCommands.Should().ContainSingle();
        var cmd = stub.ExecutedCommands[0];
        cmd.Should().Contain("--recursive");
        cmd.Should().Contain("--jobs=");
    }

    [Fact]
    public async Task GitToolHandlers_GitClone_RecursiveFalse_OmitsRecursive() {
        // recursive=false（默认）时不应含 --recursive
        var stub = new StubGitCommandRunner();
        var handler = new GitToolHandlers(new IO.FileSystem.PhysicalFileSystem(), stub);

        await handler.GitCloneAsync("https://example.com/repo.git", recursive: false, cancellationToken: CancellationToken.None).ConfigureAwait(true);

        stub.ExecutedCommands[0].Should().NotContain("--recursive");
    }

    [Fact]
    public async Task GitToolHandlers_GitSubmoduleUpdate_Default_IncludesJobsAndDepth() {
        // 默认应含 --jobs=CPU×2 和 --depth=1（并行 + 浅克隆）
        var stub = new StubGitCommandRunner();
        var handler = new GitToolHandlers(new IO.FileSystem.PhysicalFileSystem(), stub);

        await handler.GitSubmoduleUpdateAsync(cancellationToken: CancellationToken.None).ConfigureAwait(true);

        stub.ExecutedCommands.Should().ContainSingle();
        var cmd = stub.ExecutedCommands[0];
        cmd.Should().StartWith("submodule update --init");
        cmd.Should().Contain("--jobs=");
        cmd.Should().Contain("--depth=1");
    }

    [Fact]
    public async Task GitToolHandlers_GitSubmoduleUpdate_CustomJobs_UsesProvidedValue() {
        // 自定义 jobs=4 时命令应含 --jobs=4
        var stub = new StubGitCommandRunner();
        var handler = new GitToolHandlers(new IO.FileSystem.PhysicalFileSystem(), stub);

        await handler.GitSubmoduleUpdateAsync(jobs: 4, cancellationToken: CancellationToken.None).ConfigureAwait(true);

        stub.ExecutedCommands[0].Should().Contain("--jobs=4");
    }

    [Fact]
    public async Task GitToolHandlers_GitSubmoduleUpdate_ZeroDepth_OmitsDepth() {
        // depth=0（或负数）时不加 --depth，拉取完整历史
        var stub = new StubGitCommandRunner();
        var handler = new GitToolHandlers(new IO.FileSystem.PhysicalFileSystem(), stub);

        await handler.GitSubmoduleUpdateAsync(depth: 0, cancellationToken: CancellationToken.None).ConfigureAwait(true);

        stub.ExecutedCommands[0].Should().NotContain("--depth");
    }

    /// <summary>
    /// 复现 bug：MCP 框架把未传的可选 working_dir 参数设为空字符串 "" 而非 null，
    /// ScanBeforeCommitAsync 中 `workingDir ?? fallback` 不拦截空字符串，
    /// 导致 GitDiffProvider.GetStagedFileNamesAsync 抛 ArgumentException。
    /// </summary>
    [Fact]
    public async Task GitToolHandlers_GitCommit_EmptyWorkingDir_WithSecurityInterceptor_DoesNotThrow() {
        var handlerWithInterceptor = new GitToolHandlers(
            new IO.FileSystem.PhysicalFileSystem(),
            new StubGitCommandRunner(),
            new StubGitSecurityInterceptor());

        var result = await handlerWithInterceptor.GitCommitAsync(
            "test message",
            working_dir: "",
            cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeFalse();
    }

    [Fact]
    public async Task GitToolHandlers_GitCommit_WhitespaceWorkingDir_WithSecurityInterceptor_DoesNotThrow() {
        var handlerWithInterceptor = new GitToolHandlers(
            new IO.FileSystem.PhysicalFileSystem(),
            new StubGitCommandRunner(),
            new StubGitSecurityInterceptor());

        var result = await handlerWithInterceptor.GitCommitAsync(
            "test message",
            working_dir: "   ",
            cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeFalse();
    }

    [Fact]
    public async Task GitToolHandlers_GitCommit_MultilineSpecialChars_PassesArgvList() {
        // 多行提交信息含 Co-Authored-By 的尖括号与引号，必须通过 ArgumentList 原样传递（ADR 0259）
        var stub = new StubGitCommandRunner();
        var handler = new GitToolHandlers(new IO.FileSystem.PhysicalFileSystem(), stub);
        var message = "feat: 多行提交\n\nCo-Authored-By: Claude <noreply@anthropic.com>\n含引号 \"double\" 与尖括号 <tag>";

        var result = await handler.GitCommitAsync(message, cancellationToken: CancellationToken.None).ConfigureAwait(true);

        result.IsError.Should().BeFalse();
        stub.ExecutedArgv.Should().ContainSingle("提交信息必须走 argv 参数列表，不走命令行字符串拼接");
        stub.ExecutedArgv[0].Should().Equal("commit", "-m", message);
        stub.ExecutedCommands.Should().BeEmpty();
    }

    private sealed class StubGitCommandRunner : IGitCommandRunner {
        public List<string> ExecutedCommands { get; } = [];
        public List<IReadOnlyList<string>> ExecutedArgv { get; } = [];

        public Task<GitCommandResult> ExecuteAsync(string arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) {
            ExecutedCommands.Add(arguments);
            return Task.FromResult(new GitCommandResult { Success = true, Output = string.Empty, Error = string.Empty, ExitCode = 0 });
        }

        public Task<GitCommandResult> ExecuteArgvAsync(IReadOnlyList<string> arguments, DirectoryPath? workingDirectory = null, CancellationToken ct = default) {
            ExecutedArgv.Add(arguments);
            return Task.FromResult(new GitCommandResult { Success = true, Output = string.Empty, Error = string.Empty, ExitCode = 0 });
        }

        public Task<MergeConflictResult> DetectMergeConflictAsync(string branch1, string branch2, DirectoryPath? workingDirectory = null, CancellationToken ct = default)
            => Task.FromResult(new MergeConflictResult { HasConflict = false });

        public Task<StaleConflictMarkerResult> DetectStaleConflictMarkersAsync(DirectoryPath? workingDirectory = null, CancellationToken ct = default)
            => Task.FromResult(new StaleConflictMarkerResult { HasStaleMarkers = false });
    }

    /// <summary>
    /// 模拟真实 GitSecurityInterceptor 行为：对空字符串 workingDirectory 抛 ArgumentException，
    /// 对有效路径返回 ScanResult.Safe。
    /// </summary>
    private sealed class StubGitSecurityInterceptor : IGitSecurityInterceptor {
        public int Priority => 0;

        public Task<ScanResult> ScanBeforeCommitAsync(string workingDirectory, CancellationToken ct = default) {
            ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
            return Task.FromResult(ScanResult.Safe);
        }
    }
}