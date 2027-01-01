namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK418 终端标题片段测试 — 模型/目录可选片段以 ` · ` 追加；空白片段省略分隔符；
/// busy 动画前缀不受片段影响；Clear 还原空标题；旧三参构造兼容。
/// </summary>
public sealed class TerminalTitle418Tests
{
    /// <summary>标题写入捕获器（委托注入 — Core 零依赖不持平台 API，对齐 clipboard 注入先例）。</summary>
    private sealed class TitleCapture
    {
        public readonly List<string> Writes = [];
        public void Set(string title) => Writes.Add(title);
        public string? Last => Writes.Count > 0 ? Writes[^1] : null;
    }

    [Fact]
    public void Title_WithModelOnly_JoinsFragment()
    {
        var capture = new TitleCapture();
        var tracker = new TerminalTitleTracker("JoinCode", capture.Set, false, model: "glm-4.7");
        tracker.SetStatus(TerminalSessionStatus.Idle);

        Assert.Equal("✳ JoinCode · glm-4.7", capture.Last);
    }

    [Fact]
    public void Title_WithModelAndCwd_JoinsFragments()
    {
        var capture = new TitleCapture();
        var tracker = new TerminalTitleTracker("JoinCode", capture.Set, false, model: "glm-4.7", cwd: @"D:\project");
        tracker.SetStatus(TerminalSessionStatus.Idle);

        Assert.Equal("✳ JoinCode · glm-4.7 · D:\\project", capture.Last);
    }

    [Fact]
    public void Title_BlankFragments_OmitSeparator()
    {
        var capture = new TitleCapture();
        var tracker = new TerminalTitleTracker("JoinCode", capture.Set, false, model: " ", cwd: null);
        tracker.SetStatus(TerminalSessionStatus.Idle);

        Assert.Equal("✳ JoinCode", capture.Last);
    }

    [Fact]
    public void Title_Busy_AnimationPrefixKeptWithFragments()
    {
        var capture = new TitleCapture();
        var tracker = new TerminalTitleTracker("JoinCode", capture.Set, false, model: "glm-4.7");
        tracker.SetStatus(TerminalSessionStatus.Busy);

        Assert.Equal("⠂ JoinCode · glm-4.7", capture.Last);
    }

    [Fact]
    public void Clear_WritesEmptyTitle_WithFragments()
    {
        var capture = new TitleCapture();
        var tracker = new TerminalTitleTracker("JoinCode", capture.Set, false, model: "glm-4.7", cwd: @"D:\project");
        tracker.SetStatus(TerminalSessionStatus.Busy);
        tracker.Clear();

        Assert.Equal(string.Empty, capture.Last);
    }
}
