namespace Hands.Shell.Tests.Core;

/// <summary>
/// 命令时长记忆（ADR 0172）：特征键稳定性、默认超时抬升、样本过滤与跨实例落盘往返
/// </summary>
public sealed class ToolDurationHistoryTests {
    private const string FilePath = "/state/tool-durations.json";

    [Fact]
    public void Signature_UsesDirNameAndFirstTwoTokens() {
        // 特征键只取"目录末段"，与盘符/分隔符无关，因此用跨平台路径构造
        ToolDurationHistory.Signature("dotnet build -c Debug", Path.Combine("project", "w3"))
            .Should().Be("w3::dotnet build");
        ToolDurationHistory.Signature("npm run build", Path.Combine("repo", "app"))
            .Should().Be("app::npm run");
        ToolDurationHistory.Signature("   ", Path.Combine("repo")).Should().BeEmpty();
    }

    [Fact]
    public void SuggestTimeoutMs_NoHistory_ReturnsFallback() {
        var history = Create();

        history.SuggestTimeoutMs("w3::dotnet build", 180_000).Should().Be(180_000);
    }

    [Fact]
    public void SuggestTimeoutMs_AfterSlowRuns_RaisesAboveDefault() {
        var history = Create();
        foreach (var ms in new[] { 240_000, 252_000, 231_000 })
            history.Record("w3::dotnet build", ms);

        var suggested = history.SuggestTimeoutMs("w3::dotnet build", 180_000);

        suggested.Should().BeGreaterThan(240_000, "上次要 4 分钟，默认 3 分钟会再次转后台并重跑");
        suggested.Should().BeLessThanOrEqualTo(252_000 * 2, "推荐值不应失控放大");
    }

    [Fact]
    public void SuggestTimeoutMs_LongRun_ClampedToSafeCeiling() {
        var history = Create();
        history.Record("w3::compile", 40 * 60 * 1000);

        history.SuggestTimeoutMs("w3::compile", 180_000).Should().Be(ToolDurationHistory.MaxSuggestMs);
    }

    [Fact]
    public void Record_IgnoresNoiseSamples() {
        var history = Create();
        history.Record("w3::ls", 120);
        history.Record("w3::ls", 5 * 60 * 60 * 1000);

        history.TypicalMs("w3::ls").Should().BeNull("缓存命中和异常挂起都不代表命令本身耗时");
    }

    [Fact]
    public void Record_KeepsOnlyRecentSamples() {
        var history = Create();
        for (var i = 1; i <= ToolDurationHistory.MaxSamples + 4; i++)
            history.Record("w3::dotnet test", i * 1000);

        // 只留最近 8 个样本（5s..12s）→ 中位数 8s；若旧样本没被淘汰会明显偏低
        history.TypicalMs("w3::dotnet test").Should().Be(8_000);
    }

    [Fact]
    public void Record_PersistsAcrossInstances() {
        var storage = new InMemoryStorage();
        var first = Create(storage);
        first.Record("w3::dotnet build", 240_000);

        var second = Create(storage);

        second.SuggestTimeoutMs("w3::dotnet build", 180_000)
            .Should().BeGreaterThan(240_000, "耗时记忆必须跨会话/跨上下文压缩存活，这正是落盘的目的");
    }

    /// <summary>构造带内存文件系统的实例</summary>
    private static ToolDurationHistory Create(InMemoryStorage? storage = null) =>
        new((storage ?? new InMemoryStorage()).FileSystem, FilePath);

    /// <summary>内存文件系统桩 — 只需文件存在性/读/写/移动，避免测试碰磁盘</summary>
    private sealed class InMemoryStorage {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);

        public InMemoryStorage() {
            var fs = new Mock<IFileSystem>();
            fs.Setup(f => f.FileExists(It.IsAny<string>())).Returns((string path) => _files.ContainsKey(path));
            fs.Setup(f => f.DirectoryExists(It.IsAny<string>())).Returns(true);
            fs.Setup(f => f.ReadAllText(It.IsAny<string>()))
                .Returns((string path) => new ValueTask<string>(_files[path]));
            fs.Setup(f => f.WriteAllText(It.IsAny<string>(), It.IsAny<string>()))
                .Returns((string path, string content) => {
                    _files[path] = content;
                    return ValueTask.CompletedTask;
                });
            fs.Setup(f => f.MoveFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
                .Callback((string source, string dest, bool _) => {
                    _files[dest] = _files[source];
                    _files.Remove(source);
                });
            FileSystem = fs.Object;
        }

        public IFileSystem FileSystem { get; }
    }
}
