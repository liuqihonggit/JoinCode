namespace NativeTui.Core.Repl;

public sealed partial class ReplShell {
    private sealed partial class InteractionController(ReplShell host)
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
    }
}
