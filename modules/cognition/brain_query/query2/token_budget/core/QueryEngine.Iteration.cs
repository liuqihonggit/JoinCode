namespace Core.Query;

public sealed partial class QueryEngine {

    private async Task<QueryIterationResult> ExecuteIterationInternalAsync(
        QueryMiddlewareContext context,
        CancellationToken cancellationToken) {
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

        var chatCompletionService = _kernel.GetChatCompletionService();
        var responseBuilder = new StringBuilder();
        var pendingToolCalls = new List<ToolCallRequest>();
        var inputTokens = 0;
        var outputTokens = 0;
        JoinCode.Abstractions.LLM.Chat.TokenUsage? streamUsage = null;
        var lastFinishReason = (string?)null;
        string? streamModelId = null;

        // TASK103 #46 — duration_api_ms 必须是 LLM API 调用累计耗时，不是整轮查询墙上时间。
        // try/finally 保证提前 return（工具调用分支）与取消路径都计入本轮 API 耗时。
        var apiStopwatch = Stopwatch.StartNew();
        try {
        await foreach (var streamChunk in chatCompletionService.GetStreamEventContentsAsync(
            context.ChatHistory, executionSettings, _kernel, cancellationToken)) {
            cancellationToken.ThrowIfCancellationRequested();
            var content = streamChunk.Content ?? string.Empty;

            streamModelId ??= streamChunk.ModelId;

            if (streamChunk.Metadata?.TryGetValue("FinishReason", out var frEl) == true && frEl.ValueKind == JsonValueKind.String) {
                var fr = frEl.GetString();
                if (!string.IsNullOrEmpty(fr)) lastFinishReason = fr;
            }

            // 检查工具调用 — 统一读 AllToolCalls 数组（含0~N个工具调用）
            if (streamChunk.Metadata?.TryGetValue("AllToolCalls", out var allEl) == true &&
                allEl.ValueKind == JsonValueKind.Array &&
                allEl.GetArrayLength() > 0) {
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

                    pendingToolCalls.Add(new ToolCallRequest {
                        ToolName = repairedName,
                        ToolCallId = id,
                        RawArguments = arguments,
                        Arguments = ExtractArguments(streamChunk.Metadata, arguments)
                    });
                }
            }

            // 累积内容并立即上屏 — 区分 thinking/reasoning_content 与普通 text；
            // TASK103 流式对齐：边收边发（旧实现整轮聚合后一次性入队，GUI 时间差≈0）
            if (!string.IsNullOrEmpty(content)) {
                var isThinking = streamChunk.Metadata?.ContainsKey("thinking_content") == true
                    || streamChunk.Metadata?.ContainsKey("reasoning_content") == true;
                context.HasEmittedStreamContent = true;
                if (isThinking) {
                    context.PublishOutput(new QueryStreamChunk {
                        Type = AgentStreamChunkType.Thinking,
                        Content = content
                    });
                } else {
                    responseBuilder.Append(content);
                    context.PublishOutput(new QueryStreamChunk {
                        Type = AgentStreamChunkType.Content,
                        Content = content
                    });
                }
            }

            // 追踪 Token 使用量 — 消费 provider 统一约定 metadata["Usage"]（TokenUsage JSON，OpenAI/Anthropic 双侧一致）；
            // 旧 InputTokens/OutputTokens 平铺 key 为孤儿读法（全仓无生产者）已删除（TASK063 P7 根因修复）
            if (streamChunk.Metadata?.TryGetValue("Usage", out var usageEl) == true &&
                usageEl.ValueKind == JsonValueKind.Object) {
                try {
                    if (JsonSerializer.Deserialize<JoinCode.Abstractions.LLM.Chat.TokenUsage>(usageEl, Core.Query.QueryJsonContext.Default.TokenUsage) is { } tokenUsage) {
                        inputTokens = tokenUsage.PromptTokens;
                        outputTokens = tokenUsage.CompletionTokens;
                        streamUsage = tokenUsage;
                    }
                } catch (JsonException ex) {
                    _logger?.LogWarning(ex, "[QueryEngine] Usage metadata 反序列化失败，跳过");
                }
            }
        }
        } finally {
            apiStopwatch.Stop();
            context.ApiDurationMs += apiStopwatch.ElapsedMilliseconds;
        }

        // 协议层未识别工具调用 → 文本 fallback 解析（DSML/antml 等）
        if (pendingToolCalls.Count == 0) {
            var fallback = ApplyTextToolCallFallback(responseBuilder, context);
            if (fallback.RequestsAnotherTurn) {
                return new QueryIterationResult {
                    RequestsAnotherTurn = true,
                    InputTokens = inputTokens,
                    OutputTokens = outputTokens,
                    Usage = streamUsage,
                    FinishReason = lastFinishReason,
                    ModelId = streamModelId ?? context.Options?.ModelId
                };
            }
            pendingToolCalls.AddRange(fallback.Calls);
        }

        if (pendingToolCalls.Count == 0) {
            var finalContent = responseBuilder.ToString();
            if (!string.IsNullOrEmpty(finalContent)) {
                context.ChatHistory.AddAssistantMessage(finalContent);
            }

            return new QueryIterationResult {
                Content = finalContent,
                InputTokens = inputTokens,
                OutputTokens = outputTokens,
                Usage = streamUsage,
                FinishReason = lastFinishReason,
                ModelId = streamModelId ?? context.Options?.ModelId
            };
        }

        // 执行工具调用
        foreach (var tc in pendingToolCalls) {
            _logger?.LogInformation("[QueryEngine] 执行工具调用 #{Num}: {ToolName}", context.TotalToolCalls + 1, tc.ToolName);
        }

        return new QueryIterationResult {
            ToolCalls = pendingToolCalls,
            Content = responseBuilder.ToString(),
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            Usage = streamUsage,
            FinishReason = lastFinishReason,
            ModelId = streamModelId ?? context.Options?.ModelId
        };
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

            var calls = parsed.ToolCalls
                .Select(call => new ToolCallRequest {
                    ToolName = call.Name,
                    ToolCallId = call.Id,
                    RawArguments = call.Arguments,
                    Arguments = JsonArgumentParser.Parse(call.Arguments)
                })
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
