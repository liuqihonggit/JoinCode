namespace NativeTui.Core.Repl;

/// <summary>ReplShell — 交互（transcript/帮助/搜索/光标/建议）（partial；行为已迁入 InteractionController）。</summary>
public sealed partial class ReplShell
{
    private readonly InteractionController _interactionCtrl;
    internal TranscriptSnapshot BuildTranscriptSnapshot() => _interactionCtrl.BuildTranscriptSnapshot();
    private static bool IsBashHistoryEntry(string text) => InteractionController.IsBashHistoryEntry(text);
    private void HandleTranscriptKey(KeyPress key) => _interactionCtrl.HandleTranscriptKey(key);
    private void ToggleTranscript() => _interactionCtrl.ToggleTranscript();
    private bool IsHelpTrigger(KeyPress key) => _interactionCtrl.IsHelpTrigger(key);
    private void OpenHelpPanel() => _interactionCtrl.OpenHelpPanel();
    private bool IsStopTaskTrigger(KeyPress key) => _interactionCtrl.IsStopTaskTrigger(key);
    private void StopRunningBackgroundTask() => _interactionCtrl.StopRunningBackgroundTask();
    private void HandleBackgroundTaskSelectionKey(KeyPress key) => _interactionCtrl.HandleBackgroundTaskSelectionKey(key);
    private void BeginBackgroundTaskSelection() => _interactionCtrl.BeginBackgroundTaskSelection();
    private void ShowSelectedBackgroundTask() => _interactionCtrl.ShowSelectedBackgroundTask();
    private void HandleBackgroundTaskDetailKey(KeyPress key) => _interactionCtrl.HandleBackgroundTaskDetailKey(key);
    private void HandleHelpKey(KeyPress key) => _interactionCtrl.HandleHelpKey(key);
    private void SyncTranscriptView() => _interactionCtrl.SyncTranscriptView();
    private void BeginOrCycleSearch() => _interactionCtrl.BeginOrCycleSearch();
    private void HandleSearchKey(KeyPress key) => _interactionCtrl.HandleSearchKey(key);
    private void HandleCursorNavKey(KeyPress key) => _interactionCtrl.HandleCursorNavKey(key);
    private void CopyToClipboard(string? text, string feedback) => _interactionCtrl.CopyToClipboard(text, feedback);
    private void BeginCursorNavigation() => _interactionCtrl.BeginCursorNavigation();
    private bool HandleSuggestionKey(KeyPress key) => _interactionCtrl.HandleSuggestionKey(key);
    private void NavigateHistory(int direction) => _interactionCtrl.NavigateHistory(direction);
    private void FillInput(string text, bool cursorToStart) => _interactionCtrl.FillInput(text, cursorToStart);
    private void UpdateSuggestions() => _interactionCtrl.UpdateSuggestions();
    private void UpdateAtSuggestions() => _interactionCtrl.UpdateAtSuggestions();
    private void UpdateShellSuggestions() => _interactionCtrl.UpdateShellSuggestions();
    private sealed class InteractionController(ReplShell host)
    {
    /// <summary>transcript 模态按键（S6 收敛 — S5 TranscriptController 唯一引擎）：
    /// 分派契约 `IsActive ? (TryHandleKey || toggle) : toggle` — Controller 未消费
    ///（less 键位/搜索/退出之外）且命中 app:toggleTranscript 绑定时切换退出（默认 ctrl+o —
    /// B4 表驱动与外层进入键同源；搜索栏打开时该键故意穿透供此路径退出）；
    /// ctrl+c 穿透回宿主继续分派（TranscriptController 注释契约 — 复制/全局路径）；
    /// 其余未消费键吞掉（模态 — 字符不进输入框）。
    /// 每键后同步视图投影（滚动/搜索/进出态立即反映 — 渲染帧兜底刷新）。</summary>
    public void HandleTranscriptKey(KeyPress key)
    {
        // TASK066 C3 — 捕获翻转前激活态：q/Esc 在 Controller 内部退出（ExitTranscript）不经过
        // ToggleTranscript，消费后统一经 SyncAlternateScreen 对称收口备用屏
        var wasActive = host._transcript.IsActive;
        if (host._transcript.TryHandleKey(key))
        {
            SyncAlternateScreen(wasActive);
            DumpTranscriptToScrollbackIfPending();
            SyncTranscriptView();
            return;
        }

        // TASK066 B4 — transcript 退出切换键走表（app:toggleTranscript 默认 ctrl+o — 用户表
        // 改绑后进出键一致；Transcript 桶键级回退 Global，less 键位等模态内部键保持硬编码）
        if (host._keybindings.MatchAction(KeybindingContext.Transcript, key) == KeybindingAction.AppToggleTranscript)
        {
            ToggleTranscript();
            return;
        }

        if (key.Ctrl && key is { Kind: KeyKind.Char, Input: "c" })
        {
            // TranscriptController 契约兑现 — ctrl+c 不吞键，穿透回宿主全局分派（TASK059 复制路径）
            host.HandleCtrlKey(key);
        }

        // 其余未消费键吞掉（模态 — 修饰组合穿透回宿主仅 toggle 绑定/ctrl+c 语义）
    }

    /// <summary>切换 transcript 模态 + 视图投影同步 — 进入整屏独占模态时清除建议态
    /// （防激活期建议劫持 Up/Tab/Enter/Esc — 独占不变量：transcript 激活时建议不可达）；
    /// TASK066 C3 — 翻转后备用屏对称收口（进入 Enter 升级真备用屏独占 / 退出 Exit 恢复主屏）。</summary>
    public void ToggleTranscript()
    {
        var wasActive = host._transcript.IsActive;
        host._transcript.Toggle();
        if (host._transcript.IsActive)
        {
            host._inputState.Suggester?.Dismiss();
            host._atState.Items = null;
        }

        SyncAlternateScreen(wasActive);
        SyncTranscriptView();

    }

    /// <summary>备用屏与 transcript 激活态同步（TASK066 C3 统一收口点）— 翻转时对称
    /// Enter（进入真备用屏）/ Exit（恢复主屏）；无翻转或 controller 为 null 时零输出。
    /// 调用方：ToggleTranscript（ctrl+o 路径）+ HandleTranscriptKey（q/Esc Controller
    /// 内部退出路径 — 翻转前激活态由调用方捕获传入）。</summary>
    /// <param name="wasActive">翻转前 transcript 激活态（与当前态比对判定进出方向）。</param>
    public void SyncAlternateScreen(bool wasActive)
    {
        if (host._hostState.AlternateScreen is null || wasActive == host._transcript.IsActive)
        {
            return;
        }

        if (host._transcript.IsActive)
        {
            host._hostState.AlternateScreen.Enter();
        }
        else
        {
            host._hostState.AlternateScreen.Exit();
            // TASK077 — 备用屏退出禁用了所有鼠标模式，主屏需重新启用（否则点击/hover 失效）
            // 开关 JCC_NO_MOUSE_TRACKING — 设置时跳过（用户选择原生选区）
            if (TuiDisplayFlags.MouseTrackingEnabled)
            {
                host._output.Write(
                    DecPrivateMode.Enable(DecPrivateModeKind.MouseClickTracking)
                    + DecPrivateMode.Enable(DecPrivateModeKind.MouseEventTracking)
                    + DecPrivateMode.Enable(DecPrivateModeKind.MouseAnyEventTracking)
                    + DecPrivateMode.Enable(DecPrivateModeKind.MouseSgrEncoding));
            }
            // TASK077 — DEC 1049 不保存 scrollback，退出后清屏 + 首帧重绘恢复主屏内容。
            // 启动诊断行已作为 StartupLineItem 纫入 TUI 渲染，无需重输出到 scrollback。
            if (host._hostState.StartupLines.Count > 0)
            {
                host._output.Write(Sgr.Reset + Csi.EraseScreen() + Csi.EraseSavedLines() + Csi.CursorPosition(1, 1));

                host._renderState.FrontValid = false;
                host._screenBuffers.PrevOverride = null;
                host._renderState.Cursor = new CursorPos(Col: 0, Row: 0);
            }

            // TASK077/TASK145 — 清除 hover 拘留（退出备用屏时光标不在主屏注入项上）
            foreach (var item in host._collab.View.Messages.Items.OfType<PromptContextItem>())
            {
                item.IsHovered = false;
            }
        }
    }

    /// <summary>transcript dump-to-scrollback（TASK073 — 基准 REPL.tsx:4332-4338 [ Diagnostic escape hatch）：
    /// [ 键退出 transcript 时把全文写到主屏 scrollback（已退出备用屏 — SyncAlternateScreen 已调），
    /// 让终端原生 cmd-F/tmux 搜索能找到 transcript 内容。无待 dump 时零操作。</summary>
    public void DumpTranscriptToScrollbackIfPending()
    {
        var dumpText = host._transcript.TakePendingDump();
        if (dumpText is null)
        {
            return;
        }

        host._output.Write(dumpText);
    }

    /// <summary>'?' 触发判定 — 空闲态（非忙 + 空输入 + 无修饰）的裸 '?'（有输入时 '?' 走正常字符插入；
    /// 光标态/建议态/搜索态在分派链更早拦截不可达此处）。</summary>
    public bool IsHelpTrigger(KeyPress key) =>
        key is { Kind: KeyKind.Char, Input: "?", Ctrl: false, Meta: false, Shift: false }
        && host._inputState.Input.Text.Length == 0;

    /// <summary>打开帮助面板（View 投影同步 — 渲染帧兜底刷新）。</summary>
    public void OpenHelpPanel()
    {
        host._hostState.HelpOpen = true;
        host._collab.View.HelpOpen = true;
    }

    /// <summary>x 停止触发判定（M8-8 后续 — 对齐 IsHelpTrigger '?' 形态）— 空闲态（非忙 + 空输入 +
    /// 无修饰）的裸 'x' 且面板有运行中条目且停止委托已注入（三门槛任一不满足 x 走正常字符插入 —
    /// 打字优先，斜杠补全激活态在分派链更早拦截不可达此处）。</summary>
    public bool IsStopTaskTrigger(KeyPress key) =>
        key is { Kind: KeyKind.Char, Input: "x", Ctrl: false, Meta: false, Shift: false }
        && host._inputState.Input.Text.Length == 0
        && !host.IsBusy
        && host._background.OnStopTask is not null
        && host._collab.View.BackgroundTasks.HasRunning;

    /// <summary>停止后台任务（M8-8 后续 — 基准 BackgroundTasksDialog.tsx:268-289 x 停止）：
    /// 目标 = 选中条目（仅 running 可选）回退首个 running 条目（首版无选中导航键位 — 选中态
    /// API 已备，导航键位与历史导航冲突留后续）；经注入委托 fire-and-forget 转发引擎泵
    /// （cancelled 终态 upsert 由泵推回面板）+ 通知队列反馈。</summary>
    public void StopRunningBackgroundTask()
    {
        var target = host._collab.View.BackgroundTasks.SelectedEntry ?? FirstRunningTask();
        if (target is not { } entry)
        {
            return;
        }

        host._background.OnStopTask?.Invoke(entry.Kind, entry.TaskId);
        host._hostState.Notifications.Enqueue($"已请求停止后台任务（{entry.Kind}）");
    }

    /// <summary>首个运行中条目（无选中回退目标 — 插入序首个 running；IsStopTaskTrigger 已保证
    /// HasRunning，此处必命中，null 仅为防御兜底）。</summary>
    private (string Kind, string TaskId)? FirstRunningTask()
    {
        foreach (var task in host._collab.View.BackgroundTasks.Tasks)
        {
            if (task.State == BackgroundTaskPanel.RunningState)
            {
                return (task.Kind, task.TaskId);
            }
        }

        return null;
    }

    /// <summary>
    /// 后台任务面板选中导航模态按键（M8-8 登记遗留 — 基准 BackgroundTasksDialog.tsx 导航态 +
    /// useBackgroundTaskNavigation.ts:181-189，对齐 HandleCursorNavKey 轻量模态形态）：
    /// ↑/↓/k/j 相邻 running 条目移动（MoveSelection 跳终态 + 窗口跟随）、Enter 查看选中任务
    /// （详情对话框挂载 — ShowSelectedBackgroundTask，M8-8 登记遗留收口升级）、x 停止选中（复用
    /// StopRunningBackgroundTask — SelectedEntry 终态守卫回退首个 running；选中态为用户
    /// 主动保持的模态，忙时不强制退出，后台任务与前台回合独立可停）、Esc 退出选中态
    /// （ClearSelection 归 -1 + 窗口归 0）、left 退出选中态（D 批次遗留 left 退出键 — 基准
    /// BackgroundTasksDialog left 关闭语义；对话框态的 left 由 HandleBackgroundTaskDetailKey
    /// 消费关闭对话框，两态互斥不冲突）；其余按键全部吞掉（模态 — 字符不进输入缓冲）。
    /// </summary>
    public void HandleBackgroundTaskSelectionKey(KeyPress key)
    {
        if (key.Kind == KeyKind.Escape)
        {
            host._collab.View.BackgroundTasks.ClearSelection();
            return;
        }

        if (key.Kind == KeyKind.Return)
        {
            ShowSelectedBackgroundTask();
            return;
        }

        switch (key.Kind)
        {
            case KeyKind.UpArrow:
                host._collab.View.BackgroundTasks.MoveSelection(-1);
                return;
            case KeyKind.DownArrow:
                host._collab.View.BackgroundTasks.MoveSelection(1);
                return;
            case KeyKind.LeftArrow:
                // D 批次遗留 left 退出键（基准 BackgroundTasksDialog left 关闭）— 退出选中态回常态
                host._collab.View.BackgroundTasks.ClearSelection();
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "k":
                host._collab.View.BackgroundTasks.MoveSelection(-1);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "j":
                host._collab.View.BackgroundTasks.MoveSelection(1);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "x":
                StopRunningBackgroundTask();
                return;
            default:
                // 模态：其余键吞掉（不进输入缓冲 — 选中态激活期间打字暂停）
                return;
        }
    }

    /// <summary>进入后台任务面板选中态（Shift+Down — MoveSelection(+1) 无选中取首个 running 条目；
    /// 键位门槛已由分派链进入点保证 HasRunning，此处必命中）。</summary>
    public void BeginBackgroundTaskSelection() => host._collab.View.BackgroundTasks.MoveSelection(1);

    /// <summary>Enter 查看选中任务详情（M8-8 登记遗留收口 — 升级为详情对话框挂载滚动区：
    /// BackgroundTaskDetailDialog 快照构造（Entry + 墙钟），对齐 ModelPicker 挂载模式
    /// AddMessage + 关闭时 RemoveDialogItem 移除；查看后保持选中态（对话框关闭回选中态
    /// 可继续导航 — 对话框激活期间按键路由见 HandleBackgroundTaskDetailKey；挂载不可重入 —
    /// 分派链对话框分支拦截 Enter）。无选中/索引越界防御 no-op。</summary>
    public void ShowSelectedBackgroundTask()
    {
        var tasks = host._collab.View.BackgroundTasks.Tasks;
        if (host._collab.View.BackgroundTasks.SelectedIndex is >= 0 and var index && index < tasks.Count)
        {
            host._dialogs.BackgroundTaskDetailOpen = true;
            host.AddMessage(new BackgroundTaskDetailDialog(tasks[index], Environment.TickCount64));
        }
    }

    /// <summary>后台任务详情对话框模态按键（对齐 HandleHelpKey 轻量模态形态 — 详情只读无交互，
    /// 数据快照构造无协调器）：Esc / left 关闭对话框（置 false + RemoveDialogItem 移除滚动区项 —
    /// 回选中态继续导航，选中态全程保持激活）；其余按键全部吞掉（模态 — 字符不进输入缓冲）。</summary>
    public void HandleBackgroundTaskDetailKey(KeyPress key)
    {
        if (key.Kind is KeyKind.Escape or KeyKind.LeftArrow)
        {
            host._dialogs.BackgroundTaskDetailOpen = false;
            host.RemoveDialogItem<BackgroundTaskDetailDialog>();
        }
    }

    /// <summary>帮助面板模态按键 — Esc/'?'/Backspace/Enter 关闭（对齐基准 help menu 双关闭键 +
    /// 4.18 空输入关闭键 — PromptInput.tsx:1911 backspace/:1958 enter）；其余键吞掉
    ///（模态 — 不进输入缓冲，面板期间输入暂停）。</summary>
    public void HandleHelpKey(KeyPress key)
    {
        if (key.Kind is KeyKind.Escape or KeyKind.Backspace or KeyKind.Return
            || key is { Kind: KeyKind.Char, Input: "?", Ctrl: false, Meta: false })
        {
            host._hostState.HelpOpen = false;
            host._collab.View.HelpOpen = false;
        }
    }

    /// <summary>transcript 快照拍摄（Controller 提供器注入面）— 消息全文行投影
    /// （TranscriptLines verbose 形态：CoT 全文/工具输出全量）+ 流式正文长度；
    /// 装饰项（banner/spinner/对话框）投影为空跳过。
    /// TASK175 — 投影带行种类，并在消息分组之间插入细分隔线：详情页靠底色+分隔线分区，
    /// 相邻两条工具结果也能看出边界（此前整屏同色，用户"真的分不清"）。</summary>
    public TranscriptSnapshot BuildTranscriptSnapshot()
    {
        var lines = new List<TranscriptLine>();
        var streamingLength = 0;
        foreach (var item in host._collab.View.Messages.Items)
        {
            if (item is StreamingTextItem streaming)
            {
                streamingLength = streaming.Text.Length;
            }

            AppendGroup(lines, TranscriptLines.ProjectLines(item));
        }

        // TASK177 诊断探针 — 只在 JCC_TUI_TRANSCRIPT_TRACE=1 时落盘：把消息项序列（类型 + 投影行数 +
        // 首行摘要）写成 trace，用于定位「详情页内容缺失/顺序颠倒」这类**只能看实际序列**才判得准的缺陷
        // （本轮靠它证明"正文其实在，但被追加到了轮末"）。落盘失败一律吞掉 — 探针不得影响主流程。
        if (Environment.GetEnvironmentVariable("JCC_TUI_TRANSCRIPT_TRACE") == "1")
        {
            try
            {
                var trace = new System.Text.StringBuilder();
                foreach (var item in host._collab.View.Messages.Items)
                {
                    var projected = TranscriptLines.ProjectLines(item).ToList();
                    var head = projected.Count > 0 ? projected[0].Text : string.Empty;
                    trace.AppendLine($"{item.GetType().Name}\t{projected.Count}\t{head[..Math.Min(40, head.Length)]}");
                }

                trace.AppendLine($"TOTAL\tlines={lines.Count}");
                File.WriteAllText(
                    Path.Combine(AppContext.BaseDirectory, "transcript-items.trace"), trace.ToString());
            }
            catch (IOException)
            {
                // 只读安装目录/被占用 → 探针静默停摆（诊断手段不是功能）
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        AppendGroup(lines, ProjectBackgroundQueries());

        // TASK106 — transcript 页绝对定位写入（右缘即裁，无终端软折行）：按当前宽度预折，
        // 否则系统提示词这种整段长文在详情页被切成断句（真机所见）。宽度取尺寸源，夹 20 下限。
        // TASK175 — 折出的子行继承母行种类（与 Controller.Rewrap 同一规则）。
        var width = Math.Max(20, host._sizeSource.Current.Cols);
        var wrapped = new List<TranscriptLine>(lines.Count);
        foreach (var line in lines)
        {
            foreach (var piece in TranscriptLines.Wrap(line.Text, width))
            {
                wrapped.Add(line with { Text = piece });
            }
        }

        // TASK181 — 探针再落一份**最终上屏文本**（折行 + 制表符展开之后）：正文是否重复、
        // 行号与内容之间是否有分隔，这类断言要看真实文本。读文件是可靠的
        //（TASK179 §7 的结论是"往终端写中文不可测"，读侧不受限）。
        if (Environment.GetEnvironmentVariable("JCC_TUI_TRANSCRIPT_TRACE") == "1")
        {
            try
            {
                File.WriteAllText(
                    Path.Combine(AppContext.BaseDirectory, "transcript-lines.txt"),
                    string.Join("\n", wrapped.Select(static line => line.Text)));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return TranscriptSnapshot.FromLines(wrapped, streamingLength);
    }

    /// <summary>追加一组消息行 — 空组（装饰项）不产生任何行。
    /// 不插入分隔/空行：快照行数必须等于"内容行数"（既有不变量 — 逐消息横线会让行数近乎翻倍，
    /// 且把搜索命中行号整体推位），消息边界由 ❯ / ● / ⎿ 前缀与分区底色承担。</summary>
    public static void AppendGroup(List<TranscriptLine> lines, IEnumerable<TranscriptLine> group) =>
        lines.AddRange(group);

    /// <summary>后台查询内容补入 transcript（ADR 0165 阶段 1b）— 没被切回的后台查询，事件只躺在
    /// <see cref="BackgroundQuery.Pending"/> 里，ctrl+o 看不到就等于永久丢失。这里用**离屏 driver**
    /// 重放该桶事件再交给 <see cref="TranscriptLines.Project"/> 投影 —— 复用唯一渲染实现，
    /// 不在 transcript 侧另写一套文本投影；已切回的桶 Pending 已清空，天然不重复。</summary>
    /// <returns>追加在正文之后的分节行（无后台内容时为空）。</returns>
    public List<TranscriptLine> ProjectBackgroundQueries()
    {
        var lines = new List<TranscriptLine>();
        foreach (var background in host._backgroundQueries)
        {
            if (background.Pending.Count == 0)
            {
                continue;
            }

            lines.Add(TranscriptLine.Plain(string.Empty));
            lines.Add(new TranscriptLine(
                $"── 后台查询 {background.QueryId}（"
                + $"{(background.Completed ? "已完成" : "运行中")}，{background.Pending.Count} 条事件）──",
                TranscriptLineKind.Meta));

            var offscreen = new ReplView();
            var spinner = new SpinnerItem();
            var banner = new BannerItem(string.Empty, string.Empty, string.Empty, string.Empty);
            offscreen.Messages.Add(banner);
            offscreen.Messages.Add(spinner);
            var driver = new ReplBridgeDriver(offscreen, spinner, banner);
            foreach (var bridgeEvent in background.Pending)
            {
                driver.Apply(bridgeEvent);
            }

            foreach (var item in offscreen.Messages.Items)
            {
                lines.AddRange(TranscriptLines.ProjectLines(item));
            }
        }

        return lines;
    }

    /// <summary>transcript 视图投影（渲染前 — RenderAndFlush 每帧调用）：
    /// 视口行数接终端高度（扣除 footer 1 行）+ 行窗口/footer 数据从 Controller 投影到
    /// ReplView.Transcript（非 null 即整屏模态渲染）；未激活置 null 恢复主屏布局。</summary>
    public void SyncTranscriptView()
    {
        if (!host._transcript.IsActive)
        {
            host._collab.View.Transcript = null;
            return;
        }

        var (cols, rows) = host._sizeSource.Current;
        host._transcript.ViewportHeight = Math.Max(1, rows - TranscriptRenderer.FooterRows);
        // TASK106 — 宽度变化重折冻结行（进入时已按当时宽度折过；窗口再变窄必须重折，否则长行又被右缘裁）
        if (host._renderState.TranscriptWrapCols != cols)
        {
            host._renderState.TranscriptWrapCols = cols;
            host._transcript.Rewrap(Math.Max(20, cols));
        }

        host._collab.View.Transcript = new TranscriptScreenData(
            host._transcript.Snapshot?.Lines ?? [],
            host._transcript.ScrollOffset,
            host._transcript.ViewportHeight,
            host._transcript.BuildFooter(),
            host._transcript.Snapshot?.Kinds,
            host._transcript.Search.Matches);
    }

    /// <summary>进入或循环搜索（Ctrl+R）— 未激活：以当前输入为查询进入（暂存草稿）；
    /// 已激活由 HandleSearchKey 拦截（本分支不会命中，防御保留）。</summary>
    public void BeginOrCycleSearch()
    {
        if (host._hostState.Search is not null)
        {
            host._hostState.Search.Next();
            return;
        }

        host._uiState.PreSearchDraft = host._inputState.Input.Text;
        host._hostState.Search = HistorySearch.Begin(host._inputState.Input.Text, host._inputState.History.EntryTexts);
    }

    /// <summary>搜索态按键模态（基准 ctrl+r 反向搜索交互）：
    /// Ctrl+R 循环下一个匹配；Enter 接受当前匹配（填入输入并提交，无匹配 no-op）；
    /// Esc 退出恢复草稿；Up/Down 匹配间导航；字符/退格编辑查询（刷新匹配、重置最新）；
    /// 其余键吞掉（模态 — 查询编辑设程序化标记防触发斜杠补全）。</summary>
    public void HandleSearchKey(KeyPress key)
    {
        var search = host._hostState.Search;
        if (search is null)
        {
            return;
        }

        if (key.Ctrl && key is { Kind: KeyKind.Char, Input: "r" })
        {
            search.Next();
            return;
        }

        switch (key.Kind)
        {
            case KeyKind.Return:
                if (search.Current.Length > 0)
                {
                    var accepted = search.Current;
                    host._hostState.Search = null;
                    FillInput(accepted, cursorToStart: false);
                    host.Submit();
                }

                return;
            case KeyKind.Escape:
                // 对齐基准 historySearch:accept（defaultBindings.ts:175）— Esc 接受当前匹配填入
                // 输入框不提交（取消语义改走 ctrl+c）；无匹配回草稿
                var restored = search.Current.Length > 0 ? search.Current : host._uiState.PreSearchDraft;
                host._hostState.Search = null;
                FillInput(restored, cursorToStart: false);
                return;
            case KeyKind.UpArrow:
                search.Previous();
                return;
            case KeyKind.DownArrow:
                search.Next();
                return;
            case KeyKind.Backspace:
                // 8.10 — 空查询退格=取消搜索（基准 useHistorySearch.ts:262-268）
                if (host._inputState.Input.Text.Length == 0)
                {
                    host._hostState.Search = null;
                    return;
                }

                host._inputState.Input.Backspace();
                search.UpdateQuery(host._inputState.Input.Text);
                host._uiState.ProgrammaticFill = true;
                return;
            case KeyKind.Tab:
                // 8.6 — Tab=接受当前匹配填入不提交（基准 defaultBindings.ts:176 tab → historySearch:accept）
                var tabAccepted = search.Current.Length > 0 ? search.Current : host._uiState.PreSearchDraft;
                host._hostState.Search = null;
                FillInput(tabAccepted, cursorToStart: false);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input.Length == 1:
                host._inputState.Input.Insert(key.Input[0]);
                search.UpdateQuery(host._inputState.Input.Text);
                host._uiState.ProgrammaticFill = true;
                return;
            default:
                // 模态：其余键吞掉（Home/End/Delete 等编辑能力后续按需开放）
                return;
        }
    }

    /// <summary>底部操作条渲染项（M8-6 消息操作复制 — 导航态激活挂载于 spinner 之前 / 退出卸载）。</summary>

    /// <summary>
    /// 消息光标导航模态按键（交互层 Step1，对齐基准 MESSAGE_ACTIONS 上下文键绑定）：
    /// ↑/↓/k/j 相邻可导航消息逐条移动、Shift+↑/↓ 跳相邻用户消息、Ctrl+↑/↓ 首末可导航消息、
    /// Enter 切换选中分组展开态（基准展开 grouped_tool_use → verbose 逐代理详细渲染）、
    /// c 复制选中消息全文 / p 复制工具主参数（M8-6 — 复制后不退出导航，基准 copy 键位）、
    /// Esc 两级退出（任一分组展开先全部收起、再退出导航）；
    /// 其余按键全部吞掉（模态 — 基准全屏模式 PromptInput 卸载语义，不进输入缓冲）。
    /// </summary>
    public void HandleCursorNavKey(KeyPress key)
    {
        if (key.Kind == KeyKind.Return)
        {
            ToggleSelectedGroupExpansion();
            return;
        }

        if (key.Kind == KeyKind.Escape)
        {
            EscapeCursorNavigation();
            return;
        }

        var items = host._collab.View.Messages.Items;
        if (key is { Kind: KeyKind.UpArrow, Shift: true, Ctrl: false, Meta: false })
        {
            host._inputState.CursorNav.MoveToUserMessage(items, -1);
            return;
        }

        if (key is { Kind: KeyKind.DownArrow, Shift: true, Ctrl: false, Meta: false })
        {
            host._inputState.CursorNav.MoveToUserMessage(items, 1);
            return;
        }

        if (key is { Kind: KeyKind.UpArrow, Ctrl: true, Shift: false, Meta: false })
        {
            host._inputState.CursorNav.MoveToEdge(items, first: true);
            return;
        }

        if (key is { Kind: KeyKind.DownArrow, Ctrl: true, Shift: false, Meta: false })
        {
            host._inputState.CursorNav.MoveToEdge(items, first: false);
            return;
        }

        switch (key.Kind)
        {
            case KeyKind.UpArrow:
                host._inputState.CursorNav.Move(items, -1);
                return;
            case KeyKind.DownArrow:
                host._inputState.CursorNav.Move(items, 1);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "k":
                host._inputState.CursorNav.Move(items, -1);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "j":
                host._inputState.CursorNav.Move(items, 1);
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "c":
                CopySelectedFullText();
                return;
            case KeyKind.Char when !key.Ctrl && !key.Meta && key.Input is "p":
                CopySelectedPrimaryInput();
                return;
            default:
                // 模态：其余键吞掉（不进输入缓冲 — 基准光标态 PromptInput 卸载）
                return;
        }
    }

    /// <summary>光标态 c — 选中项全文复制（MessageCursor.ExtractFullText → 剪贴板委托 +
    /// 通知队列反馈"已复制全文"）；不可复制类型/未注入剪贴板静默无操作。</summary>
    public void CopySelectedFullText() =>
        CopyToClipboard(host._inputState.CursorNav.ExtractFullText(host._collab.View.Messages.Items), "已复制全文");

    /// <summary>光标态 p — 选中工具调用主参数复制（MessageCursor.ExtractPrimaryInput → 剪贴板委托 +
    /// 通知队列反馈"已复制主参数"）；非工具调用项/映射外工具/未注入剪贴板静默无操作。</summary>
    public void CopySelectedPrimaryInput() =>
        CopyToClipboard(host._inputState.CursorNav.ExtractPrimaryInput(host._collab.View.Messages.Items), "已复制主参数");

    /// <summary>剪贴板写入 + 通知反馈（文本 null = 无可复制面静默；未注入剪贴板委托静默 — 降级无操作）。</summary>
    public void CopyToClipboard(string? text, string feedback)
    {
        if (text is null || host._callbacks.CopyToClipboard is null)
        {
            return;
        }

        host._callbacks.CopyToClipboard(text);
        host._hostState.Notifications.Enqueue(feedback);
    }

    /// <summary>进入消息光标导航（Shift+↑ — 定位最后一条用户消息；无可导航消息 no-op）。</summary>
    public void BeginCursorNavigation() => host._inputState.CursorNav.Begin(host._collab.View.Messages.Items);

    /// <summary>Enter 切换选中分组展开态（选中非分组消息 no-op — 基准仅 grouped_tool_use 可展开）。</summary>
    public void ToggleSelectedGroupExpansion()
    {
        if (host._inputState.CursorNav.SelectedIndex is >= 0 and var index
            && index < host._collab.View.Messages.Count
            && host._collab.View.Messages.Items[index] is SubagentGroupItem group)
        {
            group.Coordinator.IsExpanded = !group.Coordinator.IsExpanded;
        }
    }

    /// <summary>Esc 两级退出 — 任一分组展开先全部收起（导航保持、操作条保持）；
    /// 否则退出光标导航并卸载底部操作条。</summary>
    public void EscapeCursorNavigation()
    {
        var expandedGroups = host._collab.View.Messages.Items
            .OfType<SubagentGroupItem>()
            .Where(static group => group.Coordinator.IsExpanded)
            .ToList();
        if (expandedGroups.Count > 0)
        {
            foreach (var group in expandedGroups)
            {
                group.Coordinator.IsExpanded = false;
            }

            return;
        }

        host._inputState.CursorNav.Exit();
    }

    /// <summary>补全激活时的专属键拦截（基准 Autocomplete 上下文 + S10 @ 文件补全）：
    /// 斜杠下拉激活：Up/Down 循环导航、Tab 接受不执行、Enter 接受并提交、Esc 仅关建议（优先于打断/清输入/退出）；
    /// @ 文件下拉激活（斜杠未激活时 — 互斥）：Up/Down 导航、Tab/Right 接受替换 @token、Esc 仅关 @ 建议；
    /// ghost 激活（下拉互斥为空）：RightArrow（光标在末尾）接受幽灵补全、Esc 仅关 ghost；
    /// 其余键返回 false 走正常编辑路径（编辑后刷新建议）。</summary>
    public bool HandleSuggestionKey(KeyPress key)
    {
        // TASK074 D3 — shell 命令补全激活态（bash mode 下；斜杠/@ 建议互斥为空不可达）
        if (host._shellState.Items is { Count: > 0 } && host._inputState.Suggester is not { IsActive: true } && host._atState.Items is null)
        {
            switch (key.Kind)
            {
                case KeyKind.UpArrow when !key.Shift && !key.Ctrl && !key.Meta:
                    host._shellState.Index = (host._shellState.Index - 1 + host._shellState.Items.Count) % host._shellState.Items.Count;
                    return true;
                case KeyKind.DownArrow when !key.Shift && !key.Ctrl && !key.Meta:
                    host._shellState.Index = (host._shellState.Index + 1) % host._shellState.Items.Count;
                    return true;
                case KeyKind.Tab:
                case KeyKind.RightArrow when host._inputState.Input.CursorCol == host._inputState.Input.Text.Length:
                    AcceptShellSuggestion();
                    return true;
                case KeyKind.Escape:
                    host._shellState.Items = null;
                    host._shellState.Index = 0;
                    return true;
                default:
                    return false;
            }
        }

        // S10 接线 — @ 文件补全激活态（斜杠建议优先 — 其激活时 @ 投影为空不可达）
        if (host._atState.Items is { Count: > 0 } && host._inputState.Suggester is not { IsActive: true })
        {
            switch (key.Kind)
            {
                // 修饰组合不劫持（基准 match.ts:60-79 修饰符精确全等 — shift+up 落 Chat 上下文进光标导航）
                case KeyKind.UpArrow when !key.Shift && !key.Ctrl && !key.Meta:
                    host._atState.Index = (host._atState.Index - 1 + host._atState.Items.Count) % host._atState.Items.Count;
                    return true;
                case KeyKind.DownArrow when !key.Shift && !key.Ctrl && !key.Meta:
                    host._atState.Index = (host._atState.Index + 1) % host._atState.Items.Count;
                    return true;
                case KeyKind.Tab:
                case KeyKind.RightArrow when host._inputState.Input.CursorCol == host._inputState.Input.Text.Length:
                case KeyKind.Return:
                    // 基准 typeahead 语义：接受补全 = 插入选择（Enter 不顺带提交 — 用户继续编辑）
                    AcceptAtSuggestion();
                    return true;
                case KeyKind.Escape:
                    host._atState.SuppressedToken = CurrentAtToken(host._inputState.Input.Text, host._inputState.Input.CursorCol) ?? string.Empty;
                    host._atState.Items = null;
                    return true;
                default:
                    return false;
            }
        }

        if (host._inputState.Suggester is not { } suggester)
        {
            return false;
        }

        if (suggester.IsActive)
        {
            switch (key.Kind)
            {
                // 修饰组合不劫持（基准 match.ts:60-79 修饰符精确全等 — shift+up 落 Chat 上下文进光标导航）
                case KeyKind.UpArrow when !key.Shift && !key.Ctrl && !key.Meta:
                    suggester.Move(-1);
                    return true;
                case KeyKind.DownArrow when !key.Shift && !key.Ctrl && !key.Meta:
                    suggester.Move(1);
                    return true;
                case KeyKind.Tab:
                    AcceptSuggestion(execute: false);
                    return true;
                case KeyKind.Return:
                    AcceptSuggestion(execute: true);
                    return true;
                case KeyKind.Escape:
                    suggester.Dismiss();
                    return true;
                default:
                    return false;
            }
        }

        if (suggester.GhostSuffix.Length > 0)
        {
            if (key.Kind == KeyKind.RightArrow && host._inputState.Input.CursorCol == host._inputState.Input.Text.Length)
            {
                FillInput(host._inputState.Input.Text + suggester.GhostSuffix, cursorToStart: false);
                // 接受后建议状态必须失效（基准：输入变化→updateSuggestions 重算→ghost 清空）—
                // FillInput 的 host._uiState.ProgrammaticFill 会跳过 HandleRawKeyPress 尾部刷新，需显式重算防旧后缀残留
                UpdateSuggestions();
                return true;
            }

            if (key.Kind == KeyKind.Escape)
            {
                suggester.Dismiss();
                return true;
            }
        }

        return false;
    }

    /// <summary>接受选中建议（基准 applyCommandSuggestion）— 命令模式：Tab 补全 "/命令 "（尾随空格进参数态）/
    /// Enter 直接提交 "/命令"；参数模式（IsArgumentMode）：真实值清单时补全 "/命令 参数 " 或提交 "/命令 参数"，
    /// 仅占位提示（HasRealArgumentValues=false，如 "&lt;question&gt;"）时 Tab 不填入、Enter 提交输入原文
    ///（修复：占位符被当参数值填入提交，`/btw &lt;question&gt;` 字面量发给了 AI）。</summary>
    public void AcceptSuggestion(bool execute)
    {
        if (host._inputState.Suggester?.Selected is not { } selected)
        {
            return;
        }

        if (host._inputState.Suggester.IsArgumentMode && !host._inputState.Suggester.HasRealArgumentValues)
        {
            if (execute)
            {
                host.Submit();
            }

            return;
        }

        string completed;
        if (host._inputState.Suggester.IsArgumentMode)
        {
            var spaceIndex = host._inputState.Input.Text.IndexOf(' ');
            if (spaceIndex <= 1)
            {
                return;
            }

            var commandName = host._inputState.Input.Text[1..spaceIndex];
            completed = $"/{commandName} {selected.Name}";
        }
        else
        {
            completed = $"/{selected.Name}";
        }

        FillInput(execute ? completed : completed + " ", cursorToStart: false);
        UpdateSuggestions();
        if (execute)
        {
            host.Submit();
        }
    }

    /// <summary>历史导航（inline 主模式）— 上=翻旧（光标置行首，基准 cursorToStart）、下=翻新（恢复草稿光标置末尾）；
    /// 到底/到顶保持不动（不回绕）；viewport 旧模式保留滚动语义。</summary>
    public void NavigateHistory(int direction)
    {
        if (!host._renderState.Inline)
        {
            host._collab.View.Messages.ScrollBy(direction * 3);
            return;
        }

        HistoryEntry entry;
        if (direction < 0)
        {
            // TASK074 D4 — 按 InputMode 过滤历史（bash mode 只翻 ! 前缀，prompt mode 只翻非 ! 前缀；
            // 对齐基准 useArrowKeyHistory.ts:42-48 entryMode !== modeFilter continue）
            var wantBash = host._hostState.InputMode == InputMode.Bash;
            while (true)
            {
                if (!host._inputState.History.TryUp(out entry, host._inputState.Input.Text))
                {
                    return;
                }

                if (entry.Text.Length == 0 || ReplShell.IsBashHistoryEntry(entry.Text) == wantBash)
                {
                    break;
                }
            }
        }
        else if (!host._inputState.History.TryDown(out entry))
        {
            return;
        }

        // DSG045 — 登记随条目回放：恢复文本 + 历史粘贴登记注入 tracker（提交展开闭环）
        host._uiState.ProgrammaticFill = true;
        host._inputState.Input.ReplaceWithPasted(entry.Text, entry.PastedContents, cursorToStart: direction < 0);
    }

    /// <summary>历史条目是否 bash 命令（! 前缀 — TASK074 D4 mode 过滤判定）。</summary>
    public static bool IsBashHistoryEntry(string text) => text.Length > 0 && text[0] == '!';

    /// <summary>程序化填充输入（历史导航/补全接受）— 设置跳过标记，HandleKey 尾部不刷新建议。</summary>
    public void FillInput(string text, bool cursorToStart)
    {
        host._uiState.ProgrammaticFill = true;
        host._inputState.Input.Replace(text, cursorToStart);
        // TASK066 E3 — 程序化填充刷新 vim 镜像（历史导航/补全接受/排队弹回/编辑器回填 —
        // DrainEngine 跨线程路径不经 HandleRawKeyPress 统一同步点，各自在此刷新）
        host.SyncVimMirror();
    }

    /// <summary>刷新建议（用户编辑路径；建议状态机内部判定触发条件）+ S10 @ 文件补全刷新
    ///（斜杠建议优先互斥 — 其激活时 @ 投影清空）。</summary>
    public void UpdateSuggestions()
    {
        host._inputState.Suggester?.Update(host._inputState.Input.Text);
        UpdateAtSuggestions();
        UpdateShellSuggestions();
    }

    /// <summary>@ 文件补全刷新（S10 接线 — 基准 useTypeahead fileSuggestions 分支）：
    /// 光标处前最近 @token（token 内无空白）且斜杠建议未激活时投影建议清单
    ///（CommandSuggestion 形态：Name=相对路径，喂 SuggestionBox 复用渲染）；
    /// 抑制 token 解除（Esc 关闭后输入变化才重新建议）；token 变化时选中索引重置。</summary>
    public void UpdateAtSuggestions()
    {
        var token = CurrentAtToken(host._inputState.Input.Text, host._inputState.Input.CursorCol);
        if (token is null || token == host._atState.SuppressedToken || host._inputState.Suggester is { IsActive: true } || host._inputState.AtFileSuggester is null)
        {
            host._atState.Items = null;
            host._atState.Index = 0;
            if (token is null || token != host._atState.SuppressedToken)
            {
                host._atState.SuppressedToken = string.Empty;
            }

            return;
        }

        var suggestions = host._inputState.AtFileSuggester.Suggest(token);
        if (suggestions.Count == 0)
        {
            host._atState.Items = null;
            host._atState.Index = 0;
            return;
        }

        host._atState.Items = suggestions
            .Select(static file => new CommandSuggestion(file.RelativePath, string.Empty, [], IsHidden: false))
            .ToList();
        host._atState.Index = 0;
    }

    /// <summary>shell 命令补全刷新（TASK074 D3 — 基准 useTypeahead getShellCompletions 分支）：
    /// bash mode 下按输入前缀过滤 PATH 可执行文件投影建议清单；非 bash mode 或斜杠/@ 建议激活时清空
    ///（互斥优先级：斜杠 > @ 文件 > shell）。</summary>
    public void UpdateShellSuggestions()
    {
        if (host._hostState.InputMode != InputMode.Bash || host._inputState.Suggester is { IsActive: true } || host._atState.Items is { Count: > 0 })
        {
            host._shellState.Items = null;
            host._shellState.Index = 0;
            return;
        }

        var suggestions = host._inputState.ShellCompleter.Complete(host._inputState.Input.Text);
        if (suggestions.Count == 0)
        {
            host._shellState.Items = null;
            host._shellState.Index = 0;
            return;
        }

        host._shellState.Items = suggestions;
        host._shellState.Index = 0;
    }

    /// <summary>提取光标处前最近的 @token（S10 接线）— 从光标向前扫描到文本头或空白（空格/换行），
    /// 遇 '@' 返回其后到光标的片段；无 '@'/跨空白返回 null（裸 @ 空 token 也触发 — 全部文件列举）。</summary>
    public static string? CurrentAtToken(string text, int cursorCol)
    {
        var clamped = Math.Clamp(cursorCol, 0, text.Length);
        for (var i = clamped - 1; i >= 0; i--)
        {
            var ch = text[i];
            if (ch is ' ' or '\n' or '\t' or '\r')
            {
                return null;
            }

            if (ch == '@')
            {
                return text[(i + 1)..clamped];
            }
        }

        return null;
    }

    /// <summary>接受选中的 @ 文件建议（S10 接线）— 光标前 @token 替换为 @+选中相对路径
    ///（ReplaceAt 光标置替换段末尾，中部替换不跳尾）；程序化填充标记防触发建议刷新
    ///（替换后 token 已是完整路径，无继续补全语义）；建议态清空。</summary>
    public void AcceptAtSuggestion()
    {
        if (host._atState.Items is not { Count: > 0 } || CurrentAtToken(host._inputState.Input.Text, host._inputState.Input.CursorCol) is not { } token)
        {
            return;
        }

        var selected = host._atState.Items[Math.Clamp(host._atState.Index, 0, host._atState.Items.Count - 1)].Name;
        var tokenStart = host._inputState.Input.CursorCol - token.Length - 1;
        var replaced = $"{host._inputState.Input.Text[..(tokenStart + 1)]}{selected}{host._inputState.Input.Text[host._inputState.Input.CursorCol..]}";
        host._uiState.ProgrammaticFill = true;
        host._inputState.Input.ReplaceAt(replaced, tokenStart + 1 + selected.Length);
        host._atState.Items = null;
        host._atState.Index = 0;
    }

    /// <summary>接受 shell 命令补全建议（TASK074 D3 — 基准 typeahead applyCommandSuggestion）：
    /// Tab/Right 接受选中建议，替换整个输入为完整命令名 + 尾随空格（进参数态），光标置末尾。</summary>
    public void AcceptShellSuggestion()
    {
        if (host._shellState.Items is not { Count: > 0 })
        {
            return;
        }

        var selected = host._shellState.Items[Math.Clamp(host._shellState.Index, 0, host._shellState.Items.Count - 1)].Name;
        FillInput(selected + " ", cursorToStart: false);
        host._shellState.Items = null;
        host._shellState.Index = 0;
    }
    }
}
