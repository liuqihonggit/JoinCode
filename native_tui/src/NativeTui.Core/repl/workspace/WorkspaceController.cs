namespace NativeTui.Core.Repl;

/// <summary>
/// 工作区控制器（TASK407 — right-side multi-column workspace）：
/// 主对话左侧保留、右侧并排显示文档/代码/图片预览与子代理转录。
/// 纯逻辑状态机：文件加载由宿主注入回调；开关：Workspace（总）/ WorkspacePreview（预览）/
/// WorkspaceSubagent（子代理转录）。窄终端由渲染层决定是否实际分栏。
/// </summary>
public sealed class WorkspaceController
{
    /// <summary>最大标签页数（参数 Workspace.MaxTabs，默认 8 — 超出丢最旧）。</summary>
    public static readonly int MaxTabs = TuiParams.GetInt("Workspace.MaxTabs");

    /// <summary>文本/代码预览大小上限字节数（参数 Workspace.MaxTextBytes，默认 1 MB）。</summary>
    public static readonly int MaxTextBytes = TuiParams.GetInt("Workspace.MaxTextBytes");

    /// <summary>图片预览大小上限字节数（参数 Workspace.MaxImageBytes，默认 8 MB）。</summary>
    public static readonly int MaxImageBytes = TuiParams.GetInt("Workspace.MaxImageBytes");

    private readonly List<WorkspaceTab> _tabs = [];
    private int _activeIndex;
    private int _scrollOffset;

    /// <summary>工作区总开关（JCC_TUI_WORKSPACE）。</summary>
    public bool Enabled { get; set; }

    /// <summary>文件预览子开关（JCC_TUI_WORKSPACE_PREVIEW，需总开关开启）。</summary>
    public bool PreviewEnabled { get; set; }

    /// <summary>子代理转录子开关（JCC_TUI_WORKSPACE_SUBAGENT，需总开关开启）。</summary>
    public bool SubagentEnabled { get; set; }

    /// <summary>面板是否展开（且至少有一个标签页）。</summary>
    public bool IsOpen { get; private set; }

    /// <summary>标签页快照。</summary>
    public IReadOnlyList<WorkspaceTab> Tabs => _tabs;

    /// <summary>当前活动页索引。</summary>
    public int ActiveIndex => _activeIndex;

    /// <summary>当前页滚动偏移。</summary>
    public int ScrollOffset => _scrollOffset;

    /// <summary>当前页（空列表返回 null）。</summary>
    public WorkspaceTab? ActiveTab =>
        _activeIndex >= 0 && _activeIndex < _tabs.Count ? _tabs[_activeIndex] : null;

    /// <summary>展开/收起面板（无标签页时展开无意义 — 返回 false）。</summary>
    public bool Toggle()
    {
        if (!Enabled || _tabs.Count == 0)
        {
            IsOpen = false;
            return false;
        }

        IsOpen = !IsOpen;
        return true;
    }

    /// <summary>收起面板（保留标签页）。</summary>
    public void Collapse() => IsOpen = false;

    /// <summary>打开文件 — 复用同路径既有标签页；成功/失败均生成提示页以便用户看到原因。</summary>
    /// <param name="path">用户输入的路径。</param>
    /// <param name="loader">宿主加载委托（null = 预览能力未接入）。</param>
    /// <returns>是否已打开（含错误提示页）。</returns>
    public bool OpenFile(string path, Func<string, WorkspaceFileLoadResult>? loader)
    {
        if (!Enabled || !PreviewEnabled)
        {
            return false;
        }

        var trimmed = path.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        var existing = _tabs.FindIndex(tab => tab.SourcePath is { } source && string.Equals(source, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            _activeIndex = existing;
            _scrollOffset = 0;
            IsOpen = true;
            return true;
        }

        WorkspaceFileLoadResult result;
        if (loader is null)
        {
            result = new WorkspaceFileLoadResult(false, Error: "预览能力未接入（宿主未注入文件加载器）");
        }
        else
        {
            try
            {
                result = loader(trimmed);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                result = new WorkspaceFileLoadResult(false, Error: ex.Message);
            }
        }

        var title = Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(title))
        {
            title = trimmed;
        }

        WorkspaceTab tab;
        if (!result.Success)
        {
            tab = new WorkspaceTab(title, WorkspaceTabKind.Document, trimmed, Message: result.Error ?? "加载失败");
        }
        else if (result.Image is { } image)
        {
            tab = new WorkspaceTab(title, WorkspaceTabKind.Image, trimmed, Image: image);
        }
        else
        {
            var text = result.Text ?? string.Empty;
            var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            tab = new WorkspaceTab(title, result.IsCode ? WorkspaceTabKind.Code : WorkspaceTabKind.Document, trimmed, lines);
        }

        AddTab(tab);
        return true;
    }

    /// <summary>写入子代理转录页（单页复用 — 重复调用替换内容）。</summary>
    /// <param name="lines">转录行（状态行 + 活动日志）。</param>
    /// <returns>是否成功（开关关闭或内容为空返回 false）。</returns>
    public bool OpenSubagent(IReadOnlyList<string>? lines)
    {
        if (!Enabled || !SubagentEnabled)
        {
            return false;
        }

        var content = lines is { Count: > 0 } ? lines : ["当前没有子代理活动记录"];
        var existing = _tabs.FindIndex(static tab => tab.Kind == WorkspaceTabKind.Subagent);
        var tab = new WorkspaceTab("子代理转录", WorkspaceTabKind.Subagent, Lines: content);
        if (existing >= 0)
        {
            _tabs[existing] = tab;
            _activeIndex = existing;
        }
        else
        {
            AddTab(tab);
        }

        _scrollOffset = 0;
        return true;
    }

    /// <summary>切换到下一标签页（循环）。</summary>
    public bool NextTab()
    {
        if (_tabs.Count == 0)
        {
            return false;
        }
        _activeIndex = (_activeIndex + 1) % _tabs.Count;
        _scrollOffset = 0;
        return true;
    }

    /// <summary>切换到上一标签页（循环）。</summary>
    public bool PrevTab()
    {
        if (_tabs.Count == 0)
        {
            return false;
        }
        _activeIndex = (_activeIndex - 1 + _tabs.Count) % _tabs.Count;
        _scrollOffset = 0;
        return true;
    }

    /// <summary>按 1-based 序号选择标签页。</summary>
    public bool SelectTab(int oneBasedIndex)
    {
        var index = oneBasedIndex - 1;
        if (index < 0 || index >= _tabs.Count)
        {
            return false;
        }
        _activeIndex = index;
        _scrollOffset = 0;
        return true;
    }

    /// <summary>关闭当前标签页（还剩标签则激活相邻页；空则收起面板）。</summary>
    public bool CloseActive()
    {
        if (_activeIndex < 0 || _activeIndex >= _tabs.Count)
        {
            return false;
        }
        _tabs.RemoveAt(_activeIndex);
        _scrollOffset = 0;
        if (_tabs.Count == 0)
        {
            _activeIndex = 0;
            IsOpen = false;
            return true;
        }
        _activeIndex = Math.Min(_activeIndex, _tabs.Count - 1);
        return true;
    }

    /// <summary>面板内滚动（contentRows 为可见内容行数 — clamp 到内容上限）。</summary>
    public void ScrollBy(int delta, int contentRows, int paneWidth = 40)
    {
        var max = MaxScrollFor(contentRows, paneWidth);
        _scrollOffset = Math.Clamp(_scrollOffset + delta, 0, max);
    }

    /// <summary>滚动到顶。</summary>
    public void ScrollToTop() => _scrollOffset = 0;

    /// <summary>滚动到底（contentRows 为可见内容行数）。</summary>
    public void ScrollToBottom(int contentRows, int paneWidth = 40) => _scrollOffset = MaxScrollFor(contentRows, paneWidth);

    /// <summary>当前页最大滚动偏移（图片页按缩放后的半块行数计）。</summary>
    public int MaxScrollFor(int contentRows, int paneWidth = 40)
    {
        if (contentRows <= 0 || ActiveTab is not { } tab)
        {
            return 0;
        }
        var total = tab.Kind == WorkspaceTabKind.Image && tab.Image is { } image
            ? WorkspaceRenderer.ImageLayout(image, Math.Max(8, paneWidth - 2), contentRows).Rows
            : tab.Lines?.Count ?? 0;
        return Math.Max(0, total - contentRows);
    }

    /// <summary>投影渲染数据（每帧由宿主调用 — paneWidth 用于文本折行）。</summary>
    public WorkspaceScreenData? BuildView(int paneWidth, int contentRows)
    {
        if (!IsOpen || ActiveTab is not { } tab)
        {
            return null;
        }

        var wrapWidth = Math.Max(8, paneWidth - 2);
        var lines = tab.Lines is { Count: > 0 } source
            ? WrapLines(source, wrapWidth)
            : [];
        var max = MaxScrollFor(contentRows, paneWidth);
        var offset = Math.Clamp(_scrollOffset, 0, max);
        var tabs = _tabs.Select((item, index) => $"{index + 1}:{item.Title}").ToList();
        return new WorkspaceScreenData(tabs, _activeIndex, tab.Title, tab.Kind, lines, tab.Image, tab.Message, offset, max);
    }

    private void AddTab(WorkspaceTab tab)
    {
        while (_tabs.Count >= MaxTabs)
        {
            _tabs.RemoveAt(0);
        }
        _tabs.Add(tab);
        _activeIndex = _tabs.Count - 1;
        _scrollOffset = 0;
        IsOpen = true;
    }

    private static List<string> WrapLines(IReadOnlyList<string> source, int width)
    {
        var wrapped = new List<string>(source.Count);
        foreach (var line in source)
        {
            if (line.Length <= width)
            {
                wrapped.Add(line);
                continue;
            }
            var rest = line;
            while (rest.Length > width)
            {
                wrapped.Add(rest[..width]);
                rest = rest[width..];
            }
            wrapped.Add(rest);
        }
        return wrapped;
    }
}
