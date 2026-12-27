namespace Hands.Tests.Integration;

/// <summary>
/// UpgradeService 下载/SHA256/应用更新单元测试
/// > ADR: 0064
/// </summary>
public sealed class UpgradeServiceUpdateTests {
    private readonly HttpClient _httpClient;
    private readonly IFileSystem _fs;

    public UpgradeServiceUpdateTests() {
        _httpClient = new HttpClient();
        _fs = new IO.FileSystem.PhysicalFileSystem();
    }

    [Fact]
    public async Task GetLatestVersionAsync_WithUpdateSource_UsesManifestInsteadOfGitHub() {
        var manifest = new UpdateManifest {
            LatestVersion = "3.5.7",
            Channel = "stable",
            Releases = []
        };
        var source = new MockUpdateSource(manifest);
        await using var service = new UpgradeService(_httpClient, _fs, updateSource: source);

        var version = await service.GetLatestVersionAsync();

        version.Should().Be(new Version(3, 5, 7));
    }

    [Fact]
    public async Task GetUpdateEntryAsync_SettingsLocalSource_ResolvesWithoutExplicitSource() {
        using var env = EnvVarScope.Set("JCC_UPDATE_SOURCE_TYPE", null)
            .Add("JCC_UPDATE_MANIFEST_URL", null)
            .Add("JCC_UPDATE_CHANNEL", null);
        var fs = TestFileSystem.Current;
        var manifestPath = "/test/update-manifest.json";
        await fs.WriteAllTextAsync(manifestPath,
            """{"latestVersion":"999.0.0","channel":"stable","releases":[{"version":"999.0.0","downloadUrl":"jcc.exe","sha256":"abc","sizeBytes":10}]}""");
        await ConfigLoader.SaveSettingsJsonAsync(new SettingsJson {
            Update = new UpdateSourceConfig { SourceType = "local", ManifestUrl = manifestPath },
        }, fs);
        await using var service = new UpgradeService(_httpClient, fs);

        var entry = await service.GetUpdateEntryAsync();

        entry.Should().NotBeNull();
        entry!.Version.Should().Be("999.0.0");
    }

    [Fact]
    public async Task GetUpdateEntryAsync_NewerVersionExists_ReturnsEntry() {
        var manifest = new UpdateManifest {
            LatestVersion = "999.0.0",
            Channel = "stable",
            Releases =
            [
                new UpdateManifestEntry
                {
                    Version = "999.0.0",
                    DownloadUrl = "http://test/jcc.exe",
                    Sha256 = "abc",
                    SizeBytes = 100
                }
            ]
        };
        var source = new MockUpdateSource(manifest);
        await using var service = new UpgradeService(_httpClient, _fs, updateSource: source);

        var entry = await service.GetUpdateEntryAsync();

        entry.Should().NotBeNull();
        entry!.Version.Should().Be("999.0.0");
    }

    [Fact]
    public async Task GetUpdateEntryAsync_NoNewerVersion_ReturnsNull() {
        var manifest = new UpdateManifest {
            LatestVersion = "0.0.1",
            Channel = "stable",
            Releases =
            [
                new UpdateManifestEntry
                {
                    Version = "0.0.1",
                    DownloadUrl = "http://test/jcc.exe",
                    Sha256 = "abc",
                    SizeBytes = 100
                }
            ]
        };
        var source = new MockUpdateSource(manifest);
        await using var service = new UpgradeService(_httpClient, _fs, updateSource: source);

        var entry = await service.GetUpdateEntryAsync();

        entry.Should().BeNull();
    }

    [Fact]
    public async Task GetUpdateEntryAsync_EmptyReleases_ReturnsNull() {
        var manifest = new UpdateManifest {
            LatestVersion = "1.0.0",
            Channel = "stable",
            Releases = []
        };
        var source = new MockUpdateSource(manifest);
        await using var service = new UpgradeService(_httpClient, _fs, updateSource: source);

        var entry = await service.GetUpdateEntryAsync();

        entry.Should().BeNull();
    }

    [Fact]
    public async Task DownloadUpdateAsync_SettingsLocalSource_DownloadsAndVerifiesSha() {
        using var env = EnvVarScope.Set("JCC_UPDATE_SOURCE_TYPE", null)
            .Add("JCC_UPDATE_MANIFEST_URL", null);
        var fs = TestFileSystem.Current;
        var content = "Local update payload"u8.ToArray();
        var manifestPath = "/test/update-manifest-dl.json";
        await fs.WriteAllBytesAsync("/test/jcc.exe", content);
        await fs.WriteAllTextAsync(manifestPath,
            """{"latestVersion":"999.0.0","channel":"stable","releases":[{"version":"999.0.0","downloadUrl":"jcc.exe","sha256":"926312b6f77c3b5747b6ead63018e4ab12c167cef1f39a6d2638dab186ca648b","sizeBytes":20}]}""");
        await ConfigLoader.SaveSettingsJsonAsync(new SettingsJson {
            Update = new UpdateSourceConfig { SourceType = "local", ManifestUrl = manifestPath },
        }, fs);
        await using var service = new UpgradeService(_httpClient, fs);
        var entry = new UpdateManifestEntry {
            Version = "999.0.0",
            DownloadUrl = "jcc.exe",
            Sha256 = "926312b6f77c3b5747b6ead63018e4ab12c167cef1f39a6d2638dab186ca648b",
            SizeBytes = 20
        };

        var result = await service.DownloadUpdateAsync(entry);

        result.Success.Should().BeTrue(result.ErrorMessage ?? "no error");
        result.DownloadedPath.Should().NotBeNull();
        if (result.DownloadedPath is not null && fs.FileExists(result.DownloadedPath))
            fs.DeleteFile(result.DownloadedPath);
    }

    [Fact]
    public async Task DownloadUpdateAsync_CorrectSha256_ReturnsSuccess() {
        var content = "Hello Update World!"u8.ToArray();
        var sha256 = await ComputeSha256Async(content);
        var manifest = new UpdateManifest {
            LatestVersion = "999.0.0",
            Channel = "stable",
            Releases = []
        };
        var source = new MockUpdateSource(manifest, content);
        await using var service = new UpgradeService(_httpClient, _fs, updateSource: source);
        var entry = new UpdateManifestEntry {
            Version = "999.0.0",
            DownloadUrl = "http://test/jcc.exe",
            Sha256 = sha256,
            SizeBytes = content.Length
        };

        var result = await service.DownloadUpdateAsync(entry);

        result.Success.Should().BeTrue();
        result.DownloadedPath.Should().NotBeNull();
        result.RequiresRestart.Should().BeFalse();

        if (result.DownloadedPath is not null && _fs.FileExists(result.DownloadedPath))
            _fs.DeleteFile(result.DownloadedPath);
    }

    [Fact]
    public async Task DownloadUpdateAsync_WrongSha256_ReturnsFailed() {
        var content = "Hello Update World!"u8.ToArray();
        var manifest = new UpdateManifest {
            LatestVersion = "999.0.0",
            Channel = "stable",
            Releases = []
        };
        var source = new MockUpdateSource(manifest, content);
        await using var service = new UpgradeService(_httpClient, _fs, updateSource: source);
        var entry = new UpdateManifestEntry {
            Version = "999.0.0",
            DownloadUrl = "http://test/jcc.exe",
            Sha256 = "0000000000000000000000000000000000000000000000000000000000000000",
            SizeBytes = content.Length
        };

        var result = await service.DownloadUpdateAsync(entry);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("SHA256");
    }

    [Fact]
    public async Task DownloadUpdateAsync_WithProgress_ReportsProgress() {
        var content = new byte[81920 * 3 + 1000];
        Random.Shared.NextBytes(content);
        var sha256 = await ComputeSha256Async(content);
        var manifest = new UpdateManifest {
            LatestVersion = "999.0.0",
            Channel = "stable",
            Releases = []
        };
        var source = new MockUpdateSource(manifest, content);
        await using var service = new UpgradeService(_httpClient, _fs, updateSource: source);
        var entry = new UpdateManifestEntry {
            Version = "999.0.0",
            DownloadUrl = "http://test/jcc.exe",
            Sha256 = sha256,
            SizeBytes = content.Length
        };
        // 内联同步 IProgress（禁用 Progress<T>）：Progress<T> 回调经同步上下文异步投递，
        // DownloadUpdateAsync 返回时末条进度可能尚未执行 → 断言停在块边界偶发红（CI run 39629867210 实证：
        // 期望 246760 实收 163840）。内联 Report 在下载线程直接调用，返回后队列必然完整
        var progressReports = new System.Collections.Concurrent.ConcurrentQueue<UpdateDownloadProgress>();
        IProgress<UpdateDownloadProgress> progress = new InlineProgress<UpdateDownloadProgress>(progressReports.Enqueue);

        var result = await service.DownloadUpdateAsync(entry, progress);

        result.Success.Should().BeTrue();
        progressReports.Should().NotBeEmpty();
        progressReports.Last().BytesDownloaded.Should().Be(content.Length);

        if (result.DownloadedPath is not null && _fs.FileExists(result.DownloadedPath))
            _fs.DeleteFile(result.DownloadedPath);
    }

    /// <summary>同步内联 IProgress — Report 在调用线程直接执行回调（无异步投递竞态，测试确定性等待用）</summary>
    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T> {
        public void Report(T value) => report(value);
    }

    [Fact]
    public async Task ApplyUpdateAsync_NonExistentFile_ReturnsFailed() {
        await using var service = new UpgradeService(_httpClient, _fs);

        var result = await service.ApplyUpdateAsync("/nonexistent/path/jcc.exe.new");

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("不存在");
    }

    [Fact]
    public async Task ApplyUpdateAsync_NonCliHost_RefusesSingleExeReplacement() {
        await using var service = new UpgradeService(_httpClient, _fs);
        var dir = _fs.CombinePath(Path.GetTempPath(), $"upgrade_guard_{Guid.NewGuid():N}");
        _fs.CreateDirectory(dir);
        var fakeNew = _fs.CombinePath(dir, "jcc.exe.new");
        await _fs.WriteAllTextAsync(fakeNew, "new exe content");
        try {
            var result = await service.ApplyUpdateAsync(fakeNew);

            result.Success.Should().BeFalse("测试宿主不是 jcc.exe：单文件替换必须被拒绝，否则 GUI 宿主会被 jcc.exe 覆盖");
            result.ErrorMessage.Should().Contain("单文件替换仅支持 jcc.exe");
            _fs.FileExists(fakeNew).Should().BeTrue("拒绝时不得改动任何文件");
        } finally {
            _fs.DeleteDirectory(dir, true);
        }
    }

    private static async Task<string> ComputeSha256Async(byte[] data) {
        using var sha256 = SHA256.Create();
        var hash = await sha256.ComputeHashAsync(new MemoryStream(data));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private sealed class MockUpdateSource : IUpdateSource {
        private readonly UpdateManifest _manifest;
        private readonly byte[]? _downloadContent;

        public MockUpdateSource(UpdateManifest manifest, byte[]? downloadContent = null) {
            _manifest = manifest;
            _downloadContent = downloadContent;
        }

        public UpdateSourceType Type => UpdateSourceType.Static;

        public Task<UpdateManifest?> GetManifestAsync(CancellationToken ct = default)
            => Task.FromResult<UpdateManifest?>(_manifest);

        public Task<Stream> DownloadAsync(
            UpdateManifestEntry entry,
            IProgress<UpdateDownloadProgress>? progress = null,
            CancellationToken ct = default) {
            if (_downloadContent is null)
                throw new InvalidOperationException("MockUpdateSource: 未设置下载内容");
            return Task.FromResult<Stream>(new MemoryStream(_downloadContent));
        }

        public Task<string?> GetDownloadUrlAsync(UpdateManifestEntry entry, CancellationToken ct = default)
            => Task.FromResult<string?>(null);
    }
}