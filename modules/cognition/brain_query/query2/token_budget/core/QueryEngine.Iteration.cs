namespace Core.Query;

public sealed partial class QueryEngine {

    private async Task<QueryIterationResult> ExecuteIterationInternalAsync(
        QueryMiddlewareContext context,
        CancellationToken cancellationToken) {
        var executionSettings = BuildIterationExecutionSettings(context);
        var state = new IterationStreamState();

        // TASK103 #46 — duration_api_ms 必须是 LLM API 调用累计耗时，不是整轮查询墙上时间。
        // try/finally 保证提前 return（工具调用分支）与取消路径都计入本轮 API 耗时。
        var apiStopwatch = Stopwatch.StartNew();
        try {
            await CollectIterationStreamAsync(context, executionSettings, state, cancellationToken).ConfigureAwait(false);
        } finally {
            apiStopwatch.Stop();
            context.ApiDurationMs += apiStopwatch.ElapsedMilliseconds;
        }

        // 协议层未识别工具调用 → 文本 fallback 解析（DSML/antml 等）
        if (state.PendingToolCalls.Count == 0) {
            var fallback = ApplyTextToolCallFallback(state.ResponseBuilder, context);
            if (fallback.RequestsAnotherTurn) {
                return BuildTurnIterationResult(context, state, requestsAnotherTurn: true);
            }
            state.PendingToolCalls.AddRange(fallback.Calls);
        }

        if (state.PendingToolCalls.Count == 0) {
            var finalContent = state.ResponseBuilder.ToString();
            if (!string.IsNullOrEmpty(finalContent)) {
                context.ChatHistory.AddAssistantMessage(finalContent);
            }
            return BuildContentIterationResult(context, state, finalContent);
        }

        LogPendingToolCalls(context, state.PendingToolCalls);
        return BuildToolCallIterationResult(context, state);
    }

    private ChatOptions BuildIterationExecutionSettings(QueryMiddlewareContext context) {
        var parameters = new LlmParameters {
            Temperature = _config.Temperature,
            MaxTokens = _config.MaxTokens,
            TopP = _config.TopP
        };
        var executionSettings = parameters.ToExecutionSettings(ToolChoice.AutoInvoke);
        // TASK103：ChatService 灰度后端透传原聊天执行设置（温度/思考/延迟工具等），
        // 随后仍允许 QueryOptions 的显式 effort/model 覆盖。
        executionSettings = ApplyExecutionOverrides(executionSettings, context.Options?.ExecutionOverrides);
        // TASK152：非交互路径（-p / SDK）不经过 ChatService 的 ChatOptionsFactory，
        // 执行设置（快速模式 / effort）只能从 IExecutionSettingsProvider 直接取。
        // 放在显式 QueryOptions 覆盖之前 —— 每轮请求指定的 effort/model 仍然优先。
        executionSettings = MergeProviderExecutionSettings(executionSettings, ResolveExecutionSettingsProvider());

        // 对齐 TS executeForkedSkill: 传递 effort 给子智能体
        // 如果 QueryOptions 指定了 EffortLevel，覆盖默认值
        if (context.Options?.EffortLevel is { } effortLevel) {
            executionSettings = CloneExecutionSettings(executionSettings, effortLevel: effortLevel);
        }
        // 对齐 Reasonix Coordinator: 双模型分离 — 按请求指定模型
        if (!string.IsNullOrEmpty(context.Options?.ModelId)) {
            executionSettings = CloneExecutionSettings(executionSettings, modelId: context.Options.ModelId);
        }
        return executionSettings;
    }

    private async Task CollectIterationStreamAsync(
        QueryMiddlewareContext context,
        ChatOptions executionSettings,
        IterationStreamState state,
        CancellationToken cancellationToken) {
        var chatCompletionService = _kernel.GetChatCompletionService();
        await foreach (var streamChunk in chatCompletionService.GetStreamEventContentsAsync(
            context.ChatHistory, executionSettings, _kernel, cancellationToken)) {
            cancellationToken.ThrowIfCancellationRequested();
            state.ModelId ??= streamChunk.ModelId;
            UpdateStreamFinishReason(streamChunk, state);
            CollectStreamToolCalls(streamChunk, state);
            HandleStreamContent(streamChunk, context, state);
            UpdateStreamUsage(streamChunk, state);
        }
        var tail = state.ProtocolFilter.Flush();
        if (!string.IsNullOrEmpty(tail)) {
            context.PublishOutput(new QueryStreamChunk {
                Type = AgentStreamChunkType.Content,
                Content = tail
            });
        }
    }

    private static void UpdateStreamFinishReason(JoinCode.Abstractions.LLM.Chat.StreamEvent streamChunk, IterationStreamState state) {
        if (streamChunk.Metadata?.TryGetValue("FinishReason", out var frEl) == true && frEl.ValueKind == JsonValueKind.String) {
            var fr = frEl.GetString();
            if (!string.IsNullOrEmpty(fr)) state.FinishReason = fr;
        }
    }

    private void CollectStreamToolCalls(JoinCode.Abstractions.LLM.Chat.StreamEvent streamChunk, IterationStreamState state) {
        // 检查工具调用 — 统一读 AllToolCalls 数组（含0~N个工具调用）
        if (streamChunk.Metadata?.TryGetValue("AllToolCalls", out var allEl) != true ||
            allEl.ValueKind != JsonValueKind.Array ||
            allEl.GetArrayLength() <= 0) {
            return;
        }
        foreach (var item in allEl.EnumerateArray()) {
            string? id = null;
            string? name = null;
            var arguments = "{}";
            if (item.TryGetProperty("Id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                id = idProp.GetString();
            if (item.TryGetProperty("Name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                name = nameProp.GetString();
            if (item.TryGetProperty("Arguments", out var argsProp) && argsProp.ValueKind == JsonValueKind.String)
                arguments = argsProp.GetString() ?? "{}";
            if (string.IsNullOrWhiteSpace(arguments)) arguments = "{}";
            if (string.IsNullOrWhiteSpace(name)) continue;

            var repairedName = LlmJsonHelper.RepairToolName(name, _logger);
            if (string.IsNullOrEmpty(repairedName)) continue;
            // 外部协议边界：LLM 流式 JSON 里的工具名先宽松修复，再按 ToolName 格式校验；
            // 格式非法时跳过该调用，绝不让不合法工具名把回退流程击穿（与旧空名 skip 语义一致）。
            if (!ToolName.TryParse(repairedName, out var toolName)) continue;
            state.PendingToolCalls.Add(new ToolCallRequest {
                ToolName = toolName,
                ToolCallId = ToolCallId.From(id),
                RawArguments = arguments,
                Arguments = ExtractArguments(streamChunk.Metadata, arguments)
            });
        }
    }

    private static void HandleStreamContent(JoinCode.Abstractions.LLM.Chat.StreamEvent streamChunk, QueryMiddlewareContext context, IterationStreamState state) {
        var content = streamChunk.Content ?? string.Empty;
        if (string.IsNullOrEmpty(content)) {
            return;
        }
        // 累积内容并立即上屏 — 区分 thinking/reasoning_content 与普通 text；
        // TASK103 流式对齐：边收边发（旧实现整轮聚合后一次性入队，GUI 时间差≈0）
        var isThinking = streamChunk.Metadata?.ContainsKey("thinking_content") == true
            || streamChunk.Metadata?.ContainsKey("reasoning_content") == true;
        context.HasEmittedStreamContent = true;
        if (isThinking) {
            context.PublishOutput(new QueryStreamChunk {
                Type = AgentStreamChunkType.Thinking,
                Content = content
            });
        } else {
            state.ResponseBuilder.Append(content);
            var visible = state.ProtocolFilter.Append(content);
            if (!string.IsNullOrEmpty(visible)) {
                context.PublishOutput(new QueryStreamChunk {
                    Type = AgentStreamChunkType.Content,
                    Content = visible
                });
            }
        }
    }

    private void UpdateStreamUsage(JoinCode.Abstractions.LLM.Chat.StreamEvent streamChunk, IterationStreamState state) {
        // 追踪 Token 使用量 — 消费 provider 统一约定 metadata["Usage"]（TokenUsage JSON，OpenAI/Anthropic 双侧一致）
        if (streamChunk.Metadata?.TryGetValue("Usage", out var usageEl) != true ||
            usageEl.ValueKind != JsonValueKind.Object) {
            return;
        }
        try {
            if (JsonSerializer.Deserialize<JoinCode.Abstractions.LLM.Chat.TokenUsage>(usageEl, Core.Query.QueryJsonContext.Default.TokenUsage) is { } tokenUsage) {
                state.InputTokens = tokenUsage.PromptTokens;
                state.OutputTokens = tokenUsage.CompletionTokens;
                state.Usage = tokenUsage;
            }
        } catch (JsonException ex) {
            _logger?.LogWarning(ex, "[QueryEngine] Usage metadata 反序列化失败，跳过");
        }
    }

    private void LogPendingToolCalls(QueryMiddlewareContext context, List<ToolCallRequest> pendingToolCalls) {
        foreach (var tc in pendingToolCalls) {
            _logger?.LogInformation("[QueryEngine] 执行工具调用 #{Num}: {ToolName}", context.TotalToolCalls + 1, tc.ToolName);
        }
    }

    private QueryIterationResult BuildTurnIterationResult(QueryMiddlewareContext context, IterationStreamState state, bool requestsAnotherTurn) {
        return new QueryIterationResult {
            RequestsAnotherTurn = requestsAnotherTurn,
            InputTokens = state.InputTokens,
            OutputTokens = state.OutputTokens,
            Usage = state.Usage,
            FinishReason = state.FinishReason,
            ModelId = state.ModelId ?? context.Options?.ModelId
        };
    }

    private QueryIterationResult BuildContentIterationResult(QueryMiddlewareContext context, IterationStreamState state, string finalContent) {
        return new QueryIterationResult {
            Content = finalContent,
            InputTokens = state.InputTokens,
            OutputTokens = state.OutputTokens,
            Usage = state.Usage,
            FinishReason = state.FinishReason,
            ModelId = state.ModelId ?? context.Options?.ModelId
        };
    }

    private QueryIterationResult BuildToolCallIterationResult(QueryMiddlewareContext context, IterationStreamState state) {
        return new QueryIterationResult {
            ToolCalls = state.PendingToolCalls,
            Content = state.ResponseBuilder.ToString(),
            InputTokens = state.InputTokens,
            OutputTokens = state.OutputTokens,
            Usage = state.Usage,
            FinishReason = state.FinishReason,
            ModelId = state.ModelId ?? context.Options?.ModelId
        };
    }

    private sealed class IterationStreamState {
        internal SituationIntentProtocolFilter ProtocolFilter { get; } = new(
            JccFeatureFlags.PerceptionEnabled && JccFeatureFlags.SituationPerceptionEnabled,
            JccFeatureFlags.PerceptionEnabled && JccFeatureFlags.PerceptionRecommendationsEnabled);
        internal StringBuilder ResponseBuilder { get; } = new();
        internal List<ToolCallRequest> PendingToolCalls { get; } = [];
        internal int InputTokens;
        internal int OutputTokens;
        internal JoinCode.Abstractions.LLM.Chat.TokenUsage? Usage;
        internal string? FinishReason;
        internal string? ModelId;
    }

    /// <summary>文本 fallback 解析结果 — 解析出的调用或"已注入纠正提示、需要再来一轮"。</summary>
    private readonly record struct FallbackParseOutcome(List<ToolCallRequest> Calls, bool RequestsAnotherTurn);

    /// <summary>
    /// 协议层无工具调用时尝试文本 fallback — 解析成功则转换为工具调用；
    /// 解析失败且含可疑 XML 标签时注入纠正提示（超上限强制结束），防止循环静默中断。
    /// </summary>
    /// <param name="responseBuilder">累积的响应文本（解析成功后替换为剩余纯文本）。</param>
    /// <param name="context">查询上下文。</param>
    /// <returns>fallback 结果。</returns>
    private FallbackParseOutcome ApplyTextToolCallFallback(StringBuilder responseBuilder, QueryMiddlewareContext context) {
        var parser = _serviceProvider?.GetService<ITextToolCallFallbackParser>();
        var content = responseBuilder.ToString();
        var parsed = parser?.TryParse(content);
        if (parsed is not null && parsed.ToolCalls.Count > 0) {
            context.ConsecutiveMalformedOutput = 0;
            Diag.WriteLine($"[XML-FALLBACK] 文本工具调用解析成功: {parsed.ToolCalls.Count} 个");
            responseBuilder.Clear();
            if (!string.IsNullOrWhiteSpace(parsed.RemainingText))
                responseBuilder.Append(parsed.RemainingText);

            // 文本 fallback 解析出的工具名同样来自外部文本边界：按 ToolName 格式宽松转换，
            // 非法名跳过（不抛异常），其余照常进入既有执行流程。
            var calls = parsed.ToolCalls
                .Select(call => ToolName.TryParse(call.Name, out var toolName)
                    ? new ToolCallRequest {
                        ToolName = toolName,
                        ToolCallId = ToolCallId.From(call.Id),
                        RawArguments = call.Arguments,
                        Arguments = JsonArgumentParser.Parse(call.Arguments)
                    }
                    : null)
                .OfType<ToolCallRequest>()
                .ToList();
            return new FallbackParseOutcome(calls, false);
        }

        if (!OutputInterventionPrompts.ContainsSuspiciousXmlTags(content)) {
            context.ConsecutiveMalformedOutput = 0;
            return new FallbackParseOutcome([], false);
        }

        context.ConsecutiveMalformedOutput++;
        Diag.WriteLine($"[XML-FALLBACK] 可疑标签未能解析: {context.ConsecutiveMalformedOutput}/{OutputInterventionPrompts.MaxConsecutiveMalformed}");
        if (context.ConsecutiveMalformedOutput > OutputInterventionPrompts.MaxConsecutiveMalformed) {
            context.PublishOutput(new QueryStreamChunk {
                Type = AgentStreamChunkType.Content,
                Content = $"⚠ 模型连续{OutputInterventionPrompts.MaxConsecutiveMalformed}次输出异常格式，本轮对话已结束。"
            });
            context.ConsecutiveMalformedOutput = 0;
            return new FallbackParseOutcome([], false);
        }

        context.ChatHistory.AddUserMessage(
            OutputInterventionPrompts.BuildMalformedXmlPrompt(context.ConsecutiveMalformedOutput));
        return new FallbackParseOutcome([], true);
    }
}
