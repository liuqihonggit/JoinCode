namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 多栏工作区与 transcript 选择模式宿主接线（TASK407）。</summary>
public sealed partial class ReplShell
{
    /// <summary>/workspace 拦截命令前缀（本地命令 — 不进入引擎）。</summary>
    internal const string WorkspaceCommandPrefix = "/workspace";

    /// <summary>工作区控制器（测试断言面）。</summary>
    internal WorkspaceController Workspace => _workspace;

    /// <summary>投影工作区右侧分栏视图（渲染前调用 — 专注模式隐藏/transcript 模态隐藏/开关关闭隐藏）。</summary>
    internal void SyncWorkspaceView()
    {
        if (_transcript.IsActive
            || !_hostState.TuiWorkspace
            || (_hostState.FocusMode && _hostState.TuiFocusHidePanels))
        {
            _collab.View.Workspace = null;
            return;
        }

        var (paneWidth, contentRows) = WorkspaceMetrics();
        _collab.View.Workspace = _workspace.BuildView(paneWidth, contentRows);
    }

    /// <summary>工作区分栏当前使用的面板宽与可见内容行数（与 WorkspaceRenderer 同一公式）。</summary>
    private (int PaneWidth, int ContentRows) WorkspaceMetrics()
    {
        var (cols, rows) = _sizeSource.Current;
        var screenRows = _renderState.Inline ? Math.Max(8, rows - 1) : rows;
        return (WorkspaceRenderer.PaneWidthFor(cols), WorkspaceRenderer.ContentRowsFor(screenRows));
    }

    /// <summary>Ctrl+X w — 展开/收起工作区。</summary>
    internal void ToggleWorkspace()
    {
        if (!_hostState.TuiWorkspace)
        {
            return;
        }

        if (_workspace.Tabs.Count == 0)
        {
            _hostState.Notifications.Enqueue("工作区暂无内容 — 用 /workspace <路径> 打开文档/代码/图片，或 /workspace subagent 查看子代理转录");
            return;
        }

        if (_workspace.Toggle())
        {
            _hostState.Notifications.Enqueue(_workspace.IsOpen ? "工作区已展开" : "工作区已收起");
        }
        SyncWorkspaceView();
    }

    /// <summary>Ctrl+X n / p — 切换工作区标签页。</summary>
    internal void SwitchWorkspaceTab(bool next)
    {
        if (!_hostState.TuiWorkspace || !_workspace.IsOpen)
        {
            return;
        }

        var changed = next ? _workspace.NextTab() : _workspace.PrevTab();
        if (changed && _workspace.ActiveTab is { } tab)
        {
            _hostState.Notifications.Enqueue($"工作区：{tab.Title}");
        }
        SyncWorkspaceView();
    }

    /// <summary>Ctrl+X j / k — 滚动工作区内容。</summary>
    internal void ScrollWorkspace(int delta)
    {
        if (!_hostState.TuiWorkspace || !_workspace.IsOpen)
        {
            return;
        }

        var (paneWidth, contentRows) = WorkspaceMetrics();
        _workspace.ScrollBy(delta, contentRows, paneWidth);
        SyncWorkspaceView();
    }

    /// <summary>展开或收起工作区后的状态同步（命令路径使用）。</summary>
    private void RefreshWorkspaceView() => SyncWorkspaceView();

    /// <summary>/workspace 命令处理（本地拦截 — 不进入引擎）。</summary>
    /// <param name="text">完整命令行文本。</param>
    internal void HandleWorkspaceCommand(string text)
    {
        if (!_hostState.TuiWorkspace)
        {
            AddMessage(new ToolResultItem("工作区功能未开启（JCC_TUI_WORKSPACE=0）"));
            return;
        }

        var argument = text.Length > WorkspaceCommandPrefix.Length
            ? text[(WorkspaceCommandPrefix.Length + 1)..].Trim()
            : string.Empty;

        if (argument.Length == 0)
        {
            if (_workspace.Tabs.Count == 0)
            {
                AddMessage(new AssistantMessageItem(
                    "/workspace 用法：/workspace <文件路径> 打开文档/代码/图片预览 · /workspace subagent 查看子代理转录 · "
                    + "/workspace next|prev|1-8 切换标签 · /workspace close 关闭当前页 · /workspace toggle 展开/收起 · "
                    + "/workspace top|bottom 滚动"));
                return;
            }

            if (_workspace.IsOpen)
            {
                _workspace.Collapse();
                AddMessage(new ToolResultItem("工作区已收起（/workspace 或 ctrl+x w 重新展开）"));
            }
            else
            {
                _workspace.Toggle();
                AddMessage(new ToolResultItem("工作区已展开"));
            }
            RefreshWorkspaceView();
            return;
        }

        var lower = argument.ToLowerInvariant();
        switch (lower)
        {
            case "subagent":
                if (!_hostState.TuiWorkspaceSubagent)
                {
                    AddMessage(new ToolResultItem("工作区子代理转录未开启（JCC_TUI_WORKSPACE_SUBAGENT=0）"));
                    return;
                }
                _workspace.OpenSubagent(CollectSubagentTranscriptLines());
                AddMessage(new ToolResultItem("已在工作区打开子代理转录（并排视图）"));
                RefreshWorkspaceView();
                return;
            case "toggle":
                ToggleWorkspace();
                AddMessage(new ToolResultItem(_workspace.IsOpen ? "工作区已展开" : "工作区已收起"));
                RefreshWorkspaceView();
                return;
            case "next":
                SwitchWorkspaceTab(next: true);
                return;
            case "prev":
                SwitchWorkspaceTab(next: false);
                return;
            case "close":
                if (_workspace.CloseActive())
                {
                    AddMessage(new ToolResultItem(_workspace.IsOpen ? "已关闭当前工作区标签页" : "已关闭最后一个标签页 — 工作区收起"));
                }
                else
                {
                    AddMessage(new ToolResultItem("工作区没有可关闭的标签页"));
                }
                RefreshWorkspaceView();
                return;
            case "top":
                _workspace.ScrollToTop();
                RefreshWorkspaceView();
                return;
            case "bottom": {
                var (paneWidth, contentRows) = WorkspaceMetrics();
                _workspace.ScrollToBottom(contentRows, paneWidth);
                RefreshWorkspaceView();
                return;
            }
            case "up":
                ScrollWorkspace(-1);
                return;
            case "down":
                ScrollWorkspace(1);
                return;
        }

        if (int.TryParse(argument, out var tabIndex) && _workspace.SelectTab(tabIndex))
        {
            AddMessage(new ToolResultItem($"已切换到工作区标签页 {tabIndex}：{_workspace.ActiveTab?.Title}"));
            RefreshWorkspaceView();
            return;
        }

        if (!_hostState.TuiWorkspacePreview)
        {
            AddMessage(new ToolResultItem("工作区文件预览未开启（JCC_TUI_WORKSPACE_PREVIEW=0）"));
            return;
        }

        if (string.IsNullOrEmpty(argument))
        {
            AddMessage(new ToolResultItem("请提供文件路径：/workspace <路径>"));
            return;
        }

        _workspace.OpenFile(argument, _callbacks.WorkspaceFileLoader);
        if (_workspace.ActiveTab is { } tab)
        {
            AddMessage(new ToolResultItem(tab.Message is { Length: > 0 } message
                ? $"工作区打开失败：{message}"
                : $"已在工作区打开 {tab.Title}（{WorkspaceKindLabel(tab.Kind)}）"));
        }
        RefreshWorkspaceView();
    }

    private static string WorkspaceKindLabel(WorkspaceTabKind kind) => kind switch
    {
        WorkspaceTabKind.Code => "代码",
        WorkspaceTabKind.Image => "图片",
        WorkspaceTabKind.Subagent => "子代理转录",
        _ => "文档",
    };

    /// <summary>汇总子代理完整转录行（按消息顺序 — 组头 + 逐代理状态 + 全量活动日志）。</summary>
    private List<string> CollectSubagentTranscriptLines()
    {
        var lines = new List<string>();
        foreach (var group in _collab.View.Messages.Items.OfType<SubagentGroupItem>())
        {
            var coordinator = group.Coordinator;
            lines.Add($"── {coordinator.HeaderText} ──");
            foreach (var agent in coordinator.Agents)
            {
                var status = agent.IsDone ? (agent.IsError ? "错误" : "完成") : "运行中";
                lines.Add($"{agent.AgentType}（{agent.Description}）· {status} · {agent.ToolUseCount} tool uses · {agent.TokenCount} tokens");
                var activities = agent.AllActivities is { Count: > 0 } all ? all : agent.RecentActivities;
                if (activities.Count == 0)
                {
                    lines.Add("  · Initializing…");
                }
                else
                {
                    foreach (var activity in activities)
                    {
                        lines.Add($"  · {activity.ToolName}: {activity.Summary}");
                    }
                }
                if (agent.HiddenActivityCount > 0 && agent.AllActivities is { Count: > 0 })
                {
                    lines.Add($"  · (展开态仅显示最近 {SubagentGroupCoordinator.MaxRecentActivities} 条；此处为完整转录)");
                }
                lines.Add(string.Empty);
            }
        }

        return lines;
    }

    /// <summary>切换 transcript 选择模式（Ctrl+X [）— 未开启总开关时无操作。</summary>
    internal void ToggleTranscriptSelectMode()
    {
        if (!_hostState.TuiTranscriptSelect)
        {
            return;
        }
        _interactionCtrl.ToggleTranscriptSelectMode();
    }

    /// <summary>transcript 选择模式状态（测试断言面）。</summary>
    internal TranscriptSelection TranscriptSelection => _transcript.Selection;
}
