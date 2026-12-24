namespace JoinCode.Gui.Hosting;

/// <summary>
/// 占位引擎会话实现 — 无真实引擎连接时作为 mock 占位，返回固定回显供 UI 运行验证。
/// 被 MainViewModel 用作 mock 连接（IsMockConnection），同时用于单元测试桩。
/// </summary>
internal sealed class PlaceholderChatSession : IJccChatSession {
    private readonly IConfigurationService? _configService;
    private readonly IModelConfigLoader _modelConfigLoader;

    /// <summary>构造占位会话 — 从 settings.json 读取当前供应商与模型，无真实引擎连接</summary>
    public PlaceholderChatSession(IConfigurationService? configService = null, IModelConfigLoader? modelConfigLoader = null) {
        _configService = configService;
        _modelConfigLoader = modelConfigLoader ?? new ModelConfigLoader();
        CurrentVendor = ResolveCurrentVendor(configService);
        CurrentModelId = ResolveCurrentModelId(CurrentVendor);
        VendorModelMap = BuildVendorModelMap();
    }

    /// <summary>占位会话始终就绪 — 返回 true</summary>
    public bool IsReady => true;

    /// <inheritdoc />
    public ITranscriptService? TranscriptService => null;

    /// <summary>占位会话当前供应商 — 从 settings.json 读取,回退 deepseek</summary>
    public string CurrentVendor { get; }

    /// <summary>占位会话当前模型 — 从 settings.json 读取,回退供应商默认模型</summary>
    public string CurrentModelId { get; }

    private static string ResolveCurrentVendor(IConfigurationService? configService) {
        if (configService is not null) {
            try {
                var profile = configService.GetAsync("profile", CancellationToken.None).GetAwaiter().GetResult();  // style-allow: sync-block — 同步会话契约: 占位会话同步读取配置
                if (!string.IsNullOrWhiteSpace(profile))
                    return profile;
            } catch (Exception ex) { System.Console.Error.WriteLine($"[PlaceholderChatSession] 读取 settings.json profile 失败: {ex.Message}"); }
        }
        return "";
    }

    private string ResolveCurrentModelId(string vendor) {
        if (string.IsNullOrEmpty(vendor))
            return "";
        var id = _modelConfigLoader.GetDefaultModelId(vendor);
        return !string.IsNullOrEmpty(id) ? id : "";
    }

    /// <summary>配置文件驱动的供应商→模型列表映射（占位会话从 models.json 构建）</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> VendorModelMap { get; private set; }

    /// <summary>刷新 VendorModelMap（占位会话热重载入口）</summary>
    public void RefreshVendorModelMap() {
        VendorModelMap = BuildVendorModelMap();
    }

    /// <summary>占位会话切换 — 无真实引擎历史，空实现</summary>
    public void SwitchSession(string sessionId) { }

    /// <summary>占位会话无真实引擎上下文，灌入历史空实现</summary>
    public Task LoadHistoryAsync(IReadOnlyList<EngineHistoryMessage> messages, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    private IReadOnlyDictionary<string, IReadOnlyList<string>> BuildVendorModelMap() {
        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in _modelConfigLoader.Config.Providers) {
            map[kvp.Key] = kvp.Value.Models.Select(m => m.Id).ToArray();
        }
        return map;
    }

    /// <summary>占位会话不触发引擎权限异常，保留回调供 UI 注入（无实际效果）</summary>
    public Func<PermissionConfirmationRequest, Task<PermissionConfirmationDecision>>? PermissionConfirmationHandler { get; set; }

    /// <summary>占位会话不触发 AskUserQuestion，保留回调供 UI 注入（无实际效果）</summary>
    public Func<QuestionItem, Task<AskUserQuestionResult>>? AskUserQuestionDialogCallback { get; set; }

    /// <summary>T9：占位会话无确认 UI，默认拒绝；事件不会触发</summary>
    public Func<string, bool>? SlashConfirmHandler { get; set; }

    /// <summary>退出请求事件 — 占位会话永不触发（空 add/remove 避免 CS0067）</summary>
    public event Action? ExitRequested { add { } remove { } }

    /// <summary>占位会话切换模型 — 持久化 model 到 settings.json，引擎可用后重启生效</summary>
    public async Task SetModelAsync(string modelId, CancellationToken cancellationToken = default) {
        if (_configService is not null)
            await _configService.SetAsync("model", modelId, cancellationToken);
    }

    /// <summary>占位会话供应商切换 — 持久化 profile 到 settings.json，引擎可用后重启生效</summary>
    public async Task SetVendorAsync(string vendor, CancellationToken cancellationToken = default) {
        if (_configService is null) return;
        await _configService.SetAsync("profile", vendor, cancellationToken);
    }

    /// <summary>占位会话固定返回 Auto，不持久化</summary>
    public EffortLevel EffortLevel => EffortLevel.Auto;

    /// <summary>占位会话设置推理力度 — 持久化到 settings.json，auto 移除键</summary>
    public async Task SetEffortLevelAsync(EffortLevel effortLevel, CancellationToken cancellationToken = default) {
        if (_configService is null) return;
        if (effortLevel is EffortLevel.Auto)
            await _configService.RemoveAsync(ConfigKeys.EffortLevel, cancellationToken);
        else
            await _configService.SetAsync(ConfigKeys.EffortLevel, effortLevel.ToValue(), cancellationToken);
    }

    /// <summary>占位会话无真实引擎，系统提示词设置空实现</summary>
    public Task SetSystemPromptAsync(string systemPrompt, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>占位会话从全局配置读主题 — 引擎不可用时仍恢复上次选择</summary>
    public async Task<ThemeKind> GetThemeAsync(CancellationToken cancellationToken = default) {
        if (_configService is null)
            return ThemeKind.Auto;
        // 存储源由配置服务按 SettingSourceMap 决定（theme → ~/.jcc/global.json）
        var value = await _configService.GetAsync(ConfigKeys.Theme, cancellationToken);
        return string.IsNullOrEmpty(value) ? ThemeKind.Auto : (ThemeKindExtensions.FromValue(value) ?? ThemeKind.Auto);
    }

    /// <summary>占位会话不持久化主题 — 引擎不可用时仍写全局配置，对齐 CLI /theme</summary>
    public async Task SetThemeAsync(ThemeKind theme, CancellationToken cancellationToken = default) {
        if (_configService is not null)
            await _configService.SetAsync(ConfigKeys.Theme, theme.ToValue(), cancellationToken);
    }

    /// <summary>占位会话无 settings.json 变更，事件永不触发（空 add/remove 避免 CS0067）</summary>
    public event EventHandler<ThemeKind>? ThemeChanged {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<BackgroundAgentInfo>> GetBackgroundAgentsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<BackgroundAgentInfo>>([]);

    /// <inheritdoc />
    public Task<bool> StopBackgroundAgentAsync(string agentId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    /// <summary>占位会话温度 — 未设置返回 null</summary>
    public float? Temperature => null;
    /// <summary>占位会话最大长度 — 未设置返回 null</summary>
    public int? MaxTokens => null;

    /// <summary>占位会话设置温度 — 空实现（无真实引擎）</summary>
    public Task SetTemperatureAsync(float temperature, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>占位会话设置最大长度 — 空实现（无真实引擎）</summary>
    public Task SetMaxTokensAsync(int maxTokens, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>占位会话初始化 — 空实现（无真实引擎）</summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>占位会话无引擎命令系统 — 斜杠命令返回提示文案（G1 对齐接口契约）</summary>
    public Task<string> ExecuteSlashCommandAsync(string input, CancellationToken cancellationToken = default) {
        LastExecutedSlashCommand = input;
        return Task.FromResult("（Mock 引擎不支持斜杠命令执行，连接真实引擎后可用）");
    }

    /// <summary>最后一次执行的斜杠命令 — 测试追踪字段</summary>
    public string? LastExecutedSlashCommand { get; private set; }

    /// <summary>轮次闸门（测试接缝）：StreamAsync 开头等待此委托返回；null=立即生成。用于测试保持 busy 占用</summary>
    internal Func<CancellationToken, Task>? TurnGate { get; set; }

    /// <summary>
    /// 轮内注入接收器（测试接缝）：null=引擎未装配注入通道 → <see cref="TrySteerInput"/> 返回 false
    /// （宿主据此回 session/steer-unavailable）；设置后返回其返回值并记录 (sessionId, text)。
    /// </summary>
    internal Func<string, string, bool>? SteerSink { get; set; }

    /// <summary>最近一次轮内注入（测试追踪字段）</summary>
    internal (string SessionId, string Text)? LastSteer { get; private set; }

    /// <summary>思考块开关（测试接缝）：false 时只产出正文，用于验证纯正文轮的块下标分配</summary>
    internal bool EmitThinking { get; set; } = true;

    /// <inheritdoc />
    public bool TrySteerInput(string sessionId, string text) {
        if (SteerSink is not { } sink) {
            return false;
        }
        LastSteer = (sessionId, text);
        return sink(sessionId, text);
    }

    /// <summary>占位会话流式回显 — 产出思考/工具/正文示例事件供 UI 渲染验证</summary>
    public async IAsyncEnumerable<ChatStreamEvent> StreamAsync(
        string message,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) {
        if (TurnGate is { } gate) {
            await gate(cancellationToken);
        }
        if (EmitThinking) {
            foreach (var ch in "让我先分析一下你的问题。") {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Yield();
                yield return ChatStreamEvent.Thinking(ch.ToString());
            }
            await Task.Yield();
            yield return ChatStreamEvent.Thinking("\n[推理过程] 用户询问：");
        }

        // 后台 agent 动作 1：搜索
        yield return ChatStreamEvent.ToolStart("web_search", ToolCallId.From("call_search_01"), "{\"query\":\"" + message + "\"}");
        yield return ChatStreamEvent.ToolProgress("web_search", "query_update", "正在搜索关键词…", ToolCallId.From("call_search_01"));
        await Task.Yield();
        yield return ChatStreamEvent.ToolProgress("web_search", "search_results_received", "已获取 3 条结果", ToolCallId.From("call_search_01"));
        await Task.Yield();
        yield return ChatStreamEvent.ToolEnd("web_search", "找到相关文档，主题与用户问题吻合", ToolCallId.From("call_search_01"));

        // 后台 agent 动作 2：读文件
        yield return ChatStreamEvent.ToolStart("ReadFile", ToolCallId.From("call_read_01"), "{\"path\":\"docs/guide.md\"}");
        await Task.Yield();
        yield return ChatStreamEvent.ToolEnd("ReadFile", "读取 120 行，包含示例代码", ToolCallId.From("call_read_01"));

        // 思考结论
        if (EmitThinking) {
            foreach (var ch in "\n[结论] 综合搜索结果与代码分析，给出以下回答：") {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Yield();
                yield return ChatStreamEvent.Thinking(ch.ToString());
            }
        }

        // 正式回复内容（Markdown 示例，供 UI Markdown 渲染目视验证）
        foreach (var ch in "[占位引擎未接入 " + message + "]\n\n" +
            "## 功能清单\n\n" +
            "- **代码块**：等宽字体 + 深色底\n" +
            "- *斜体* 与 ~~删除线~~ 行内样式\n" +
            "- 表格对齐展示\n\n" +
            "| 功能 | 状态 |\n|---|---|\n| 代码块 | ✅ |\n| 表格 | ✅ |\n\n" +
            "```csharp\npublic void Hello()\n{\n    Console.WriteLine(\"MarkdownView\");\n}\n```\n\n" +
            "> 引用块：左侧竖条样式\n\n" +
            "---\n\n1. 有序列表第一项\n2. 有序列表第二项") {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return ChatStreamEvent.Text(ch.ToString());
        }
        yield return ChatStreamEvent.Done();
    }

    /// <summary>占位会话消息记录 — 固定返回空列表</summary>
    public Task<IReadOnlyList<ApiMessageRecord>> GetMessagesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult((IReadOnlyList<ApiMessageRecord>)[]

    );

    /// <summary>占位会话清空历史 — 空实现（无真实引擎）</summary>
    public Task ClearHistoryAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>占位会话回退上一轮 — 固定返回成功</summary>
    public Task<RewindResult> RewindLastTurnAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new RewindResult { Success = true });

    /// <summary>占位会话斜杠命令清单 — 固定返回空列表</summary>
    public IReadOnlyList<SlashCommandMetadata> GetAvailableSlashCommands() => [];

    /// <summary>占位会话工具清单 — 固定返回空列表</summary>
    public Task<IReadOnlyList<ToolSummary>> GetAvailableToolsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ToolSummary>>([]);

    /// <summary>占位会话无真实引擎，工具黑名单更新空实现</summary>
    public void UpdateToolBlacklist(HashSet<string> blacklistedTools) { }

    /// <summary>占位会话无真实引擎，保护盘号更新空实现</summary>
    public void UpdateProtectedDrives(HashSet<string> protectedDrives) { }

    /// <summary>占位会话无真实引擎，返回错误提示</summary>
    public Task<ToolResult> ExecuteToolAsync(string toolName, Dictionary<string, JsonElement> arguments, CancellationToken cancellationToken = default)
        => Task.FromResult(new ToolResult { IsError = true, Content = [new() { Text = "占位会话：引擎未就绪" }] });

    /// <summary>占位会话无真实引擎，返回 null</summary>
    public Task<ToolInfo?> GetToolInfoAsync(string toolName, CancellationToken cancellationToken = default)
        => Task.FromResult<ToolInfo?>(null);

    /// <summary>最后一次设置的权限模式（供测试验证 GUI 开关传导）</summary>
    public PermissionMode? LastSetPermissionMode { get; private set; }

    /// <summary>当前权限模式（测试接缝）：GetCurrentPermissionModeAsync 返回此值，默认 Auto</summary>
    internal PermissionMode CurrentPermissionMode { get; set; } = PermissionMode.Auto;

    /// <summary>占位会话权限模式设置 — 记录调用供测试验证，无真实引擎</summary>
    public Task SetPermissionModeAsync(PermissionMode mode, CancellationToken cancellationToken = default) {
        LastSetPermissionMode = mode;
        CurrentPermissionMode = mode;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<PermissionMode> GetCurrentPermissionModeAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(CurrentPermissionMode);

    /// <inheritdoc />
    public Task<IReadOnlyList<SubAgentSummary>> GetAvailableSubAgentsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SubAgentSummary>>([]);

    /// <summary>技能清单（测试接缝）：GetAvailableSkillsAsync 原样返回此列表</summary>
    internal IReadOnlyList<SkillSummary> Skills { get; set; } = [];

    /// <inheritdoc />
    public Task<IReadOnlyList<SkillSummary>> GetAvailableSkillsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Skills);

    /// <summary>子代理投递接收器（测试接缝）：null=拒绝投递</summary>
    internal Func<string, string, bool>? SubAgentForwardSink { get; set; }

    /// <summary>最近一次子代理投递（测试追踪字段）</summary>
    internal (string AgentId, string Message)? LastSubAgentForward { get; private set; }

    /// <inheritdoc />
    public Task<bool> ForwardInputToSubAgentAsync(string agentId, string message, CancellationToken cancellationToken = default) {
        LastSubAgentForward = (agentId, message);
        return Task.FromResult(SubAgentForwardSink?.Invoke(agentId, message) ?? false);
    }

    /// <summary>子代理中断接收器（测试接缝）：null=拒绝中断</summary>
    internal Func<string, bool>? SubAgentInterruptSink { get; set; }

    /// <summary>最近一次中断的子代理 ID（测试追踪字段）</summary>
    internal string? LastInterruptedSubAgent { get; private set; }

    /// <inheritdoc />
    public Task<bool> InterruptSubAgentAsync(string agentId, CancellationToken cancellationToken = default) {
        LastInterruptedSubAgent = agentId;
        return Task.FromResult(SubAgentInterruptSink?.Invoke(agentId) ?? false);
    }

    /// <summary>占位会话释放 — 空实现（无真实引擎资源）</summary>
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}