namespace JoinCode.Gui.WebHost;
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件装配层：UI 宿主绑定与窗口同生命周期（ADR 0219）  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）

/// <summary>
/// DSH 宿主服务容器（ADR 0143）：聚合前端宿主协议背后的状态与能力，由 <see cref="DshWebHost"/> 创建、
/// 注入 <see cref="DshRpcDispatcher"/> 与流式基线。M2 起把数据来源逐个换成本项目自有引擎，
/// 前端只认这些宿主能力，不感知实现。
/// </summary>
internal sealed class DshHostServices {
    /// <summary>构造宿主服务</summary>
    /// <param name="fileSystem">文件系统抽象（工作区注册表等持久化）</param>
    /// <param name="workspaceFilePath">工作区注册表路径（默认 <c>~/.jcc/dsh-workspaces.json</c>）</param>
    /// <param name="journalDirectory">宿主事件日志目录（默认 <c>~/.jcc/dsh_journal</c>）</param>
    /// <param name="homeDirectory">目录选择器的起始主目录（默认取用户目录；测试可注入）</param>
    /// <param name="appDataPaths">应用数据路径（api key 落盘位置；默认取进程配置，测试注入隔离路径）</param>
    internal DshHostServices(IFileSystem fileSystem, string? workspaceFilePath = null, string? journalDirectory = null, string? homeDirectory = null, AppDataPaths? appDataPaths = null) {
        var paths = appDataPaths ?? AppDataPaths.Default;
        Paths = paths;
        FileSystem = fileSystem;
        var workspaces = new DshWorkspaceStore(fileSystem, workspaceFilePath);
        var settings = new DshSettingsStore(fileSystem, paths.DshSettingsFilePath);
        var journal = new DshSessionJournal(fileSystem, journalDirectory ?? Path.Combine(paths.JccDirectory, "dsh_journal"));
        var sessions = new DshSessionStore(journal);
        var models = new DshModelCatalogSource();
        var providers = new DshProviderSettingsStore(fileSystem, paths, models);
        var credentials = new DshCredentialStore(
            fileSystem,
            () => models.Current.Groups.Select(group => group.Id).ToArray(),
            appDataPaths) {
            ApplyToEngine = (provider, value, ct) => Engine is { } engine ? engine.SetCredentialAsync(provider, value, ct) : Task.CompletedTask,
        };
        var discovery = new DshModelDiscoveryService(credentials);
        var loginGuide = new DshLoginGuideCatalog(fileSystem, paths, credentials);
        var streams = new DshSessionStreamHub(journal);
        var changes = new DshWorkspaceChangesStore();
        var approvals = new DshApprovalBroker {
            Audit = (sessionId, type, payload) => streams.PublishElementAsync(sessionId, type, payload),
        };
        var questions = new DshUserQuestionBroker();
        var pendingConfirmations = new DshPendingConfirmationBroker();
        var workspaceFiles = new DshWorkspaceFilesService(sessions, fileSystem);
        var attachments = new DshAttachmentStore(fileSystem);
        var goals = new DshGoalStore(fileSystem, Path.Combine(paths.JccDirectory, "dsh_goals.json"));
        sessions.AttachGoalSource(goals.Get);
        var feedback = new DshMessageFeedbackStore(fileSystem);
        var directoryBrowser = new DshDirectoryBrowser(
            fileSystem,
            string.IsNullOrWhiteSpace(homeDirectory) ? null : () => homeDirectory);
        var fileReferences = new DshFileReferenceService(sessions, fileSystem);
        _workspace = new DshWorkspaceServiceGroup {
            Workspaces = workspaces, Settings = settings, Journal = journal, Sessions = sessions,
            Changes = changes, WorkspaceFiles = workspaceFiles, Attachments = attachments, FileReferences = fileReferences,
        };
        _models = new DshModelServiceGroup { Models = models, Providers = providers, Credentials = credentials, Discovery = discovery, LoginGuide = loginGuide };
        _interaction = new DshInteractionServiceGroup {
            Approvals = approvals, Questions = questions, PendingConfirmations = pendingConfirmations, Feedback = feedback, Goals = goals,
        };
        var jobs = new DshJobService(this);
        var terminals = new DshTerminalService(this);
        _execution = new DshExecutionServiceGroup {
            Jobs = jobs, Terminals = terminals, DirectoryBrowser = directoryBrowser, Control = new(),
        };
        _stream = new DshStreamServiceGroup { Streams = streams };
    }

    private readonly DshWorkspaceServiceGroup _workspace;
    private readonly DshModelServiceGroup _models;
    private readonly DshInteractionServiceGroup _interaction;
    private readonly DshExecutionServiceGroup _execution;
    private readonly DshStreamServiceGroup _stream;

    /// <summary>宿主共享文件系统抽象（工作区路径存在性校验等）</summary>
    internal IFileSystem FileSystem { get; }

    /// <summary>应用数据路径（settings.yml / vendors.yml / auth.yml 所在地；测试注入隔离路径）</summary>
    internal AppDataPaths Paths { get; }

    internal DshWorkspaceStore Workspaces => _workspace.Workspaces;
    internal DshSettingsStore Settings => _workspace.Settings;
    internal DshSessionJournal Journal => _workspace.Journal;
    internal DshSessionStore Sessions => _workspace.Sessions;
    internal DshWorkspaceChangesStore Changes => _workspace.Changes;
    internal DshWorkspaceFilesService WorkspaceFiles => _workspace.WorkspaceFiles;
    internal DshAttachmentStore Attachments => _workspace.Attachments;
    internal DshFileReferenceService FileReferences => _workspace.FileReferences;
    internal DshModelCatalogSource Models => _models.Models;
    internal DshProviderSettingsStore Providers => _models.Providers;
    internal DshCredentialStore Credentials => _models.Credentials;
    internal DshModelDiscoveryService Discovery => _models.Discovery;
    internal DshLoginGuideCatalog LoginGuide => _models.LoginGuide;
    internal DshApprovalBroker Approvals => _interaction.Approvals;
    internal DshUserQuestionBroker Questions => _interaction.Questions;
    internal DshPendingConfirmationBroker PendingConfirmations => _interaction.PendingConfirmations;
    internal DshMessageFeedbackStore Feedback => _interaction.Feedback;
    internal DshGoalStore Goals => _interaction.Goals;
    internal DshJobService Jobs => _execution.Jobs;
    internal DshTerminalService Terminals => _execution.Terminals;
    internal DshDirectoryBrowser DirectoryBrowser => _execution.DirectoryBrowser;
    internal DshSessionControlHub Control => _execution.Control;
    internal DshSessionStreamHub Streams => _stream.Streams;

    /// <summary>自有引擎会话门面（组装完成后注入；未就绪时发送消息返回引导错误）</summary>
    internal Hosting.IJccChatSession? Engine { get; private set; }

    /// <summary>会话事件流中枢（session/follow 实时推送）</summary>

    /// <summary>一轮文件改动摘要（workspace/changes 事件 → changes.summary/diff 路由，TASK066 C7）</summary>

    /// <summary>宿主事件日志（事件序号与内容的唯一持久化来源）</summary>

    /// <summary>会话控制流中枢（session/control 的 plan / permissions / goal 投影帧，TASK066 C7）</summary>

    /// <summary>注入已组装的引擎（DshWebUiWindow 完成后台初始化时调用）</summary>
    /// <param name="engine">引擎会话门面</param>
    internal void AttachEngine(Hosting.IJccChatSession engine) {
        Engine = engine;
        Questions.AttachNotificationQueue(engine.NotificationQueue);
        PendingConfirmations.Attach(engine.PendingConfirmationQueue, engine.PendingConfirmationResolver);
        // ADR 0177 需求⑤：睡眠恢复要主动告知用户"AI 已感知" —— 否则用户看到"任务已运行 3 小时"
        // 会以为要超时，而活跃预算其实只走了几分钟。引擎只报事件，措辞与呈现由宿主决定。
        if (!ReferenceEquals(_attachedEngine, engine)) {
            if (_attachedEngine is not null)
                _attachedEngine.SuspendedDetected -= OnSuspendedDetected;
            _attachedEngine = engine;
            engine.SuspendedDetected += OnSuspendedDetected;
        }
    }

    /// <summary>已订阅睡眠事件的引擎（重复 Attach 时先解绑，避免同一事件被广播多次）</summary>
    private Hosting.IJccChatSession? _attachedEngine;

    /// <summary>活跃时钟报告睡眠缺口 → 广播到所有打开的会话（用户可能已经切到别的会话了）</summary>
    /// <param name="gap">被剔除的时间缺口</param>
    private void OnSuspendedDetected(TimeSpan gap) =>
        Interlocked.Exchange(ref _suspendedNotice, PublishSuspendedNoticeAsync(gap));

    /// <summary>最近一次睡眠旁白的发布任务 — 测试用它等广播落盘（时钟回调不能 await，只能后置等）</summary>
    private Task _suspendedNotice = Task.CompletedTask;

    /// <summary>等待最近一次睡眠旁白投递完成（测试接缝；生产路径不读）</summary>
    internal Task SuspendedNoticeTask => Volatile.Read(ref _suspendedNotice);

    /// <summary>最近一次睡眠旁白发布异常 — 排障用（发布是 fire-and-forget，异常不能抛回时钟线程）</summary>
    internal Exception? LastNoticeError { get; private set; }

    /// <summary>发布睡眠旁白 — 失败只记诊断，绝不让时钟回调线程因 UI 通道异常而崩</summary>
    /// <param name="gap">被剔除的时间缺口</param>
    private async Task PublishSuspendedNoticeAsync(TimeSpan gap) {
        LastNoticeError = null;
        try {
            var open = Streams.OpenSessionIds();
            if (open.Length == 0) {
                GuiDiag.Log($"[DSH-WEB] 睡眠恢复（{BackgroundEventTexts.SleepGap(gap)}）但当前没有打开的会话，旁白未投递");
                return;
            }
            await Streams.PublishToOpenSessionsAsync("session/notice", new DshSessionNoticeData {
                Level = "info",
                Source = "runtime-clock",
                Text = BackgroundEventTexts.SuspendedNotice(gap),
                GapSeconds = (int)gap.TotalSeconds,
            }).ConfigureAwait(false);
        } catch (Exception ex) {
            LastNoticeError = ex;
            GuiDiag.Log($"[DSH-WEB] 睡眠旁白发布失败: {ex.Message}");
        }
    }

    /// <summary>待投递的启动更新旁白（启动时前端可能尚未打开任何会话，等首个 session/follow 打开即补发）</summary>
    private string? _pendingUpdateNotice;

    /// <summary>发布更新提示旁白（启动更新检查 / 自动下载完成）— 无打开会话时暂存，首个会话打开时补发。</summary>
    /// <param name="text">提示文本。</param>
    /// <returns>发布任务。</returns>
    internal async Task PublishUpdateNoticeAsync(string text) {
        if (string.IsNullOrWhiteSpace(text)) return;
        try {
            if (Streams.OpenSessionIds().Length == 0) {
                _pendingUpdateNotice = text;
                GuiDiag.Log($"[DSH-WEB] update notice queued (no open session): {text}");
                return;
            }
            await PublishNoticeCoreAsync(text).ConfigureAwait(false);
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-WEB] update notice publish failed: {ex.Message}");
        }
    }

    /// <summary>把暂存的更新旁白补发给当前打开的会话（session/follow 首个流就绪后调用）。</summary>
    /// <returns>补发任务。</returns>
    internal async Task FlushPendingUpdateNoticeAsync() {
        var text = Interlocked.Exchange(ref _pendingUpdateNotice, null);
        if (string.IsNullOrWhiteSpace(text)) return;
        try {
            if (Streams.OpenSessionIds().Length == 0) {
                _pendingUpdateNotice = text;
                return;
            }
            await PublishNoticeCoreAsync(text).ConfigureAwait(false);
        } catch (Exception ex) {
            GuiDiag.Log($"[DSH-WEB] update notice flush failed: {ex.Message}");
        }
    }

    private async Task PublishNoticeCoreAsync(string text) {
        await Streams.PublishToOpenSessionsAsync("session/notice", new DshSessionNoticeData {
            Level = "info",
            Source = "updater",
            Text = text,
        }).ConfigureAwait(false);
        GuiDiag.Log($"[DSH-WEB] update notice published: {text}");
    }

    /// <summary>控制帧序号（会话 → 最后分配值；前端按 seq 单调丢弃过期帧）</summary>
    private readonly ConcurrentDictionary<string, long> _controlSeq = new(StringComparer.Ordinal);

    /// <summary>
    /// 应用权限预设（TASK066 C7）：校验 → 写引擎 → 更新会话投影 → 落设置 → 广播
    /// <c>plan/mode</c> 事件与 <c>session/control</c> 投影帧。设置写入静默（不回环触发
    /// <see cref="DshSettingsStore.PermissionPresetChanged"/>，调用方已在此完成引擎应用）。
    /// </summary>
    /// <param name="preset">引擎 <see cref="PermissionMode"/> 枚举词汇（plan/auto/ask/bypass/unattended）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>成功标记与失败引导文案（成功时文案为空）</returns>
    internal async Task<(bool Ok, string Message)> ApplyPermissionPresetAsync(string preset, CancellationToken cancellationToken) {
        if (PermissionModeExtensions.FromValue(preset) is not { } mode) {
            return (false,
                $"权限预设必须是引擎枚举词汇（plan/auto/ask/bypass/unattended）之一；收到 {preset}。未改动引擎与设置");
        }
        if (Engine is not { } engine) {
            return (false, "引擎仍在组装中，权限预设暂不能应用；请稍后重试（已保存的预设会在引擎就绪后自动生效）");
        }
        await engine.SetPermissionModeAsync(mode, cancellationToken);
        Sessions.SetCurrentPermissionPreset(preset);
        Settings.SetPermissionPreset(preset);
        await Streams.PublishToOpenSessionsAsync("plan/mode", new DshPlanModeData { Active = mode is PermissionMode.Plan });
        foreach (var sessionId in Streams.OpenSessionIds()) {
            await PublishPermissionProjectionAsync(sessionId, preset, cancellationToken);
        }
        return (true, "");
    }

    /// <summary>
    /// 向一个会话推送 <c>plan</c> 与 <c>permissions</c> 两条控制帧（TASK066 C7）。
    /// 序号下限取该会话投影快照的 <c>AsOfSeq</c>：前端只接受 <c>seq &gt; 已有行 seq</c> 的帧，
    /// 否则会把刚算出的投影当过期帧丢弃。
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="preset">当前权限预设（引擎枚举词汇）</param>
    /// <param name="cancellationToken">取消令牌</param>
    internal async Task PublishPermissionProjectionAsync(string sessionId, string preset, CancellationToken cancellationToken) {
        var snapshot = await Sessions.ProjectionsAsync(sessionId, cancellationToken);
        var floor = snapshot?.AsOfSeq ?? -1;
        var active = string.Equals(preset, PermissionMode.Plan.ToValue(), StringComparison.Ordinal);
        await Control.PublishAsync(new DshSessionControlProjection {
            SessionId = sessionId,
            Key = "plan",
            Value = JsonSerializer.SerializeToElement(
                new DshSessionPlanProjection { Active = active },
                DshJsonContext.Default.DshSessionPlanProjection),
            Seq = NextControlSeq(sessionId, floor),
        });
        await Control.PublishAsync(new DshSessionControlProjection {
            SessionId = sessionId,
            Key = "permissions",
            Value = JsonSerializer.SerializeToElement(
                new DshSessionPermissionProjection { CurrentValue = preset },
                DshJsonContext.Default.DshSessionPermissionProjection),
            Seq = NextControlSeq(sessionId, floor),
        });
    }

    /// <summary>
    /// 向一个会话推送 <c>goal</c> 投影整值帧（TASK066 C7）：前端 GoalDock 读
    /// <c>useProjection("goal").goal</c>，goals 七方法成功后必须实时刷新，否则目标条停留在
    /// 打开会话时的快照。会话未注册（无投影）时静默跳过。
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    internal async Task PublishGoalProjectionAsync(string sessionId, CancellationToken cancellationToken) {
        var snapshot = await Sessions.ProjectionsAsync(sessionId, cancellationToken);
        if (snapshot is null) {
            return;
        }
        await Control.PublishAsync(new DshSessionControlProjection {
            SessionId = sessionId,
            Key = "goal",
            Value = JsonSerializer.SerializeToElement(
                snapshot.Values.Goal,
                DshJsonContext.Default.DshSessionGoalProjection),
            Seq = NextControlSeq(sessionId, snapshot.AsOfSeq),
        });
    }

    /// <summary>
    /// 向一个会话推送 <c>modelSelection</c> 投影帧 — 前端模型按钮读
    /// <c>useProjection("modelSelection").next</c>；<c>session/selectModel</c> 成功后不推这一帧，
    /// 按钮会一直停留在旧模型（真机现象：切到 claude-sonnet-4-5 后仍显示 deepseek-v4-pro）。
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    internal async Task PublishModelSelectionProjectionAsync(string sessionId, CancellationToken cancellationToken) {
        var snapshot = await Sessions.ProjectionsAsync(sessionId, cancellationToken);
        if (snapshot?.Values.ModelSelection is not { } selection) {
            return;
        }
        await Control.PublishAsync(new DshSessionControlProjection {
            SessionId = sessionId,
            Key = "modelSelection",
            Value = JsonSerializer.SerializeToElement(
                selection,
                DshJsonContext.Default.DshSessionModelSelectionProjection),
            Seq = NextControlSeq(sessionId, snapshot.AsOfSeq),
        });
    }

    /// <summary>分配控制帧序号（单调递增，且不低于投影快照水位）</summary>
    private long NextControlSeq(string sessionId, long floor) {
        while (true) {
            if (!_controlSeq.TryGetValue(sessionId, out var last)) {
                var first = Math.Max(floor, -1) + 1;
                if (_controlSeq.TryAdd(sessionId, first)) {
                    return first;
                }
                continue;
            }
            var next = Math.Max(floor, last) + 1;
            if (_controlSeq.TryUpdate(sessionId, next, last)) {
                return next;
            }
        }
    }

    /// <summary>工作区注册表（workspace/* 与 workspace/follow 基线）</summary>

    /// <summary>设置命名空间（settings/describe 与 settings/mutate）</summary>

    /// <summary>会话注册表（session/* — 数据源是引擎会话存储，引擎就绪后注入）</summary>

    /// <summary>模型目录（session/modelCatalog — 启动读 settings.json，引擎就绪后热切换）</summary>

    /// <summary>模型页供应商设置面（llm/listConfigurableProviders + settings/describe|mutate 的 llm-deepseek 分支，TASK066 C8）</summary>

    /// <summary>模型页凭据（credentials/describe|set|unset — 共享 auth.json，TASK066 C8）</summary>

    /// <summary>模型发现（llm/discoverModels — 按协议拉供应商模型清单，TASK066 C8）</summary>

    /// <summary>权限确认桥（引擎确认点 → $events waterfall → 前端回帖，TASK058 B1）</summary>

    /// <summary>提问卡片桥（引擎 ask_user_question → $events waterfall → 前端问题卡片，TASK066 C7）</summary>

    /// <summary>待确认收件箱（后台 Defer 票据 → 前端批量展示/批准/拒绝）。</summary>

    /// <summary>工作区文件树（workspaceFiles/list|read|readBytes|stat，TASK058 P2-B1）</summary>

    /// <summary>附件存储（fileUploads/upload 与 session/attachment，TASK058 P2-B2）</summary>

    /// <summary>目标存储（goals 七方法 + activation-changed 事件，TASK058 P2-B5）</summary>

    /// <summary>消息反馈存储（messageFeedback/list|put|delete，TASK066 C4）</summary>

    /// <summary>后台任务投影（job/list|follow|kill → 引擎后台代理，TASK066 C2）</summary>

    /// <summary>侧栏终端（terminal/* 十方法 + follow/retain 流，TASK066 C3）</summary>

    /// <summary>目录浏览（directoryPicker/list|createDirectory，TASK066 C6）</summary>

    /// <summary>@ 文件引用补全（fileReferences/list，TASK066 C6）</summary>
}
