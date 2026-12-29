namespace CliNodes.Tests;

/// <summary>CLI 开机预检与跨平台 exe 定位（ADR 0266 小批：提示词动态捕获当前平台可用的 CLI）。</summary>
public sealed class CliPreflightTests {
    private static CliGroupEntry Group(string id, string exe, int local = 1, int @delegate = 0) => new() {
        Id = id,
        Exe = exe,
        Blurb = "测试组",
        LocalCount = local,
        DelegateCount = @delegate,
        ToolIds = ["t1"]
    };

    private sealed class FakeTree {
        public HashSet<string> Files { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<string>> Directories { get; } = new(StringComparer.Ordinal);

        public void AddFile(string path) => Files.Add(path);

        public void AddDirectory(string path, params string[] children) {
            Directories[path] = [.. children];
            Files.Add(path);
        }
    }

    [Fact]
    public void ExecutableName_UsesPlatformSuffix() {
        var name = CliGroupLocator.ExecutableName("jcc-tool-system");

        Assert.Equal(OperatingSystem.IsWindows() ? "jcc-tool-system.exe" : "jcc-tool-system", name);
    }

    [Fact]
    public void LocateCore_PrefersFlatDir_ThenToolsTree_ThenBaseTools_ThenRepo_ThenPath() {
        var tree = new FakeTree();
        var exeName = CliGroupLocator.ExecutableName("jcc-tool-demo");
        var flatDir = "/flat";
        var toolsDir = "/tools-tree";
        var baseDir = "/jcc";
        var repo = "/repo";
        var pathDir = "/bin";
        var flatExe = Path.Combine(flatDir, exeName);
        var treeExe = Path.Combine(toolsDir, "demo", exeName);
        var baseExe = Path.Combine(baseDir, "tools", "demo", exeName);
        var groupBin = Path.Combine(repo, "artifacts", "bin", "jcc_tool_demo", "Debug");
        var tfmDir = Path.Combine(groupBin, "net10.0");
        var repoExe = Path.Combine(tfmDir, exeName);
        var pathExe = Path.Combine(pathDir, exeName);
        tree.AddFile(flatExe);
        tree.AddFile(treeExe);
        tree.AddFile(baseExe);
        tree.AddFile(repoExe);
        tree.AddFile(pathExe);
        tree.AddDirectory(groupBin, tfmDir);

        string? Locate(string? flat, string? tools, string baseRoot, string? repoRoot, string pathEnv) =>
            CliGroupLocator.LocateCore("demo", "jcc-tool-demo", flat, tools, baseRoot, repoRoot, pathEnv,
                path => tree.Files.Contains(path),
                dir => tree.Directories.TryGetValue(dir, out var children) ? children : []);

        // 全都在时：平铺目录最优先
        Assert.Equal(flatExe, Locate(flatDir, toolsDir, baseDir, repo, pathDir));
        // 去掉平铺目录：工具目录树
        Assert.Equal(treeExe, Locate(null, toolsDir, baseDir, repo, pathDir));
        // 去掉环境变量目录：发布布局 <jcc>/tools/<组>
        Assert.Equal(baseExe, Locate(null, null, baseDir, repo, pathDir));
        // 发布布局也没有：仓库开发布局
        tree.Files.Remove(baseExe);
        Assert.Equal(repoExe, Locate(null, null, baseDir, repo, pathDir));
        // 仓库也没有：PATH 兜底
        tree.Files.Remove(repoExe);
        Assert.Equal(pathExe, Locate(null, null, baseDir, repo, pathDir));
        // 哪里都没有：返回 null（不伪造路径）
        tree.Files.Clear();
        Assert.Null(Locate(null, null, baseDir, repo, pathDir));
    }

    [Fact]
    public void ProbeEntry_HostOnly_NeedsNoExecutable() {
        var probe = CliPreflightCatalog.ProbeEntry(Group("hostonly", "jcc-tool-hostonly", local: 0), _ => null);

        Assert.Equal(CliGroupAvailability.HostOnly, probe.Availability);
        Assert.True(probe.IsUsable);
        Assert.Null(probe.ResolvedPath);
    }

    [Fact]
    public void ProbeEntry_Missing_WhenLocatorFindsNothing() {
        var probe = CliPreflightCatalog.ProbeEntry(Group("demo", "jcc-tool-demo"), _ => null);

        Assert.Equal(CliGroupAvailability.Missing, probe.Availability);
        Assert.False(probe.IsUsable);
        Assert.Null(probe.ResolvedPath);
        Assert.Equal(CliGroupLocator.ExecutableName("jcc-tool-demo"), probe.ExecutableName);
    }

    [Fact]
    public void ProbeEntry_Available_RecordsResolvedPathAndPlatformName() {
        var probe = CliPreflightCatalog.ProbeEntry(Group("demo", "jcc-tool-demo"), entry => "/opt/jcc/tools/" + entry.Id + "/jcc-tool-demo");

        Assert.Equal(CliGroupAvailability.Available, probe.Availability);
        Assert.True(probe.IsUsable);
        Assert.Equal("/opt/jcc/tools/demo/jcc-tool-demo", probe.ResolvedPath);
        Assert.Equal(CliGroupLocator.ExecutableName("jcc-tool-demo"), probe.ExecutableName);
    }

    [Fact]
    public void Snapshot_InconclusiveWhenEverythingMissing_ConclusiveWhenAnyAvailable() {
        var missingA = new CliGroupProbe("a", "jcc-tool-a", "jcc-tool-a", CliGroupAvailability.Missing, null);
        var missingB = new CliGroupProbe("b", "jcc-tool-b", "jcc-tool-b", CliGroupAvailability.Missing, null);
        var availableB = missingB with { Availability = CliGroupAvailability.Available, ResolvedPath = "/x/jcc-tool-b" };

        Assert.False(new CliPreflightSnapshot([missingA, missingB]).IsConclusive);
        Assert.True(new CliPreflightSnapshot([missingA, availableB]).IsConclusive);
        Assert.Same(availableB, new CliPreflightSnapshot([missingA, availableB]).Find("b"));
        Assert.Null(new CliPreflightSnapshot([missingA]).Find("b"));
    }

    [Fact]
    public void Catalog_Reload_RecomputesSnapshot() {
        var first = CliPreflightCatalog.Current;
        CliPreflightCatalog.Reload();
        var second = CliPreflightCatalog.Current;

        Assert.NotSame(first, second);
        Assert.Equal(first.Groups.Count, second.Groups.Count);
    }
}