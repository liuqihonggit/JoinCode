namespace NativeTui.Tests.Repl;

/// <summary>
/// AI 回复行内代码文件路径解析回归测试 — 工作区内已存在文件解析（含 :行号）、
/// 拒绝 .. 路径穿越、拒绝不存在路径与 URL。
/// </summary>
public sealed class WorkspaceFileLinkResolverTests : IDisposable
{
    private readonly string _root;

    public WorkspaceFileLinkResolverTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "jcc-wslink-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        File.WriteAllText(Path.Combine(_root, "README.md"), "# demo");
        File.WriteAllText(Path.Combine(_root, "src", "App.cs"), "class App {}");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void TryResolve_ExistingRelativeFileWithLine_Succeeds()
    {
        var ok = WorkspaceFileLinkResolver.TryResolve(_root, "src/App.cs:12", out var fullPath, out var line);

        Assert.True(ok);
        Assert.Equal(Path.Combine(_root, "src", "App.cs"), fullPath);
        Assert.Equal(12, line);
    }

    [Fact]
    public void TryResolve_PathTraversalOutsideWorkspace_Rejected()
    {
        var ok = WorkspaceFileLinkResolver.TryResolve(_root, "../README.md", out _, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryResolve_UrlOrNonExistent_Rejected()
    {
        Assert.False(WorkspaceFileLinkResolver.TryResolve(_root, "https://github.com/", out _, out _));
        Assert.False(WorkspaceFileLinkResolver.TryResolve(_root, "src/Missing.cs", out _, out _));
    }
}
