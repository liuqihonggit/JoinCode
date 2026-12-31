namespace Infra.Tests.Process;

[Trait("Category", "Integration")]
public sealed class GitCommandRunnerTests {
    private readonly GitCommandRunner _runner = new(new PhysicalProcessService(new ProcessStartInfoBuilder(new ProcessEncodingProvider())), null);
    private readonly PhysicalFileSystem _fs = new();

    [Fact(Timeout = 15000)]
    public async Task DetectMergeConflictAsync_WithConflict_ReturnsConflictFiles() {
        var tmp = Path.Combine(Path.GetTempPath(), $"git-conflict-test-{Guid.NewGuid():N}");
        _fs.CreateDirectory(tmp);
        try {
            await InitRepoAsync(tmp);

            await _runner.ExecuteAsync("branch feature", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("checkout feature", DirectoryPath.From(tmp));
            await _fs.WriteAllTextAsync(Path.Combine(tmp, "file.txt"), "line1\nFEATURE\nline3");
            await _runner.ExecuteAsync("add -A", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("commit -m feature", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("checkout main", DirectoryPath.From(tmp));
            await _fs.WriteAllTextAsync(Path.Combine(tmp, "file.txt"), "line1\nMAIN\nline3");
            await _runner.ExecuteAsync("add -A", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("commit -m main", DirectoryPath.From(tmp));

            var result = await _runner.DetectMergeConflictAsync("main", "feature", DirectoryPath.From(tmp));

            result.HasConflict.Should().BeTrue();
            result.ConflictFiles.Should().Contain("file.txt");
            result.MergedTreeOid.Should().NotBeEmpty();

            var status = await _runner.ExecuteAsync("status --porcelain", DirectoryPath.From(tmp));
            status.Output.Should().BeEmpty();
        } finally {
            try { if (_fs.DirectoryExists(tmp)) _fs.DeleteDirectory(tmp, true); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"清理临时目录失败: {ex.Message}"); }
        }
    }

    [Fact(Timeout = 15000)]
    public async Task DetectMergeConflictAsync_NoConflict_ReturnsNoConflict() {
        var tmp = Path.Combine(Path.GetTempPath(), $"git-noconflict-test-{Guid.NewGuid():N}");
        _fs.CreateDirectory(tmp);
        try {
            await InitRepoAsync(tmp);

            await _runner.ExecuteAsync("branch feature", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("checkout feature", DirectoryPath.From(tmp));
            await _fs.WriteAllTextAsync(Path.Combine(tmp, "other.txt"), "new");
            await _runner.ExecuteAsync("add -A", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("commit -m feature", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("checkout main", DirectoryPath.From(tmp));
            await _fs.WriteAllTextAsync(Path.Combine(tmp, "file.txt"), "line1\nMAIN\nline3");
            await _runner.ExecuteAsync("add -A", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("commit -m main", DirectoryPath.From(tmp));

            var result = await _runner.DetectMergeConflictAsync("main", "feature", DirectoryPath.From(tmp));

            result.HasConflict.Should().BeFalse();
            result.ConflictFiles.Should().BeEmpty();
            result.MergedTreeOid.Should().NotBeEmpty();
        } finally {
            try { if (_fs.DirectoryExists(tmp)) _fs.DeleteDirectory(tmp, true); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"清理临时目录失败: {ex.Message}"); }
        }
    }

    [Fact(Timeout = 15000)]
    public async Task DetectStaleConflictMarkersAsync_WithMarkers_ReturnsFiles() {
        var tmp = Path.Combine(Path.GetTempPath(), $"git-stale-test-{Guid.NewGuid():N}");
        _fs.CreateDirectory(tmp);
        try {
            await InitRepoAsync(tmp);

            var conflictContent = "line1\n<<<<<<< HEAD\nmain\n=======\nfeature\n>>>>>>> branch\nline3";
            await _fs.WriteAllTextAsync(Path.Combine(tmp, "conflict.txt"), conflictContent);
            await _fs.WriteAllTextAsync(Path.Combine(tmp, "clean.txt"), "no markers here");
            await _runner.ExecuteAsync("add -A", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("commit -m with-markers", DirectoryPath.From(tmp));

            var result = await _runner.DetectStaleConflictMarkersAsync(DirectoryPath.From(tmp));

            result.HasStaleMarkers.Should().BeTrue();
            result.Files.Should().Contain("conflict.txt");
            result.Files.Should().NotContain("clean.txt");
        } finally {
            try { if (_fs.DirectoryExists(tmp)) _fs.DeleteDirectory(tmp, true); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"清理临时目录失败: {ex.Message}"); }
        }
    }

    [Fact(Timeout = 15000)]
    public async Task DetectStaleConflictMarkersAsync_NoMarkers_ReturnsEmpty() {
        var tmp = Path.Combine(Path.GetTempPath(), $"git-clean-test-{Guid.NewGuid():N}");
        _fs.CreateDirectory(tmp);
        try {
            await InitRepoAsync(tmp);

            await _fs.WriteAllTextAsync(Path.Combine(tmp, "clean.txt"), "no markers here");
            await _runner.ExecuteAsync("add -A", DirectoryPath.From(tmp));
            await _runner.ExecuteAsync("commit -m clean", DirectoryPath.From(tmp));

            var result = await _runner.DetectStaleConflictMarkersAsync(DirectoryPath.From(tmp));

            result.HasStaleMarkers.Should().BeFalse();
            result.Files.Should().BeEmpty();
        } finally {
            try { if (_fs.DirectoryExists(tmp)) _fs.DeleteDirectory(tmp, true); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"清理临时目录失败: {ex.Message}"); }
        }
    }

    [Fact]
    public async Task ExecuteAsync_OneShotCommand_UsesEmptyStdinEof() {
        var (mock, captured) = CreateCapturingProcessService();

        await using var runner = new GitCommandRunner(mock.Object, null);
        await runner.ExecuteAsync("status --porcelain");

        var options = captured[0] ?? throw new Xunit.Sdk.XunitException("未捕获 ProcessOptions");
        options.StandardInput.Should().BeEmpty(
            "一次性 git 命令必须拿到空 stdin EOF — bridge/TUI 下父进程 stdin 是永不 EOF 的输入管道，" +
            "子进程继承它会阻塞等数据（实测首个 git 子进程卡 31~60s，见 FIX005）");
    }

    [Fact]
    public async Task DetectStaleConflictMarkersAsync_UsesEmptyStdinEof() {
        var (mock, captured) = CreateCapturingProcessService();

        await using var runner = new GitCommandRunner(mock.Object, null);
        await runner.DetectStaleConflictMarkersAsync();

        var options = captured[0] ?? throw new Xunit.Sdk.XunitException("未捕获 ProcessOptions");
        options.StandardInput.Should().BeEmpty("DetectStaleConflictMarkers 同样禁止继承父 stdin（FIX005）");
    }

    [Fact]
    public async Task ExecuteArgvAsync_UsesArgumentListAndSkipsShellBlacklist() {
        var (mock, captured) = CreateCapturingProcessService();
        var arguments = new[] { "commit", "-m", "feat: 多行\n\nCo-Authored-By: Claude <noreply@anthropic.com>" };

        await using var runner = new GitCommandRunner(mock.Object, null);
        await runner.ExecuteArgvAsync(arguments);

        var options = captured[0] ?? throw new Xunit.Sdk.XunitException("未捕获 ProcessOptions");
        options.FileName.Should().Be("git");
        options.ArgumentList.Should().Equal(arguments, "数据参数必须逐项进入 ArgumentList，不经过命令行字符串拼接");
        options.Arguments.Should().BeEmpty();
        options.SkipArgumentValidation.Should().BeTrue("ArgumentList 无 shell 解析，合法数据可含换行与尖括号（ADR 0259）");
    }

    [Fact(Timeout = 15000)]
    public async Task ExecuteArgvAsync_MultilineQuotesAndBrackets_CommitsExactMessage() {
        var tmp = Path.Combine(Path.GetTempPath(), $"git-argv-test-{Guid.NewGuid():N}");
        _fs.CreateDirectory(tmp);
        try {
            await InitRepoAsync(tmp);
            await _fs.WriteAllTextAsync(Path.Combine(tmp, "file.txt"), "changed");
            await _runner.ExecuteAsync("add -A", DirectoryPath.From(tmp));
            var message = "feat: 多行提交\n\nCo-Authored-By: Claude <noreply@anthropic.com>\n含引号 \"double\" 与结尾反斜杠 \\";

            var commit = await _runner.ExecuteArgvAsync(["commit", "-m", message], DirectoryPath.From(tmp));

            commit.Success.Should().BeTrue(commit.Error);
            var log = await _runner.ExecuteArgvAsync(["log", "-1", "--format=%B"], DirectoryPath.From(tmp));
            log.Success.Should().BeTrue(log.Error);
            log.Output.Replace("\r\n", "\n").TrimEnd('\n').Should().Be(message.Replace("\r\n", "\n"));
        } finally {
            try { if (_fs.DirectoryExists(tmp)) _fs.DeleteDirectory(tmp, true); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"清理临时目录失败: {ex.Message}"); }
        }
    }

    private static (Mock<IProcessService> Mock, ProcessOptions?[] Captured) CreateCapturingProcessService() {
        var captured = new ProcessOptions?[1];
        var mock = new Mock<IProcessService>();
        mock.Setup(p => p.ExecuteAsync(It.IsAny<ProcessOptions>(), It.IsAny<CancellationToken>()))
            .Callback<ProcessOptions, CancellationToken>((opt, _) => captured[0] = opt)
            .ReturnsAsync(new ProcessResult {
                ExitCode = 0,
                StandardOutput = string.Empty,
                StandardError = string.Empty,
                ExecutionTime = TimeSpan.Zero,
            });
        return (mock, captured);
    }

    private async Task InitRepoAsync(string dir) {
        await _runner.ExecuteAsync("init", DirectoryPath.From(dir));
        await _runner.ExecuteAsync("config user.email test@test.com", DirectoryPath.From(dir));
        await _runner.ExecuteAsync("config user.name test", DirectoryPath.From(dir));
        await _fs.WriteAllTextAsync(Path.Combine(dir, "file.txt"), "line1\nline2\nline3");
        await _runner.ExecuteAsync("add -A", DirectoryPath.From(dir));
        await _runner.ExecuteAsync("commit -m init", DirectoryPath.From(dir));
    }
}