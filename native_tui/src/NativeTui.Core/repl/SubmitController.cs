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

    public void SubmitCore(string text, string expanded, IReadOnlyDictionary<int, string>? pastedContents = null, bool skipIdleCheck = false, IReadOnlyList<ImageAttachment>? frozenAttachments = null)
    {
        // TASK066 板块 D D7 — 空闲返回拦截（基准 REPL.tsx:3321-3342 idle-return 块：空闲超阈值
        /// 的首次提交拦下挂对话框，暂存待发文本 — 拦截即返回：不上历史不调引擎不进命令拦截链；
        /// 附件不冻结 — 拦截期间登记簿保留，确认重发时统一冻结（见下方 TakeSubmittedAttachments））
        if (!skipIdleCheck && host.ShouldPromptIdleReturn(text))
        {
            host.BeginIdleReturn(text, expanded);
            return;
        }

        // E4 接线 — 提交时附件冻结：占位仍被提交文本引用的快照（孤儿过滤）+ 登记簿清空归下回合；
        // 重发/排队泵路径传已冻结快照（TakeSubmittedAttachments 幂等空转 — 登记簿已清）
        var attachments = frozenAttachments ?? host.TakeSubmittedAttachments(text);

        host._inputState.History.Add(text, pastedContents);
        host._inputState.History.Reset();
        // S10 接线 — `!` 前缀 bash 直通（基准 inputModes bash 模式：剥前缀本地执行不进引擎；
        // busy 态不挡 — 直通命令独立于回合状态，30s 超时守卫在执行器侧）
        if (text.StartsWith('!') && text.Length > 1)
        {
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            host.RunBashDirect(text[1..]);
            return;
        }

        // S9 接线 — /theme 拦截：TUI 本地切换渲染主题（不透传引擎 — 引擎侧 /theme 的
        // TerminalHelper.ClearScreen 会破坏 TUI 渲染流；会话级切换即时生效，配置持久化留宿主通道）；
        // 用户命令上屏与引擎路径视觉一致
        if (text == ReplShell.ThemeCommandPrefix || text.StartsWith(ReplShell.ThemeCommandPrefix + " ", StringComparison.Ordinal))
        {
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            host.HandleThemeCommand(text);
            return;
        }

        // S12 接线 — /export 拦截：TUI 本地导出（不透传引擎 — 导出为客户端动作无引擎语义）；
        // 快照先于命令上屏拍摄（命令自身 UserMessageItem 不进导出文本），挂载 ExportDialog 模态确认目标
        if (text == ReplShell.ExportCommandPrefix || text.StartsWith(ReplShell.ExportCommandPrefix + " ", StringComparison.Ordinal))
        {
            var exportText = TranscriptExporter.Export(host._collab.View.Messages.Items);
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            host.HandleExportCommand(text, exportText);
            return;
        }

        // S10 接线 — 斜杠命令使用记账（提交即使用：TUI 无引擎侧执行成败回执通道，
        /// recently-used 分组语义 = 用户常用命令；命令名取首个空格前段）
        var commandName = text.StartsWith('/') ? text.Split(' ', 2)[0][1..] : string.Empty;
        if (commandName.Length > 0 && host._inputState.Suggester?.IsKnownCommand(commandName) == true)
        {
            host._collab.CommandUsage.RecordUse(commandName);
        }

        // TASK106 — /exit /quit 是纯客户端退出命令（基准 commands.ts meetsAvailabilityRequirement：
        // 无 availability 的命令 universal，与登录状态无关；exit.tsx 直接 gracefulShutdown）。
        // 必须在登录门之前拦截：未登录态恰恰是用户最想退出的时刻（footer 就写着"运行 /login"），
        // 若放任其落入登录门，命令被吞 + 打"未登录"消息，形成"退不出去"的死锁。
        // 委托现成 host.RequestExit()（M8-5/TASK065 退出链），不造新机制；精确匹配 + 空格边界防 /exitfoo 误触发。
        if (ReplShell.IsLocalExitCommand(text, out var exitReason))
        {
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            host.RequestExit(exitReason);
            return;
        }

        // TASK106 — /login 是 auth 类命令，宿主 LoginCommand 用 CommandDialogCoordinator 弹密码框完成登录，
        // 成功后 EngineSession.RefreshSessionInfo() 发 LoggedIn=true 才会打开登录门。
        // 若在此处被登录门吞掉，footer 明写"运行 /login"却永远登不了 = 死锁。故放行透传给引擎，
        // 由宿主命令自己处理（宿主侧无 auth 门槛）。精确名 + 空白边界，防 /loginfoo 误放行。
        var loginRequested = ReplShell.IsLoginCommand(text);
        var availableWithoutLogin = host._inputState.Suggester?.IsAvailableWithoutLogin(commandName) == true;
        // TASK214 — 拼错的命令名不归登录门管：未登录态把 /hlep 拦成「命令未执行：未登录」，用户会去查凭据，
        // 而真正原因是拼写（真机 /help mcp 双斜杠也被这条吞掉）。放行给引擎，由它回
        // 「未知命令: /hlep（是否想输入 /help？）」—— 与已登录态同口径，且未知命令不落 LLM。
        // 仍被拦的只有两类：纯聊天文本（无命令名）、已知但需要登录的命令（如 /model）。
        // 命令目录缺席（Suggester 为 null）时保持旧行为拦截，不猜。
        var unknownCommand = commandName.Length > 0
            && host._inputState.Suggester is not null
            && !host._inputState.Suggester.IsKnownCommandOrAlias(commandName);

        if (!host.LoginGateOpen && !loginRequested && !availableWithoutLogin && !unknownCommand)
        {
            host.AddMessage(new UserMessageItem(text));
            host.AddAttachmentItems(attachments);
            // 反馈直接复用 footer 的凭据原因（含 /login 或环境变量指引），不再让用户“看下方状态栏”。
            // 斜杠命令被登录门拦住时说「消息未发送」会让人误以为输入的是聊天文本。
            var blockedAction = text.StartsWith('/') ? "命令未执行" : "消息未发送";
            var loginReason = host._collab.View.Footer.LoginError;
            host.AddMessage(new ToolResultItem(string.IsNullOrWhiteSpace(loginReason)
                ? $"{blockedAction}：未登录 · 运行 /login 配置凭据后重试"
                : $"{blockedAction}：{loginReason.Trim()}"));
            // 提交开头已清空输入框、本条已入历史（↑ 可找回）：拦截后绝不能回填输入框，
            // 否则用户接着输入 /login 或下一条命令会被拼成“/model/login”而再次失败（TASK282 真机）。
            return;
        }

        if (host.IsBusy)
        {
            if (host._hostState.QueuedInputs.Count >= ReplShell.MaxQueuedInputs)
            {
                host.AddMessage(new ToolResultItem($"排队已满（{ReplShell.MaxQueuedInputs} 条上限）— 本条丢弃，请等当前回合结束"));
                host._collab.View.QueuedInputs = host._hostState.QueuedInputs.Select(static entry => entry.Display).ToList();
                return;
            }

            // E4 接线 — 附件快照随队列（基准 enqueue 携带 pastedContents handlePromptSubmit.ts:334-343：
            // 排队期间登记簿已清，发送时附件随快照上屏不丢）
            host._hostState.QueuedInputs.Add((text, expanded, attachments));
            host._collab.View.QueuedInputs = host._hostState.QueuedInputs.Select(static entry => entry.Display).ToList();
            return;
        }

        // TASK145 — 注入提示词折叠项改由引擎 PromptInjected 事件逐轮创建（ReplBridgeDriver），
        // 此处不再用启动快照占位
        host.AddMessage(new UserMessageItem(text));
        // E4 接线 — 打断恢复锚点在挂附件项之前记录（host._uiState.LastSubmittedIndex 恒指用户消息本体，
        /// 附件项插在其后不偏移锚点 — RestoreInterruptedInput 移除段含后续连续附件项）
        host._uiState.LastSubmittedText = text;
        host._uiState.LastSubmittedIndex = host._collab.View.Messages.Count - 2;
        host.AddAttachmentItems(attachments);
        // E4+G3 — 附件提交通道：非空快照走图片重载（投影 bridge DTO + 占位剥离），
        /// 空快照走原单参（零破坏 — 无附件提交路径不变）
        SubmitToEngine(expanded, attachments);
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

    public void TrackBackgroundQuery(string queryId)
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
