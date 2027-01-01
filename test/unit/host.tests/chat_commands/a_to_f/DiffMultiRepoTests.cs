namespace Host.Tests.ChatCommands;

/// <summary>
/// /diff 多仓库标签页单元测试 — 覆盖基础来源组装（旧版一致）、附加 Git 仓库探测/去重/标签区分、
/// 按仓库目录取 diff、渲染器来源标签行
/// </summary>
public sealed class DiffMultiRepoTests {
    private static readonly string TestRoot = Path.Combine(Path.GetTempPath(), "jcc-diff-multi-repo-tests");

    private static string P(params string[] parts) => Path.Combine([TestRoot, .. parts]);

    private static GitCommandResult ProbeOk(string toplevel) =>
        new() { Success = true, Output = toplevel, ExitCode = 0 };

    private static GitCommandResult ProbeFail() =>
        new() { Success = false, Output = string.Empty, ExitCode = 128 };

    private static Mock<IFileSystem> MockFileSystem(bool exists) {
        var fs = new Mock<IFileSystem>();
        fs.Setup(f => f.DirectoryExists(It.IsAny<string>())).Returns(exists);
        return fs;
    }

    private static Mock<IGitCommandRunner> MockProbeRunner(Func<DirectoryPath?, GitCommandResult> probeMap) {
        var runner = new Mock<IGitCommandRunner>();
        runner.Setup(r => r.ExecuteAsync("rev-parse --show-toplevel", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string args, DirectoryPath? wd, CancellationToken ct) => probeMap(wd));
        return runner;
    }

    private static DiffDialogState StateWithSources(IReadOnlyList<DiffSource> sources, int sourceIndex) => new() {
        DiffData = new DiffData(null, [], [], false),
        ViewMode = DiffViewMode.List,
        SelectedIndex = 0,
        SourceIndex = sourceIndex,
        Sources = sources,
        ScrollOffset = 0,
    };

    [Fact]
    public void BuildBaseSources_NullTurnDiffService_OnlyContainsCurrent() {
        var (sources, lookup) = DiffSourceAssembly.BuildBaseSources(null);

        sources.Should().HaveCount(1);
        sources[0].Should().BeOfType<DiffSource.Current>();
        lookup.Should().BeEmpty();
    }

    [Fact]
    public void BuildBaseSources_WithTurnDiffService_ContainsCurrentAndTurn() {
        var turnService = new TurnDiffService();
        turnService.RecordUserPrompt("hello");
        turnService.RecordFileEdit("sample.cs", "@@ sample.cs");

        var (sources, lookup) = DiffSourceAssembly.BuildBaseSources(turnService);

        sources.Should().HaveCount(2);
        sources[0].Should().BeOfType<DiffSource.Current>();
        sources[1].Should().BeOfType<DiffSource.Turn>();
        lookup.Should().HaveCount(1);
    }

    [Fact]
    public async Task BuildAsync_AdditionalGitRepos_DedupeAndSkipCurrentRepository() {
        var currentDirectory = DirectoryPath.From(P("work", "current"));
        var fs = MockFileSystem(true);
        var runner = MockProbeRunner(wd => wd?.Value switch {
            _ when wd?.Value == P("repos", "alpha-dir") => ProbeOk(P("repos", "alpha")),
            _ when wd?.Value == P("repos", "beta-dir") => ProbeOk(P("repos", "beta")),
            _ when wd?.Value == P("repos", "alpha-dup") => ProbeOk(P("repos", "alpha")),
            _ when wd?.Value == P("work", "current-sub") => ProbeOk(P("work", "current")),
            _ when wd?.Value == P("not-a-repo") => ProbeFail(),
            _ => throw new InvalidOperationException("boom"),
        });

        var sources = await DiffRepoSourceBuilder.BuildAsync(
            runner.Object, fs.Object, currentDirectory,
            new[] { P("repos", "alpha-dir"), P("repos", "beta-dir"), P("repos", "alpha-dup"), P("work", "current-sub"), P("not-a-repo"), P("broken") },
            CancellationToken.None);

        sources.Should().HaveCount(2);
        sources.Select(s => s.RepositoryDirectory.Value).Should().Equal([P("repos", "alpha"), P("repos", "beta")]);
        sources.Select(s => s.Label).Should().Equal(["alpha", "beta"]);
    }

    [Fact]
    public async Task BuildAsync_DuplicateLeafLabels_DisambiguatedWithParentLeaf() {
        var currentDirectory = DirectoryPath.From(P("work", "current"));
        var fs = MockFileSystem(true);
        var runner = MockProbeRunner(wd => ProbeOk(wd?.Value ?? string.Empty));

        var sources = await DiffRepoSourceBuilder.BuildAsync(
            runner.Object, fs.Object, currentDirectory,
            new[] { P("x", "alpha"), P("y", "alpha") },
            CancellationToken.None);

        sources.Should().HaveCount(2);
        sources.Select(s => s.Label).Should().Equal(["alpha (x)", "alpha (y)"]);
    }

    [Fact]
    public async Task BuildAsync_MissingDirectory_SilentlySkippedWithoutGitCall() {
        var fs = MockFileSystem(false);
        var runner = new Mock<IGitCommandRunner>();

        var sources = await DiffRepoSourceBuilder.BuildAsync(
            runner.Object, fs.Object, DirectoryPath.From(P("work", "current")),
            new[] { P("missing", "repo") },
            CancellationToken.None);

        sources.Should().BeEmpty();
        runner.Verify(
            r => r.ExecuteAsync(It.IsAny<string>(), It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()),
            Times.Never, "目录不存在不能触发 git 探测");
    }

    [Fact]
    public async Task FetchDiffData_WithRepositoryDirectory_RunsGitInThatDirectory() {
        var fs = new Mock<IFileSystem>();
        fs.Setup(f => f.GetCurrentDirectory()).Returns(P("cwd"));
        var runner = new Mock<IGitCommandRunner>();
        runner.Setup(r => r.ExecuteAsync("diff --stat", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = true, Output = "sample.cs | 2 +-", ExitCode = 0 });

        var service = new GitDiffService(fs.Object, runner.Object, DirectoryPath.From(P("repos", "alpha")));
        var data = await service.FetchDiffDataAsync(CancellationToken.None);

        runner.Verify(
            r => r.ExecuteAsync("diff --stat", It.Is<DirectoryPath?>(d => d.HasValue && d.Value.Value == P("repos", "alpha")), It.IsAny<CancellationToken>()),
            Times.Once());
        data.Files.Should().HaveCount(1);
        data.Files[0].Path.Should().Be("sample.cs");
    }

    [Fact]
    public async Task FetchDiffData_Overload_UsesRequestedRepositoryDirectory() {
        var fs = new Mock<IFileSystem>();
        fs.Setup(f => f.GetCurrentDirectory()).Returns(P("cwd"));
        var runner = new Mock<IGitCommandRunner>();
        runner.Setup(r => r.ExecuteAsync("diff --stat", It.IsAny<DirectoryPath?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GitCommandResult { Success = true, Output = string.Empty, ExitCode = 0 });

        var service = new GitDiffService(fs.Object, runner.Object);
        await service.FetchDiffDataAsync(DirectoryPath.From(P("repos", "beta")), CancellationToken.None);

        runner.Verify(
            r => r.ExecuteAsync("diff --stat", It.Is<DirectoryPath?>(d => d.HasValue && d.Value.Value == P("repos", "beta")), It.IsAny<CancellationToken>()),
            Times.Once());
    }

    [Fact]
    public void Render_RepoSource_ShowsRepositoryLabelRow() {
        var sources = new DiffSource[] { new DiffSource.Current(), new DiffSource.Repo(DirectoryPath.From(P("x", "beta")), "beta") };
        var output = new DiffDialogRenderer().Render(StateWithSources(sources, 1));

        output.Should().Contain("仓库: beta");
    }

    [Fact]
    public void Render_RepositoryLabelDisabled_RepoSourceStillPresent_NoLabelRow() {
        var sources = new DiffSource[] { new DiffSource.Current(), new DiffSource.Repo(DirectoryPath.From(P("x", "beta")), "beta") };
        var renderer = new DiffDialogRenderer { ShowRepositoryLabel = false };
        var output = renderer.Render(StateWithSources(sources, 1));

        sources.OfType<DiffSource.Repo>().Should().HaveCount(1, "子开关关只隐藏标签行，Repo 来源 tab 仍在");
        output.Should().NotContain("仓库:");
    }

    [Fact]
    public void Render_CurrentSource_DoesNotShowRepositoryLabelRow() {
        var sources = new DiffSource[] { new DiffSource.Current(), new DiffSource.Repo(DirectoryPath.From(P("x", "beta")), "beta") };
        var output = new DiffDialogRenderer().Render(StateWithSources(sources, 0));

        output.Should().NotContain("仓库:");
    }

    [Fact]
    public void Render_TurnSource_DoesNotShowRepositoryLabelRow() {
        var sources = new DiffSource[] { new DiffSource.Current(), new DiffSource.Turn(1, "preview") };
        var output = new DiffDialogRenderer().Render(StateWithSources(sources, 1));

        output.Should().NotContain("仓库:");
    }
}
