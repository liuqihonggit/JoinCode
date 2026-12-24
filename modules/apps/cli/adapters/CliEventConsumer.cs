namespace JoinCode.Adapters;

/// <summary>SDK 会话初始化选项 — 把 14 个平铺构造参数收敛为单一对象。</summary>
public sealed record SdkSessionInitOptions {
    /// <summary>会话 ID。</summary>
    public SessionId? SessionId { get; init; }
    /// <summary>工具名列表。</summary>
    public System.Collections.Generic.IReadOnlyList<string>? Tools { get; init; }
    /// <summary>模型标识。</summary>
    public string? Model { get; init; }
    /// <summary>版本号。</summary>
    public string? Version { get; init; }
    /// <summary>MCP 服务器列表。</summary>
    public System.Collections.Generic.IReadOnlyList<Cli.Output.SdkMcpServer>? McpServers { get; init; }
    /// <summary>技能列表。</summary>
    public System.Collections.Generic.IReadOnlyList<string>? Skills { get; init; }
    /// <summary>子代理列表。</summary>
    public System.Collections.Generic.IReadOnlyList<string>? Agents { get; init; }
    /// <summary>API Key 来源。</summary>
    public string? ApiKeySource { get; init; }
    /// <summary>Beta 特性列表。</summary>
    public System.Collections.Generic.IReadOnlyList<string>? Betas { get; init; }
    /// <summary>斜杠命令列表。</summary>
    public System.Collections.Generic.IReadOnlyList<string>? SlashCommands { get; init; }
    /// <summary>输出风格。</summary>
    public string? OutputStyle { get; init; }
    /// <summary>插件列表。</summary>
    public System.Collections.Generic.IReadOnlyList<Cli.Output.SdkPlugin>? Plugins { get; init; }
    /// <summary>快速模式状态。</summary>
    public string? FastModeState { get; init; }
    /// <summary>是否透传 stream_event。</summary>
    public bool IncludePartialMessages { get; init; }
}

/// <summary>
/// CLI 事件消费策略 — DX 模式使用 TerminalHelper 彩色输出，AX 模式输出 NDJSON 事件流
/// </summary>
public sealed class CliEventConsumer : IResettableEventConsumer {
    private readonly bool _agentMode;
    private readonly Cli.Output.CliOutputJsonContext _jsonContext;
    private readonly JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager? _outputChannelManager;
    private readonly ResponseAccumulator _response = new();
    private readonly SdkPendingEvents _pending = new();
    private readonly SdkSessionInfo _session = new();

    private ToolCallId? _currentToolCallId;
    private long _toolStartTimestamp;

    /// <summary>获取权限拒绝列表 — 供 NonInteractiveModeRunner 填充到 SdkResultMessage</summary>
    public System.Collections.Generic.IReadOnlyList<Cli.Output.SdkPermissionDenial> PermissionDenials => _pending.PermissionDenials;

    /// <summary>默认构造函数 — DX 模式（彩色终端输出）</summary>
    public CliEventConsumer() {
        _agentMode = false;
        _jsonContext = Cli.Output.CliOutputJsonContext.Default;
    }

    /// <summary>指定模式构造函数</summary>
    /// <param name="agentMode">true 表示 AX 模式（NDJSON 事件流），false 表示 DX 模式（彩色输出）</param>
    /// <param name="init">SDK 会话初始化选项（会话/工具/模型/插件/输出风格等）。</param>
    public CliEventConsumer(bool agentMode, SdkSessionInitOptions? init = null) {
        init ??= new SdkSessionInitOptions();
        _agentMode = agentMode;
        _jsonContext = Cli.Output.CliOutputJsonContext.Default;
        _session = new SdkSessionInfo {
            SessionId = init.SessionId,
            Tools = init.Tools ?? [],
            Model = init.Model,
            Version = init.Version,
            McpServers = init.McpServers ?? [],
            Skills = init.Skills ?? [],
            Agents = init.Agents ?? [],
            ApiKeySource = init.ApiKeySource ?? Cli.Output.SdkProtocolDefaults.ApiKeySourceUser,
            Betas = init.Betas ?? [],
            SlashCommands = init.SlashCommands ?? [],
            OutputStyle = init.OutputStyle ?? Cli.Output.SdkProtocolDefaults.OutputStyleDefault,
            Plugins = init.Plugins ?? [],
            FastModeState = init.FastModeState,
            IncludePartialMessages = init.IncludePartialMessages,
        };
    }


    /// <summary>指定输出通道管理器构造函数 — DX 模式，通过通道管理器分发输出</summary>
    /// <param name="outputChannelManager">输出通道管理器（null 时退化为直接终端输出）</param>
    public CliEventConsumer(JoinCode.Abstractions.Interfaces.IAgentOutputChannelManager? outputChannelManager) {
        _agentMode = false;
        _jsonContext = Cli.Output.CliOutputJsonContext.Default;
        _outputChannelManager = outputChannelManager;
    }

    /// <summary>累积的完整响应文本</summary>
    public string FullResponse => _response.FullResponse.ToString();

    /// <summary>累积的思考内容</summary>
    public string ThinkingContent => _response.ThinkingContent.ToString();

    /// <summary>是否已收到首个 token</summary>
    public bool IsFirstToken => _response.IsFirstToken;

    /// <summary>更新会话 ID — 恢复会话时由 CliSession.OverrideSessionId 调用，确保 NDJSON 输出的 session_id 与恢复的会话一致</summary>
    public void UpdateSessionId(SessionId sessionId) => _session.SessionId = sessionId;

    /// <summary>重置状态（新一轮对话前调用）</summary>
    public void Reset() {
        _response.Reset();
        _pending.Reset();
    }

    /// <summary>收到文本内容</summary>
    public void OnText(string content) {
        if (_response.IsFirstToken) {
            _response.IsFirstToken = false;
            if (!_agentMode && _outputChannelManager is null) {
                using var _label = TerminalHelper.SetColor(ConsoleColor.Cyan);
                TerminalHelper.WriteLine("[AI助手]");
            }
        }
        if (content.Length > 0) {
            _response.FullResponse.Append(content);
            if (_agentMode) {
                EnsureSystemInit();
                FlushPendingToolCalls();
                _pending.Blocks.Add(new Cli.Output.SdkTextBlock { Text = content });
            } else if (_outputChannelManager is not null) {
                _outputChannelManager.Write(AgentId.From("main"), "AI助手", content, JoinCode.Abstractions.Interfaces.AgentOutputChunkType.Text);
            } else {
                using var _ = TerminalHelper.SetColor(ConsoleColor.Cyan);
                TerminalHelper.WriteRaw(content);
            }
        }
    }

    /// <summary>收到思考内容</summary>
    public void OnThinking(string thinking) {
        if (thinking.Length > 0) {
            _response.ThinkingContent.Append(thinking);
            if (_agentMode) {
                EnsureSystemInit();
                FlushPendingToolCalls();
                _pending.Blocks.Add(new Cli.Output.SdkThinkingBlock { Thinking = thinking });
            }
        }
    }

    /// <summary>工具调用开始</summary>
    public void OnToolStart(string toolName, ToolCallId? toolCallId, string? arguments) {
        if (toolCallId is not null)
            _pending.ToolInputs[toolCallId] = arguments;
        _currentToolCallId = toolCallId;
        _toolStartTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_agentMode) {
            EnsureSystemInit();
            _pending.Blocks.Add(new Cli.Output.SdkToolUseBlock {
                Id = toolCallId?.Value ?? string.Empty,
                Name = toolName,
                Input = ParseInputToJsonElement(arguments)
            });
        } else {
            using var _ = TerminalHelper.SetColor(ConsoleColor.DarkGray);
            TerminalHelper.NewLine();
            if (string.IsNullOrEmpty(arguments))
                TerminalHelper.WriteLine($"[Tool] {toolName}");
            else {
                var display = arguments.Length > 200 ? string.Concat(arguments.AsSpan(0, 200), "...") : arguments;
                TerminalHelper.WriteLine($"[Tool] {toolName}({display})");
            }
        }
    }

    /// <summary>工具调用结束</summary>
    public void OnToolEnd(string toolName, string? resultText, ToolCallId? toolCallId, bool isError, StructuredPatchHunk[]? patch, string? errorCode = null) {
        // 结构化优先：错误码是权威判定；只有旧路径不产出错误码时才退回文本兜底（TASK125）
        var isPermissionDenial = errorCode is not null
            ? JoinCode.Abstractions.Tools.ToolErrorCodes.IsPermissionDenial(errorCode)
            : isError && resultText is not null && resultText.Contains("拒绝");
        if (isPermissionDenial) {
            _pending.ToolInputs.TryGetValue(toolCallId ?? ToolCallId.Empty, out var toolArgs);
            _pending.PermissionDenials.Add(new Cli.Output.SdkPermissionDenial {
                ToolName = toolName,
                ToolUseId = ToolUseId.From(toolCallId?.Value),
                ToolInput = ParseInputToJsonElement(toolArgs)
            });
        }
        if (_agentMode) {
            _pending.ToolResults.Add(new Cli.Output.SdkToolResultBlock {
                ToolUseId = ToolUseId.From(toolCallId?.Value),
                Content = resultText ?? string.Empty,
                IsError = isError
            });
        } else {
            using var _ = TerminalHelper.SetColor(
                isPermissionDenial ? ConsoleColor.Yellow : isError ? ConsoleColor.Red : ConsoleColor.DarkGray);
            var status = isPermissionDenial
                ? ToolExecutionStatus.Denied
                : isError ? ToolExecutionStatus.Fail : ToolExecutionStatus.Ok;
            var glyph = status.ToValue();
            TerminalHelper.WriteLine($"[{glyph}] {toolName}");
            var displayText = ToolErrorFormatter.ExtractMessage(resultText, isError);
            if (!string.IsNullOrEmpty(displayText))
                WriteToolEndText(displayText, isError);
        }
        _currentToolCallId = null;
        _toolStartTimestamp = 0;
    }

    private static void WriteToolEndText(string displayText, bool isError) {
        var lines = displayText.Split('\n');
        // 护栏消息（删除二阶段确认等）有 19 行，15 行上限正好砍掉「更安全做法 / 禁止」两段关键指引
        var maxLines = isError ? 25 : 20;
        var displayCount = Math.Min(lines.Length, maxLines);
        for (var i = 0; i < displayCount; i++)
            TerminalHelper.WriteLine($"  {lines[i].TrimEnd('\r')}");
        if (lines.Length > maxLines)
            TerminalHelper.WriteLine($"  ... ({lines.Length} lines total, showing first {maxLines})");
    }

    /// <summary>工具调用进度</summary>
    public void OnToolProgress(string toolName, string progressType, string? progressMessage, long? elapsedTimeMs = null) {
        if (_agentMode) {
            WriteSdkJson(Cli.Output.SdkToolProgressMessage.Create(_session.SessionId) with {
                ToolName = toolName,
                ToolUseId = ToolUseId.From(_currentToolCallId?.Value),
                ElapsedTimeSeconds = _toolStartTimestamp > 0 ? System.Diagnostics.Stopwatch.GetElapsedTime(_toolStartTimestamp).TotalSeconds : 0,
            });
        } else {
            TerminalHelper.WriteLine($"[...] {toolName}: {progressMessage}");
        }
    }

    /// <summary>检测到循环输出</summary>
    public void OnLoopDetected(int triggerCount, int loopStartIndex, string? repeatedPattern) {
        if (!_agentMode) {
            TerminalHelper.WriteLine($"[Loop] 检测到循环输出(第{triggerCount}次)");
        }
    }

    /// <summary>计时摘要</summary>
    public void OnTimingSummary(string summary) {
        if (!_agentMode) {
            TerminalHelper.WriteLine();
            TerminalHelper.WriteLine(summary);
        }
    }

    /// <summary>流式响应完成</summary>
    public void OnDone(TokenUsage? usage, string? modelId, string? stopReason = null) {
        if (_agentMode) {
            FlushAssistant();
            FlushToolResults();
        } else {
            TerminalHelper.WriteLine();
            try { System.Console.Out.Flush(); } catch (IOException) { System.Diagnostics.Debug.WriteLine("[CliEventConsumer] stdout flush failed"); }
        }
    }

    /// <summary>子代理启动</summary>
    public void OnSubagentStarted(AgentId subagentId, string agentType, string description, string? role = null) { }

    /// <summary>子代理工具活动</summary>
    public void OnSubagentToolUse(AgentId subagentId, string toolName, string summary, int tokenGain) { }

    /// <summary>子代理完成</summary>
    public void OnSubagentFinished(AgentId subagentId, bool isError, int tokenTotal, TokenUsage? usage = null) { }

    /// <summary>上下文窗口余量</summary>
    public void OnContextUsage(int promptTokens, int contextWindowTokens, int percentLeft) { }

    /// <summary>会话状态变更 — NDJSON 模式输出 SdkSessionStateChangedMessage</summary>
    public void OnSessionStateChanged(string state) {
        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkSessionStateChangedMessage.Create(_session.SessionId, state));
        }
    }

    /// <summary>自动重试 — NDJSON 模式输出 SdkApiRetryMessage</summary>
    public void OnRetry(string reason, int attempt, int maxRetries, int delayMs) {
        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkApiRetryMessage.Create(_session.SessionId, attempt, maxRetries, delayMs, reason));
        }
    }

    /// <summary>上下文压缩完成 — NDJSON 模式输出 SdkCompactBoundaryMessage</summary>
    public void OnCompactCompleted(int messagesSummarized, long originalTokens, long compressedTokens, bool isAuto) {
        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkCompactBoundaryMessage.Create(_session.SessionId, new Cli.Output.SdkCompactMetadata {
                Trigger = isAuto ? "auto" : "manual",
                PreTokens = originalTokens,
            }));
        }
    }

    /// <summary>Hook 开始 — NDJSON 模式输出 SdkHookStartedMessage</summary>
    public void OnHookStarted(HookId hookId, string hookName, string hookEvent) {
        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkHookStartedMessage.Create(_session.SessionId, hookId, hookName, hookEvent));
        }
    }

    /// <summary>Hook 进度 — NDJSON 模式输出 SdkHookProgressMessage</summary>
    public void OnHookProgress(HookId hookId, string hookName, string hookEvent, string? stdout, string? stderr) {
        if (_agentMode) {
            EnsureSystemInit();
            var msg = Cli.Output.SdkHookProgressMessage.Create(_session.SessionId, hookId, hookName, hookEvent);
            WriteSdkJson(msg with { Stdout = stdout, Stderr = stderr });
        }
    }

    /// <summary>Hook 完成 — NDJSON 模式输出 SdkHookResponseMessage</summary>
    public void OnHookResponse(HookId hookId, string hookName, string hookEvent, string? output, string? stdout, string? stderr, int? exitCode, string outcome) {
        if (_agentMode) {
            EnsureSystemInit();
            var msg = Cli.Output.SdkHookResponseMessage.Create(_session.SessionId, hookId, hookName, hookEvent);
            WriteSdkJson(msg with { Output = output, Stdout = stdout, Stderr = stderr, ExitCode = exitCode, Outcome = outcome });
        }
    }

    /// <summary>速率限制事件 — NDJSON 模式输出 SdkRateLimitEventMessage</summary>
    public void OnRateLimit(string status, long? resetsAt, string? rateLimitType) {
        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkRateLimitEventMessage.Create(_session.SessionId, new Cli.Output.SdkRateLimitInfo {
                Status = status,
                ResetsAt = resetsAt?.ToString(),
                RateLimitType = rateLimitType,
            }));
        }
    }

    /// <summary>任务开始 — NDJSON 模式输出 SdkTaskStartedMessage</summary>
    public void OnTaskStarted(TaskId taskId, string description, ToolUseId? toolUseId = null, string? taskType = null, string? workflowName = null, string? prompt = null) {
        if (_agentMode) {
            EnsureSystemInit();
            var msg = Cli.Output.SdkTaskStartedMessage.Create(_session.SessionId, taskId, description);
            WriteSdkJson(msg with { ToolUseId = toolUseId, TaskType = taskType, WorkflowName = workflowName, Prompt = prompt });
        }
    }

    /// <summary>任务进度 — NDJSON 模式输出 SdkTaskProgressMessage</summary>
    public void OnTaskProgress(TaskId taskId, string description, ToolUseId? toolUseId = null, string? lastToolName = null, string? summary = null) {
        if (_agentMode) {
            EnsureSystemInit();
            var msg = Cli.Output.SdkTaskProgressMessage.Create(_session.SessionId, taskId, description);
            WriteSdkJson(msg with { ToolUseId = toolUseId, LastToolName = lastToolName, Summary = summary });
        }
    }

    /// <summary>任务完成通知 — NDJSON 模式输出 SdkTaskNotificationMessage</summary>
    public void OnTaskNotification(TaskId taskId, string status, string summary, ToolUseId? toolUseId = null, string? outputFile = null) {
        if (_agentMode) {
            EnsureSystemInit();
            var msg = Cli.Output.SdkTaskNotificationMessage.Create(_session.SessionId, taskId, status, summary);
            WriteSdkJson(msg with { ToolUseId = toolUseId, OutputFile = outputFile ?? string.Empty });
        }
    }

    /// <summary>状态消息 — NDJSON 模式输出 SdkStatusMessage</summary>
    public void OnStatus(string? status, string? permissionMode = null) {
        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkStatusMessage.Create(_session.SessionId, status) with { PermissionMode = permissionMode });
        }
    }

    /// <summary>认证状态 — NDJSON 模式输出 SdkAuthStatusMessage</summary>
    public void OnAuthStatus(bool isAuthenticating, System.Collections.Generic.List<string>? output = null, string? error = null) {
        if (_agentMode) {
            EnsureSystemInit();
            var msg = Cli.Output.SdkAuthStatusMessage.Create(_session.SessionId, isAuthenticating);
            WriteSdkJson(msg with { Output = output ?? [], Error = error });
        }
    }

    /// <summary>工具使用摘要 — NDJSON 模式输出 SdkToolUseSummaryMessage</summary>
    public void OnToolUseSummary(string summary, System.Collections.Generic.List<string>? precedingToolUseIds = null) {
        if (_agentMode) {
            EnsureSystemInit();
            var msg = Cli.Output.SdkToolUseSummaryMessage.Create(_session.SessionId, summary);
            WriteSdkJson(msg with { PrecedingToolUseIds = precedingToolUseIds ?? [] });
        }
    }

    /// <summary>本地命令输出 — NDJSON 模式输出 SdkLocalCommandOutputMessage</summary>
    public void OnLocalCommandOutput(string content) {
        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkLocalCommandOutputMessage.Create(_session.SessionId, content));
        }
    }

    /// <summary>系统旁白（TASK130-A5 — hook systemMessage）— 交互模式 dim 行打印；
    /// NDJSON 模式投影为 <c>system/hook_system_message</c>（基准侧该内容走 attachment，SDK 无 attachment 通道，
    /// 用同名子类型承载 <c>content</c>）。</summary>
    public void OnSystemNotice(string message) {
        if (string.IsNullOrEmpty(message)) {
            return;
        }

        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkHookSystemMessage.Create(_session.SessionId, message));
            return;
        }

        using var _ = TerminalHelper.SetColor(ConsoleColor.DarkGray);
        TerminalHelper.WriteLine(message);
    }

    /// <summary>文件持久化 — NDJSON 模式输出 SdkFilesPersistedMessage</summary>
    public void OnFilesPersisted(System.Collections.Generic.List<JoinCode.Abstractions.Interfaces.PersistedFileInfo>? files = null, System.Collections.Generic.List<JoinCode.Abstractions.Interfaces.FailedPersistedFileInfo>? failed = null) {
        if (_agentMode) {
            EnsureSystemInit();
            var msg = Cli.Output.SdkFilesPersistedMessage.Create(_session.SessionId) with {
                Files = files?.Select(f => new Cli.Output.SdkPersistedFile { Filename = f.Filename, FileId = f.FileId }).ToList() ?? [],
                Failed = failed?.Select(f => new Cli.Output.SdkFailedFile { Filename = f.Filename, Error = f.Error }).ToList() ?? [],
            };
            WriteSdkJson(msg);
        }
    }

    /// <summary>引导完成 — NDJSON 模式输出 SdkElicitationCompleteMessage</summary>
    public void OnElicitationComplete(string mcpServerName, string elicitationId) {
        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkElicitationCompleteMessage.Create(_session.SessionId, mcpServerName, elicitationId));
        }
    }

    /// <summary>提示建议 — NDJSON 模式输出 SdkPromptSuggestionMessage</summary>
    public void OnPromptSuggestion(string suggestion) {
        if (_agentMode) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkPromptSuggestionMessage.Create(_session.SessionId, suggestion));
        }
    }

    /// <summary>流式事件透传 — --include-partial-messages 启用时输出 SdkStreamEventMessage</summary>
    public void OnStreamEvent(System.Text.Json.JsonElement eventJson, ToolUseId? parentToolUseId = null) {
        if (_agentMode && _session.IncludePartialMessages) {
            EnsureSystemInit();
            WriteSdkJson(Cli.Output.SdkStreamEventMessage.Create(_session.SessionId, eventJson, parentToolUseId));
        }
    }

    /// <summary>确保 system/init 消息已发送（首次事件时发送）</summary>
    private void EnsureSystemInit() {
        if (_session.SystemInitSent) return;
        _session.SystemInitSent = true;
        _session.SessionId ??= SessionId.From(System.Guid.NewGuid().ToString("N"));
        WriteSdkJson(Cli.Output.SdkSystemInitMessage.Create(_session.SessionId) with {
            ClaudeCodeVersion = _session.Version ?? System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? string.Empty,
            Cwd = System.IO.Directory.GetCurrentDirectory(),
            Model = _session.Model ?? System.Environment.GetEnvironmentVariable(JccEnvVar.ModelId.ToValue()) ?? "unknown",
            Tools = _session.Tools.Count > 0 ? new System.Collections.Generic.List<string>(_session.Tools) : [],
            McpServers = _session.McpServers.Count > 0 ? new System.Collections.Generic.List<Cli.Output.SdkMcpServer>(_session.McpServers) : [],
            PermissionMode = System.Environment.GetEnvironmentVariable(JccEnvVar.PermissionMode.ToValue()) ?? Cli.Output.SdkProtocolDefaults.PermissionModeDefault,
            Skills = _session.Skills.Count > 0 ? new System.Collections.Generic.List<string>(_session.Skills) : [],
            Agents = _session.Agents.Count > 0 ? new System.Collections.Generic.List<string>(_session.Agents) : [],
            ApiKeySource = _session.ApiKeySource,
            Betas = _session.Betas.Count > 0 ? new System.Collections.Generic.List<string>(_session.Betas) : [],
            SlashCommands = _session.SlashCommands.Count > 0 ? new System.Collections.Generic.List<string>(_session.SlashCommands) : [],
            OutputStyle = _session.OutputStyle,
            Plugins = _session.Plugins.Count > 0 ? new System.Collections.Generic.List<Cli.Output.SdkPlugin>(_session.Plugins) : [],
            FastModeState = _session.FastModeState,
        });
    }

    /// <summary>Flush 累积的 assistant 消息（如果有 content blocks），合并相邻同类型 block</summary>
    private void FlushAssistant() {
        if (_pending.Blocks.Count == 0) return;
        var merged = MergeAdjacentBlocks(_pending.Blocks);
        WriteSdkJson(Cli.Output.SdkAssistantMessage.Create(new Cli.Output.SdkMessageBody {
            Role = "assistant",
            Content = merged
        }, _session.SessionId) with {
            ParentToolUseId = null,
        });
        _pending.Blocks.Clear();
    }

    /// <summary>Flush 累积的 tool_result 作为单个 user 消息（对齐基准 — 多 tool_result 合并到同一 user 消息）</summary>
    private void FlushToolResults() {
        if (_pending.ToolResults.Count == 0) return;
        WriteSdkJson(Cli.Output.SdkUserMessage.Create(new Cli.Output.SdkMessageBody {
            Role = "user",
            Content = _pending.ToolResults.Cast<Cli.Output.SdkContentBlock>().ToList()
        }, _session.SessionId));
        _pending.ToolResults.Clear();
    }

    /// <summary>Flush pending tool calls（先 assistant[tool_use...] 再 user[tool_result...]），在非工具事件时调用</summary>
    private void FlushPendingToolCalls() {
        if (_pending.ToolResults.Count == 0) return;
        FlushAssistant();
        FlushToolResults();
    }

    /// <summary>合并相邻同类型 block（text+text→text, thinking+thinking→thinking）</summary>
    private static System.Collections.Generic.List<Cli.Output.SdkContentBlock> MergeAdjacentBlocks(
        System.Collections.Generic.List<Cli.Output.SdkContentBlock> blocks) {
        var result = new System.Collections.Generic.List<Cli.Output.SdkContentBlock>(blocks.Count);
        foreach (var block in blocks) {
            if (result.Count > 0 && block is Cli.Output.SdkTextBlock text && result[^1] is Cli.Output.SdkTextBlock prevText) {
                result[^1] = new Cli.Output.SdkTextBlock { Text = prevText.Text + text.Text };
            } else if (result.Count > 0 && block is Cli.Output.SdkThinkingBlock thinking && result[^1] is Cli.Output.SdkThinkingBlock prevThinking) {
                result[^1] = new Cli.Output.SdkThinkingBlock { Thinking = prevThinking.Thinking + thinking.Thinking };
            } else {
                result.Add(block);
            }
        }
        return result;
    }

    /// <summary>将工具参数 JSON 字符串解析为 JsonElement，使序列化输出 JSON 对象而非字符串</summary>
    private static System.Text.Json.JsonElement ParseInputToJsonElement(string? json) {
        using var doc = System.Text.Json.JsonDocument.Parse(string.IsNullOrEmpty(json) ? "{}" : json);
        return doc.RootElement.Clone();
    }

    /// <summary>当前查询身份（ADR 0165 / TASK137）— 回合作用域外（system/init 握手等）返回 null，
    /// 序列化时 WhenWritingNull 不写字段，旧消费方零影响。</summary>
    private static QueryId? CurrentQueryId() => Core.Context.ChatQueryScope.CurrentOrNull?.QueryId;

    /// <summary>写入 SDK JSON 消息到 stdout（ADR 0165 / TASK137 — 逐条打查询身份）</summary>
    private void WriteSdkJson<T>(T message) where T : Cli.Output.SdkMessageBase {
        var stamped = CurrentQueryId() is { } queryId ? message with { QueryId = queryId } : message;
        var json = RelaxedJsonSerializer.Serialize(stamped, _jsonContext);
        Console.WriteLine(json);
        if (Console.IsOutputRedirected) Console.Out.Flush();
    }
}