namespace MockAiResponder;

/// <summary>
/// 意图匹配器 — 解析 jcc 请求，按用户消息内容生成模拟 AI 响应。
/// 支持 OpenAI（流式+非流式）和 Anthropic（非流式）协议。
/// </summary>
internal static partial class IntentMatcher {
    private static readonly JsonSerializerOptions JsonOpts = new() {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>根据请求体生成注入响应</summary>
    public static (InjectDto Response, string Description) Generate(string requestBody) {
        using var doc = JsonDocument.Parse(requestBody);
        var root = doc.RootElement;

        var isStream = root.TryGetProperty("stream", out var s) && s.ValueKind == JsonValueKind.True;
        var protocol = root.TryGetProperty("input", out _) ? "responses"
                     : root.TryGetProperty("system", out _) ? "anthropic"
                     : "openai";

        var userMessage = ExtractLastUserMessage(root);
        var toolResultCount = CountToolResultMessages(root);

        if (toolResultCount == 0) {
            var earlyReturn = HandleNoToolResult(root, userMessage, protocol, isStream);
            if (earlyReturn is not null) return earlyReturn.Value;
        }

        if (toolResultCount > 0) {
            var m4Check = CheckM4ToolCallId(root, userMessage, toolResultCount, protocol, isStream);
            if (m4Check is not null) return m4Check.Value;

            var (nextToolCall, nextDesc) = MatchNextToolCallIntent(userMessage, toolResultCount);
            if (nextToolCall is not null && protocol == "openai" && isStream) {
                return (new InjectDto { IsStream = true, ContentType = "text/event-stream", StreamChunks = BuildOpenAiToolCallStreamChunks([nextToolCall]) }, $"{nextDesc} [stream]");
            }
            if (nextToolCall is not null) {
                return (new InjectDto { Body = BuildOpenAiToolCallResponse([nextToolCall]) }, nextDesc);
            }

            var lowerFinal = userMessage.ToLowerInvariant();
            var isC20 = lowerFinal.Contains("c20\n") || lowerFinal.Contains("tool then empty");
            var finalReply = isC20 ? "" : "工具执行完毕。这是模拟 AI 的最终回应。";
            var finalDesc = isC20 ? "C20: 工具结果→空 content" : "工具结果→最终回应";
            if (protocol == "anthropic") {
                return (new InjectDto { Body = BuildAnthropicResponse(finalReply) }, $"{finalDesc} [anthropic]");
            }
            if (isStream) {
                return (new InjectDto { IsStream = true, ContentType = "text/event-stream", StreamChunks = BuildOpenAiStreamChunks(finalReply) }, $"{finalDesc} [stream]");
            }
            return (new InjectDto { Body = BuildOpenAiResponse(finalReply) }, finalDesc);
        }

        var (replyText, desc) = MatchIntent(userMessage);

        if (protocol == "anthropic") {
            var body = BuildAnthropicResponse(replyText);
            return (new InjectDto { Body = body }, $"{desc} [anthropic]");
        }

        if (isStream) {
            var chunks = BuildOpenAiStreamChunks(replyText);
            if (userMessage.ToLowerInvariant().Contains("l4") || userMessage.ToLowerInvariant().Contains("stream interrupt") || userMessage.ToLowerInvariant().Contains("流式中断")) {
                chunks.RemoveAt(chunks.Count - 1);
                chunks.RemoveAt(chunks.Count - 1);
                return (new InjectDto { IsStream = true, ContentType = "text/event-stream", StreamChunks = chunks }, $"{desc} [stream, L4 中断无DONE]");
            }
            return (new InjectDto { IsStream = true, ContentType = "text/event-stream", StreamChunks = chunks }, $"{desc} [stream]");
        }
        var nonStreamBody = BuildOpenAiResponse(replyText);
        return (new InjectDto { Body = nonStreamBody }, desc);
    }

    /// <summary>提取最后一条 user 消息（供日志显示）</summary>
    public static string ExtractLastUserMessage(string requestBody) {
        try {
            using var doc = JsonDocument.Parse(requestBody);
            return ExtractLastUserMessage(doc.RootElement);
        } catch {
            return "";
        }
    }

    private static string ExtractLastUserMessage(JsonElement root) {
        string? ExtractFrom(JsonElement arr) {
            string? last = null;
            foreach (var msg in arr.EnumerateArray()) {
                var role = msg.TryGetProperty("role", out var r) ? r.GetString() : null;
                if (role == "user") {
                    var content = msg.TryGetProperty("content", out var c)
                        ? c.ValueKind == JsonValueKind.String ? c.GetString() : c.GetRawText()
                        : null;
                    if (content is not null) last = content;
                }
            }
            return last;
        }

        if (root.TryGetProperty("messages", out var messages)) return ExtractFrom(messages) ?? "";
        if (root.TryGetProperty("input", out var input)) return ExtractFrom(input) ?? "";
        return "";
    }

    private static (string Reply, string Description) MatchIntent(string userMessage) {
        var lower = userMessage.ToLowerInvariant();
        if (lower.Contains("你好") || lower.Contains("hello") || lower.Contains("hi")) {
            return ("你好！我是 MockServer 模拟 AI。你可以跟我聊天，我会回应你。试试说\"写个函数\"或\"解释什么\"。", "问候");
        }
        if (lower.Contains("写") || lower.Contains("code") || lower.Contains("函数") || lower.Contains("function")) {
            return ("好的，这是一个示例函数：\n\n```csharp\npublic static int Add(int a, int b) => a + b;\n```\n\n调用方式：`Add(1, 2)` 返回 `3`。", "代码示例");
        }
        if (lower.Contains("工具") || lower.Contains("tool")) {
            return ("我支持工具调用。但当前是模拟模式，不会真正执行工具。你可以继续对话。", "工具说明");
        }
        if (lower.Contains("解释") || lower.Contains("explain") || lower.Contains("什么")) {
            return ($"关于\"{userMessage}\"：这是一个模拟回应。真实 AI 会给你详细解释。当前用于调试 jcc 对话流程。", "解释");
        }
        if (lower.Contains("unicode") || lower.Contains("emoji") || lower.Contains("h4_unicode\n")) {
            return ("Unicode 测试：中文 日本語 한국어 العربية \U0001F600 \U0001F680 \u2764\uFE0F \u00A9 \u2122 ✅❌⚡", "H4: Unicode/Emoji");
        }
        if (lower.Contains("超长") || lower.Contains("long response") || lower.Contains("j1")) {
            var sb = new StringBuilder("J1 超长响应测试开始\n");
            for (var i = 0; i < 100; i++)
                sb.AppendLine($"行 {i + 1}: 这是一段重复的测试文本，用于验证 jcc 对超长响应的处理能力。编号 {i + 1}。");
            sb.AppendLine("超长响应测试结束。");
            return (sb.ToString(), "J1: 超长响应");
        }
        if (string.IsNullOrWhiteSpace(userMessage)) {
            return ("（收到空消息）", "空消息");
        }
        return ($"你说的是\"{userMessage}\"。我收到了。这是模拟回应。", "回声");
    }

    /// <summary>统计 tool 角色消息数量（工具执行结果回传次数）</summary>
    private static int CountToolResultMessages(JsonElement root) {
        if (!root.TryGetProperty("messages", out var messages))
            return 0;
        var count = 0;
        foreach (var msg in messages.EnumerateArray()) {
            if (msg.TryGetProperty("role", out var r) && r.GetString() == "tool")
                count++;
        }
        return count;
    }

    /// <summary>提取前一条 assistant 消息内容（非空、非工具调用），用于多轮对话记忆测试</summary>
    private static string? ExtractPreviousAssistantMessage(JsonElement root) {
        if (!root.TryGetProperty("messages", out var messages))
            return null;
        string? last = null;
        foreach (var msg in messages.EnumerateArray()) {
            if (msg.TryGetProperty("role", out var r) && r.GetString() == "assistant") {
                var content = msg.TryGetProperty("content", out var c)
                    ? c.ValueKind == JsonValueKind.String ? c.GetString() : null
                    : null;
                if (!string.IsNullOrEmpty(content)) last = content;
            }
        }
        return last;
    }

    /// <summary>M4: 检查 tool 消息的 tool_call_id 是否与 LLM 返回的 id 匹配</summary>
    private static (InjectDto Response, string Description)? CheckM4ToolCallId(JsonElement root, string userMessage, int toolResultCount, string protocol, bool isStream) {
        var lower = userMessage.ToLowerInvariant();
        if (!lower.Contains("m4") && !lower.Contains("id mismatch") && !lower.Contains("id不匹配"))
            return null;

        const string expectedId = "call_m4_fixed_id";
        var actualIds = ExtractToolCallIds(root);
        if (actualIds.Count == 0) return null;

        var actualId = actualIds[0];
        string reply;
        string desc;
        if (actualId == expectedId) {
            reply = "M4: tool_call_id 匹配正确，工具结果已正确关联。这是模拟 AI 的最终回应。";
            desc = $"M4: tool_call_id 匹配正确 (id={actualId})";
        } else {
            reply = $"M4: tool_call_id 不匹配！期望 {expectedId}，实际得到 {actualId}。这可能导致对话上下文断裂。";
            desc = $"M4: tool_call_id 不匹配 (期望={expectedId}, 实际={actualId})";
        }

        if (protocol == "anthropic") {
            return (new InjectDto { Body = BuildAnthropicResponse(reply) }, $"{desc} [anthropic]");
        }
        if (isStream) {
            return (new InjectDto { IsStream = true, ContentType = "text/event-stream", StreamChunks = BuildOpenAiStreamChunks(reply) }, $"{desc} [stream]");
        }
        return (new InjectDto { Body = BuildOpenAiResponse(reply) }, desc);
    }

    /// <summary>提取所有 tool 角色消息的 tool_call_id</summary>
    private static List<string> ExtractToolCallIds(JsonElement root) {
        var ids = new List<string>();
        if (!root.TryGetProperty("messages", out var messages))
            return ids;
        foreach (var msg in messages.EnumerateArray()) {
            if (msg.TryGetProperty("role", out var r) && r.GetString() == "tool") {
                if (msg.TryGetProperty("tool_call_id", out var idProp) && idProp.ValueKind == JsonValueKind.String) {
                    ids.Add(idProp.GetString() ?? "");
                }
            }
        }
        return ids;
    }

    /// <summary>多轮工具调用：根据已完成的工具结果数决定下一步</summary>
    private static (ToolCallDto? ToolCall, string Description) MatchNextToolCallIntent(string userMessage, int toolResultCount) {
        var lower = userMessage.ToLowerInvariant();
        var partResult = MatchNextToolCallIntentPart1(lower, toolResultCount) ?? MatchNextToolCallIntentPart2(lower, toolResultCount);
        if (partResult is not null) return partResult.Value;
        return (null, "");
    }
    private static (List<ToolCallDto>? ToolCalls, string Description) MatchToolCallIntent(string userMessage) {
        var lower = userMessage.ToLowerInvariant();
        var partResult = MatchToolCallIntentPart1(lower) ?? MatchToolCallIntentPart2(lower) ?? MatchToolCallIntentPart3(lower) ?? MatchToolCallIntentPart4(lower) ?? MatchToolCallIntentPart5(lower) ?? MatchToolCallIntentPart6(lower) ?? MatchToolCallIntentPart7(lower) ?? MatchToolCallIntentPart8(lower) ?? MatchToolCallIntentPart9(lower) ?? MatchToolCallIntentPart10(lower) ?? MatchToolCallIntentPart11(lower) ?? MatchToolCallIntentPart12(lower) ?? MatchToolCallIntentPart13(lower) ?? MatchToolCallIntentPart14(lower) ?? MatchToolCallIntentPart15(lower) ?? MatchToolCallIntentPart16(lower) ?? MatchToolCallIntentPart17(lower) ?? MatchToolCallIntentPart18(lower) ?? MatchToolCallIntentPart19(lower) ?? MatchToolCallIntentPart20(lower) ?? MatchToolCallIntentPart21(lower) ?? MatchToolCallIntentPart22(lower) ?? MatchToolCallIntentPart23(lower) ?? MatchToolCallIntentPart24(lower) ?? MatchToolCallIntentPart25(lower) ?? MatchToolCallIntentPart26(lower) ?? MatchToolCallIntentPart27(lower) ?? MatchToolCallIntentPart28(lower) ?? MatchToolCallIntentPart29(lower) ?? MatchToolCallIntentPart30(lower);
        return partResult ?? MatchOtherEdgeIntentsA(userMessage) ?? MatchOtherEdgeIntentsB(userMessage) ?? (null, "");
    }

    private static (List<ToolCallDto>? ToolCalls, string Description)? MatchOtherEdgeIntentsA(string userMessage) {
        var cResult = MatchEdgeCIntent(userMessage);
        if (cResult.ToolCalls is not null) return cResult;
        var eResult = MatchEdgeEIntent(userMessage);
        if (eResult.ToolCalls is not null) return eResult;
        var fResult = MatchEdgeFIntent(userMessage);
        if (fResult.ToolCalls is not null) return fResult;
        var gResult = MatchEdgeGIntent(userMessage);
        if (gResult.ToolCalls is not null) return gResult;
        var iResult = MatchEdgeIIntent(userMessage);
        if (iResult.ToolCalls is not null) return iResult;
        var xResult = MatchEdgeSxIntent(userMessage);
        if (xResult.ToolCalls is not null) return xResult;
        var yResult = MatchEdgeSyIntent(userMessage);
        return yResult.ToolCalls is not null ? yResult : null;
    }

    private static (List<ToolCallDto>? ToolCalls, string Description)? MatchOtherEdgeIntentsB(string userMessage) {
        var szResult = MatchEdgeSZIntent(userMessage);
        if (szResult.ToolCalls is not null) return szResult;
        var saaResult = MatchEdgeSAAIntent(userMessage);
        if (saaResult.ToolCalls is not null) return saaResult;
        var sbbResult = MatchEdgeSBBIntent(userMessage);
        if (sbbResult.ToolCalls is not null) return sbbResult;
        var sccResult = MatchEdgeSCCIntent(userMessage);
        if (sccResult.ToolCalls is not null) return sccResult;
        var sddResult = MatchEdgeSDDIntent(userMessage);
        if (sddResult.ToolCalls is not null) return sddResult;
        var seeResult = MatchEdgeSEEIntent(userMessage);
        if (seeResult.ToolCalls is not null) return seeResult;
        var sffResult = MatchEdgeSFFIntent(userMessage);
        if (sffResult.ToolCalls is not null) return sffResult;
        var sggResult = MatchEdgeSGGIntent(userMessage);
        return sggResult.ToolCalls is not null ? sggResult : null;
    }
    /// <summary>toolResultCount == 0 时的处理：工具调用优先，其次 M1 多轮对话记忆</summary>
    private static (InjectDto Response, string Description)? HandleNoToolResult(JsonElement root, string userMessage, string protocol, bool isStream) {
        var (toolCalls, toolDesc) = MatchToolCallIntent(userMessage);
        if (toolCalls is not null)
            return BuildToolCallResponse(toolCalls, toolDesc, userMessage, protocol, isStream);

        if (protocol == "openai" && isStream) {
            var dResult = MatchStreamingEdgeIntent(userMessage);
            if (dResult is not null)
                return dResult;
        }

        var hResult = MatchEdgeHIntent(userMessage, protocol, isStream);
        if (hResult is not null)
            return hResult;

        var prevAssistant = ExtractPreviousAssistantMessage(root);
        if (prevAssistant is null || prevAssistant.Length == 0) return null;

        var m1Reply = $"我记得你之前说了：{prevAssistant}";
        if (protocol == "anthropic")
            return (new InjectDto { Body = BuildAnthropicResponse(m1Reply) }, "M1: 多轮对话记忆 [anthropic]");
        if (isStream)
            return (new InjectDto { IsStream = true, ContentType = "text/event-stream", StreamChunks = BuildOpenAiStreamChunks(m1Reply) }, "M1: 多轮对话记忆 [stream]");
        return (new InjectDto { Body = BuildOpenAiResponse(m1Reply) }, "M1: 多轮对话记忆");
    }

    /// <summary>构建工具调用响应（含 S3 content 前缀 + U1 无 finish_reason 支持）</summary>
    private static (InjectDto Response, string Description) BuildToolCallResponse(List<ToolCallDto> toolCalls, string toolDesc, string userMessage, string protocol, bool isStream) {
        var lower = userMessage.ToLowerInvariant();
        var s3Content = lower.Contains("s3") || lower.Contains("content and tool") || lower.Contains("文本加工具")
            ? "我先分析一下，然后调用工具。" : null;
        if (protocol == "openai" && isStream) {
            var chunks = BuildS3StreamChunks(toolCalls, s3Content);
            if (lower.Contains("u1") || lower.Contains("no finish") || lower.Contains("无finish"))
                chunks.RemoveAt(chunks.Count - 2);
            return (new InjectDto { IsStream = true, ContentType = "text/event-stream", StreamChunks = chunks }, $"{toolDesc} [stream]");
        }
        return (new InjectDto { Body = BuildOpenAiToolCallResponse(toolCalls, s3Content) }, toolDesc);
    }

    /// <summary>S3: 构建带可选 content 前缀的 tool_call 流式 chunks</summary>
    private static List<string> BuildS3StreamChunks(List<ToolCallDto> toolCalls, string? content) {
        var chunks = BuildOpenAiToolCallStreamChunks(toolCalls);
        if (content is not null) {
            var contentChunks = BuildOpenAiStreamChunks(content);
            chunks.InsertRange(0, contentChunks.GetRange(0, contentChunks.Count - 2));
        }
        return chunks;
    }

    private static string BuildOpenAiToolCallResponse(List<ToolCallDto> toolCalls, string? content = null) {
        var resp = new OpenAiResponse {
            Id = $"chatcmpl-{Guid.NewGuid():N}"[..30],
            Choices = [new OpenAiChoice {
                Index = 0,
                Message = new OpenAiMessage { Content = content, ToolCalls = toolCalls },
                FinishReason = toolCalls.Count == 0 ? "stop" : "tool_calls"
            }]
        };
        return JsonSerializer.Serialize(resp, JsonOpts);
    }

    private static List<string> BuildOpenAiToolCallStreamChunks(List<ToolCallDto> toolCalls) {
        var id = $"chatcmpl-{Guid.NewGuid():N}"[..30];
        var chunks = new List<string>();

        if (toolCalls.Count == 0) {
            chunks.Add(SseLine(new StreamChunk { Id = id, Choices = [new StreamChoice { Index = 0, Delta = new StreamDelta { Role = "assistant" } }] }));
            chunks.Add(SseLine(new StreamChunk { Id = id, Choices = [new StreamChoice { Index = 0, Delta = new StreamDelta(), FinishReason = "stop" }] }));
            chunks.Add("data: [DONE]\n\n");
            return chunks;
        }

        chunks.Add(SseLine(new StreamChunk {
            Id = id,
            Choices = [new StreamChoice {
                Index = 0,
                Delta = new StreamDelta {
                    Role = "assistant",
                    ToolCalls = [new StreamToolCallDelta {
                        Index = 0,
                        Id = toolCalls[0].Id,
                        Type = "function",
                        Function = new StreamToolCallFunctionDelta { Name = toolCalls[0].Function.Name, Arguments = "" }
                    }]
                }
            }]
        }));

        chunks.Add(SseLine(new StreamChunk {
            Id = id,
            Choices = [new StreamChoice {
                Index = 0,
                Delta = new StreamDelta {
                    ToolCalls = [new StreamToolCallDelta {
                        Index = 0,
                        Function = new StreamToolCallFunctionDelta { Arguments = toolCalls[0].Function.Arguments }
                    }]
                }
            }]
        }));

        for (var i = 1; i < toolCalls.Count; i++) {
            chunks.Add(SseLine(new StreamChunk {
                Id = id,
                Choices = [new StreamChoice {
                    Index = 0,
                    Delta = new StreamDelta {
                        ToolCalls = [new StreamToolCallDelta {
                            Index = i,
                            Id = toolCalls[i].Id,
                            Type = "function",
                            Function = new StreamToolCallFunctionDelta { Name = toolCalls[i].Function.Name, Arguments = "" }
                        }]
                    }
                }]
            }));
            chunks.Add(SseLine(new StreamChunk {
                Id = id,
                Choices = [new StreamChoice {
                    Index = 0,
                    Delta = new StreamDelta {
                        ToolCalls = [new StreamToolCallDelta {
                            Index = i,
                            Function = new StreamToolCallFunctionDelta { Arguments = toolCalls[i].Function.Arguments }
                        }]
                    }
                }]
            }));
        }

        chunks.Add(SseLine(new StreamChunk { Id = id, Choices = [new StreamChoice { Index = 0, Delta = new StreamDelta(), FinishReason = "tool_calls" }] }));
        chunks.Add("data: [DONE]\n\n");

        return chunks;
    }

    private static List<string> BuildOpenAiToolCallStreamChunks(ToolCallDto toolCall) {
        var id = $"chatcmpl-{Guid.NewGuid():N}"[..30];
        var chunks = new List<string>();

        chunks.Add(SseLine(new StreamChunk {
            Id = id,
            Choices = [new StreamChoice {
                Index = 0,
                Delta = new StreamDelta {
                    Role = "assistant",
                    ToolCalls = [new StreamToolCallDelta {
                        Index = 0,
                        Id = toolCall.Id,
                        Type = "function",
                        Function = new StreamToolCallFunctionDelta { Name = toolCall.Function.Name, Arguments = "" }
                    }]
                }
            }]
        }));

        chunks.Add(SseLine(new StreamChunk {
            Id = id,
            Choices = [new StreamChoice {
                Index = 0,
                Delta = new StreamDelta {
                    ToolCalls = [new StreamToolCallDelta {
                        Index = 0,
                        Function = new StreamToolCallFunctionDelta { Arguments = toolCall.Function.Arguments }
                    }]
                }
            }]
        }));

        chunks.Add(SseLine(new StreamChunk {
            Id = id,
            Choices = [new StreamChoice { Index = 0, Delta = new StreamDelta(), FinishReason = "tool_calls" }]
        }));
        chunks.Add("data: [DONE]\n\n");

        return chunks;
    }

    private static string BuildOpenAiResponse(string content) {
        var resp = new OpenAiResponse {
            Id = $"chatcmpl-{Guid.NewGuid():N}"[..30],
            Choices = [new OpenAiChoice { Index = 0, Message = new OpenAiMessage { Content = content } }]
        };
        return JsonSerializer.Serialize(resp, JsonOpts);
    }

    private static List<string> BuildOpenAiStreamChunks(string content) {
        var id = $"chatcmpl-{Guid.NewGuid():N}"[..30];
        var chunks = new List<string>();

        chunks.Add(SseLine(new StreamChunk { Id = id, Choices = [new StreamChoice { Index = 0, Delta = new StreamDelta { Role = "assistant" } }] }));

        var lines = content.Split('\n');
        for (var i = 0; i < lines.Length; i++) {
            var line = i < lines.Length - 1 ? lines[i] + "\n" : lines[i];
            if (line.Length > 0) {
                chunks.Add(SseLine(new StreamChunk { Id = id, Choices = [new StreamChoice { Index = 0, Delta = new StreamDelta { Content = line } }] }));
            }
        }

        chunks.Add(SseLine(new StreamChunk { Id = id, Choices = [new StreamChoice { Index = 0, Delta = new StreamDelta(), FinishReason = "stop" }] }));
        chunks.Add("data: [DONE]\n\n");

        return chunks;
    }

    private static string SseLine(StreamChunk chunk) => $"data: {JsonSerializer.Serialize(chunk, JsonOpts)}\n\n";

    private static string BuildAnthropicResponse(string content) {
        var dto = new AnthropicResponse {
            Id = $"msg_{Guid.NewGuid():N}"[..24],
            Model = "mock-claude",
            Content = [new AnthropicContent { Text = content }]
        };
        return JsonSerializer.Serialize(dto, JsonOpts);
    }
}

internal sealed class AnthropicResponse {
    public string Id { get; set; } = "";
    public string Type { get; set; } = "message";
    public string Role { get; set; } = "assistant";
    public string Model { get; set; } = "";
    public List<AnthropicContent> Content { get; set; } = [];
    public string StopReason { get; set; } = "end_turn";
    public AnthropicUsage Usage { get; set; } = new();
}

internal sealed class AnthropicContent {
    public string Type { get; set; } = "text";
    public string Text { get; set; } = "";
}

internal sealed class AnthropicUsage {
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
}
