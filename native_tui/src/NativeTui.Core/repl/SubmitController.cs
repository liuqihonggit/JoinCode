namespace NativeTui.Core.Repl;

/// <summary>提交控制器 — 从 ReplShell 提取的独立顶层类（提取类）。</summary>
internal sealed class SubmitController(ReplShell host) {
    public void Submit()
    {
        var text = host._inputState.Input.Text;
        if (text.Length == 0)
        {
            return;
        }

        // TASK074 D1 — Bash 模式提交加回 ! 前缀（对齐基准 REPL.tsx:3350 prependModeCharacterToInput）+ 切回 Prompt
        if (host._hostState.InputMode == InputMode.Bash)
        {
            text = "!" + text;
            host.SetInputMode(InputMode.Prompt);
        }

        var expanded = host._inputState.Input.ExpandedText;
        // DSG045 — 粘贴登记快照随折叠文本入史（历史翻回恢复登记 → 再提交展开回原文）
        var pastedSnapshot = host._inputState.Input.PastedSnapshot;
        host._inputState.Input.Clear();
        // TASK106 — 清空后必须重算补全：Enter 接受建议的路径是「先 UpdateSuggestions 生成面板 → 再 Submit」，
        // 输入虽已清，补全状态仍停在上一条命令（面板残留 = 输入框看着没清空）；下一次 Enter 会再走
        // 「接受建议并执行」分支，把同一条命令重复提交（真机 /login 连按两次出现两条 Hub 提示）。
        host.UpdateSuggestions();
        // TASK064 P3 — 捕获并清空暂存单槽（提交即消费：主流程结束后统一回填，空文本早退不消费）
        var stashed = host._uiState.StashedInput;
        host._uiState.StashedInput = string.Empty;
        SubmitCore(text, expanded, pastedSnapshot);
        host.RestoreStashedInput(stashed);
    }

    /// <summary>键位快捷方式 — 等价于用户键入该斜杠命令并回车：走 <see cref="SubmitCore"/> 全链
    ///（登录门、忙时排队、命令选择器拦截照常生效），不绕过任何闸门。</summary>
    public void SubmitShortcut(string command) => SubmitCore(command, command);

    public void SubmitCore(string text, string expanded, IReadOnlyDictionary<int, string>? pastedContents = null, bool skipIdleCheck = false, IReadOnlyList<ImageAttachment>? frozenAttachments = null)
    {
        // 新提交：清失败标记（宿主态 + 视图镜像双写 — 失败占位提示随新提交恢复默认；
        // 与 ReplBridgeDriver 的置位/清零通道对应，见 Composer.FailureHint 接线说明）
        host._hostState.TurnFailed = false;
        host._collab.View.TurnFailed = false;
        if (!skipIdleCheck && host.ShouldPromptIdleReturn(text)) { host.BeginIdleReturn(text, expanded); return; }
        var attachments = frozenAttachments ?? host.TakeSubmittedAttachments(text);
        host._inputState.History.Add(text, pastedContents);
        host._inputState.History.Reset();
        if (TryHandleLocalCommand(text, attachments)) return;
        var commandName = text.StartsWith('/') ? text.Split(' ', 2)[0][1..] : string.Empty;
        if (commandName.Length > 0 && host._inputState.Suggester?.IsKnownCommand(commandName) == true) {
            host._collab.CommandUsage.RecordUse(commandName);
        }
        var loginRequested = ReplShell.IsLoginCommand(text);
        var availableWithoutLogin = host._inputState.Suggester?.IsAvailableWithoutLogin(commandName) == true;
        var unknownCommand = commandName.Length > 0 && host._inputState.Suggester is not null && !host._inputState.Suggester.IsKnownCommandOrAlias(commandName);
        if (!host.LoginGateOpen && !loginRequested && !availableWithoutLogin && !unknownCommand) {
            BlockByLoginGate(text, attachments);
            return;
        }
        if (host.IsBusy) {
            // TASK415 — 轮内注入（Kimi Follow-up Steer）：忙时普通文本经引擎邮箱送入当前回合
            //（下一 step 开头生效）；斜杠命令/带附件/引擎拒收一律回落排队，命令不能 steer。
            if (host.FollowUpSteer && attachments.Count == 0 && !IsCommandText(expanded) && host._engine.Steer(expanded)) {
                host.AddMessage(new UserMessageItem(text));
                host._uiState.LastSubmittedText = text;
                host._uiState.LastSubmittedIndex = host._collab.View.Messages.Count - 2;
                return;
            }
            QueueBusySubmit(text, expanded, attachments);
            return;
        }
        host.AddMessage(new UserMessageItem(text));
        host._uiState.LastSubmittedText = text;
        host._uiState.LastSubmittedIndex = host._collab.View.Messages.Count - 2;
        host.AddAttachmentItems(attachments);
        SubmitToEngine(expanded, attachments);
    }

    private bool TryHandleLocalCommand(string text, IReadOnlyList<ImageAttachment> attachments) {
        if (text.StartsWith('!') && text.Length > 1) {
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            host.RunBashDirect(text[1..]);
            return true;
        }
        if (text == ReplShell.ThemeCommandPrefix || text.StartsWith(ReplShell.ThemeCommandPrefix + " ", StringComparison.Ordinal)) {
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            host.HandleThemeCommand(text);
            return true;
        }
        if (text == ReplShell.ExportCommandPrefix || text.StartsWith(ReplShell.ExportCommandPrefix + " ", StringComparison.Ordinal)) {
            var exportText = TranscriptExporter.Export(host._collab.View.Messages.Items);
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            host.HandleExportCommand(text, exportText);
            return true;
        }
        // TASK416 — /find [关键词]（对齐 Kimi Code 2.9 会话内查找）：进详细转录并打开搜索栏
        if (host.FindCommand && (text == ReplShell.FindCommandPrefix || text.StartsWith(ReplShell.FindCommandPrefix + " ", StringComparison.Ordinal))) {
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            host.HandleFindCommand(text);
            return true;
        }
        // TASK416 — /reload-tui（对齐 Kimi Code 2.12）：重读键位/主题与 @ 文件索引
        if (host.ReloadTuiCommand && (text == ReplShell.ReloadTuiCommandPrefix || text.StartsWith(ReplShell.ReloadTuiCommandPrefix + " ", StringComparison.Ordinal))) {
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            if (text.Length > ReplShell.ReloadTuiCommandPrefix.Length) {
                host.AddMessage(new AssistantMessageItem($"{ReplShell.ReloadTuiCommandPrefix} 不接受参数 — 直接运行即可重新加载 TUI 配置"));
            } else {
                host.HandleReloadTuiCommand();
            }
            return true;
        }
        if (text == ReplShell.WorkspaceCommandPrefix || text.StartsWith(ReplShell.WorkspaceCommandPrefix + " ", StringComparison.Ordinal)) {
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            host.HandleWorkspaceCommand(text);
            return true;
        }
        if (!ReplShell.IsLocalExitCommand(text, out var exitReason)) return false;
        host.AddMessage(new UserMessageItem(text));
        host.AddAttachmentItems(attachments);
        host.RequestExit(exitReason);
        return true;
    }

    private void BlockByLoginGate(string text, IReadOnlyList<ImageAttachment> attachments) {
        host.AddMessage(new UserMessageItem(text));
        host.AddAttachmentItems(attachments);
        var blockedAction = text.StartsWith('/') ? "命令未执行" : "消息未发送";
        var loginReason = host._collab.View.Footer.LoginError;
        host.AddMessage(new ToolResultItem(string.IsNullOrWhiteSpace(loginReason)
            ? $"{blockedAction}：未登录 · 运行 /login 配置凭据后重试"
            : $"{blockedAction}：{loginReason.Trim()}"));
    }

    private void QueueBusySubmit(string text, string expanded, IReadOnlyList<ImageAttachment> attachments) {
        if (host._hostState.QueuedInputs.Count >= ReplShell.MaxQueuedInputs) {
            host.AddMessage(new ToolResultItem($"排队已满（{ReplShell.MaxQueuedInputs} 条上限）— 本条丢弃，请等当前回合结束"));
            host._collab.View.QueuedInputs = host._hostState.QueuedInputs.Select(static entry => entry.Display).ToList();
            return;
        }
        host._hostState.QueuedInputs.Add((text, expanded, attachments));
        host._collab.View.QueuedInputs = host._hostState.QueuedInputs.Select(static entry => entry.Display).ToList();
    }

    public void SubmitToEngine(string expanded, IReadOnlyList<ImageAttachment> attachments)
    {        // TASK211 — 前台身份的陈旧自愈：/model /vendor 由 CommandPickerEngine 本地消费，只返回 queryId
        // 而不产生 TurnStarted/TurnCompleted，于是 ForegroundQueryId 永不释放（它只在终态事件里清空）。
        // 真机：切完供应商再提问，界面打出「新查询已提交到后台（…）— 前台仍在跟踪 …」，而回答/报错
        // 全被 BufferIfBackgroundQuery 缓冲进后台 —— 用户眼里就是「发了消息毫无反应」，ctrl+b 也切不回来
        //（转后台要求 IsBusy，本地命令从未置忙）。引擎已空闲 = 无在途回合 = 这个身份必然陈旧。
        if (!host.IsBusy)
        {
            host._background.ForegroundQueryId = null;
        }

        // TASK214 — 斜杠命令不进 LLM：让引擎回来的 TurnStarted 不要挂上 thinking 动画
        //（否则中文界面先闪一行「✻ Doodling… (thinking)」英文随机动词再出命令结果）。
        // 必须在 Submit 之前置位：事件泵可能在 Submit 返回后立刻投递 TurnStarted。
        host._driver.SuppressTurnSpinner = IsCommandText(expanded);

        var queryId = attachments.Count == 0
            ? host._engine.Submit(expanded)
            : host._engine.Submit(ReplShell.StripImagePlaceholders(expanded, attachments),
                attachments.Select(static attachment => new BridgeImageAttachment(
                    attachment.Base64, attachment.MediaType, attachment.Filename)).ToList());

        // ADR 0165 — 提交即获得查询身份；前台空闲时本次提交接管前台订阅
        if (host._background.ForegroundQueryId is null)
        {
            host._background.ForegroundQueryId = queryId;
            return;
        }

        // 前台仍有主（同一拍内连续提交 / 前台尚未收到终态）— 新提交不自弃，注册为后台查询：
        // 事件进缓冲不串台，用户 ctrl+b 可见（静默丢弃输入比多一条后台查询更糟）。
        TrackBackgroundQuery(queryId);
        host.AddMessage(new SystemNoticeItem(
            $"新查询已提交到后台（{queryId}）— 前台仍在跟踪 {host._background.ForegroundQueryId}；ctrl+b 切换。"));
    }

    /// <summary>
    /// 斜杠命令输入判定 — 与引擎侧 <c>SlashCommandInput</c> 同口径：以 / 开头，或 /help 的唯一无斜杠别名 "?"。
    /// NativeTui.Core 不引用斜杠命令模块，故本地保留这份最小判定。
    /// </summary>
    private static bool IsCommandText(string text)
    {
        var trimmed = text.TrimStart();
        return trimmed.StartsWith('/') || trimmed == "?" || trimmed.StartsWith("? ", StringComparison.Ordinal);
    }

    public void TrackBackgroundQuery(QueryId queryId)
    {
        if (host._backgroundQueries.Find(query => query.QueryId == queryId) is null)
        {
            host._backgroundQueries.Add(new BackgroundQuery(queryId));
        }
    }

    public bool BufferIfBackgroundQuery(BridgeEvent bridgeEvent)
    {
        if (bridgeEvent.QueryId is not { } queryId || queryId == host._background.ForegroundQueryId)
        {
            return false;
        }

        var background = host._backgroundQueries.Find(query => query.QueryId == queryId);
        if (background is null)
        {
            return false;
        }

        background.Pending.Add(bridgeEvent);
        if (bridgeEvent is BridgeEvent.TurnCompleted or BridgeEvent.TurnInterrupted)
        {
            background.Completed = true;
            host.AddMessage(new SystemNoticeItem(
                $"后台查询 {queryId} 已结束 — ctrl+b 切回查看（{background.Pending.Count} 条事件待显示）。"));
        }

        return true;
    }

    public void ToggleQueryBackground()
    {
        if (host.TryBackgroundForegroundQuery())
        {
            return;
        }

        host.FocusMostRecentBackgroundQuery();
    }
}
