namespace Api.LLM.QueryServices.Anthropic;

public sealed partial class AnthropicQueryService {
    #region 请求构建

    private async Task<AnthropicMessagesRequest> CreateAnthropicRequest(
        MessageList chatHistory,
        ChatOptions? settings,
        bool stream,
        IChatClient? kernel) {
        var (systemBlocks, anthropicMessages) = ConvertToAnthropicMessages(chatHistory);

        var modelId = Config.ModelId;
        if (settings?.FastMode == true && !string.IsNullOrEmpty(settings.FastModelId))
            modelId = settings.FastModelId;

        var request = new AnthropicMessagesRequest {
            Model = modelId,
            MaxTokens = settings?.MaxTokens ?? 4096,
            System = systemBlocks,
            Messages = anthropicMessages,
            Stream = stream,
            Temperature = settings?.Temperature,
            TopP = settings?.TopP
        };

        if (settings?.EffortLevel is not null) {
            request.Thinking = new AnthropicThinkingConfig {
                Type = "enabled",
                BudgetTokens = ChatOptions.EffortToBudgetTokens(settings.EffortLevel.Value)
            };
        }

        await ApplyToolsAsync(request, settings, kernel, systemBlocks, anthropicMessages).ConfigureAwait(false);
        return request;
    }

    private async Task ApplyToolsAsync(
        AnthropicMessagesRequest request,
        ChatOptions? settings,
        IChatClient? kernel,
        List<AnthropicSystemContentBlock> systemBlocks,
        List<AnthropicMessage> anthropicMessages) {
        if (settings?.ToolChoice != ToolChoice.AutoInvoke || kernel == null)
            return;

        var allTools = BuildBaseTools(kernel);
        if (allTools.Count == 0)
            return;

        var deferredToolInfos = settings.DeferredTools;
        var discoveredTools = settings.DiscoveredTools;

        if (deferredToolInfos is { Count: > 0 } && discoveredTools != null) {
            var snapshot = await discoveredTools.SnapshotAsync().ConfigureAwait(false);
            request.Tools = ToolDiscoveryOrdering.PutToolSearchFirst(FilterDeferredTools(allTools, deferredToolInfos, snapshot), t => t.Name);
        } else {
            request.Tools = ToolDiscoveryOrdering.PutToolSearchFirst(allTools, t => t.Name);
        }

        request.ToolChoice = AnthropicToolChoice.Auto;

        if (settings?.ExtensionData != null &&
            settings.ExtensionData.TryGetValue("web_search_tool", out var webSearchToolJson)) {
            var webSearchTool = RelaxedJsonSerializer.Deserialize(webSearchToolJson, AnthropicJsonContext.Default.AnthropicToolDefinition);
            if (webSearchTool is not null) {
                request.Tools ??= [];
                request.Tools.Add(webSearchTool);
            }
        }

        var hasMcpTools = request.Tools is { Count: > 0 } && request.Tools.Any(t => t.Name.Contains('.'));

        CacheProtocol.AddCacheBreakpoints(systemBlocks, request.Tools ?? [], anthropicMessages, hasMcpTools);

        if (settings?.ContextManagement is not null) {
            request.ContextManagement = ConvertContextManagement(settings.ContextManagement);
        }
    }

    /// <summary>
    /// 过滤延迟加载工具 — 纯函数,供确定性测试
    /// 已发现工具保留原 schema,未发现的 deferred 工具替换为占位定义 + tool_search 工具
    /// </summary>
    internal static List<AnthropicToolDefinition> FilterDeferredTools(
        List<AnthropicToolDefinition> allTools,
        IReadOnlyList<DeferredToolInfo> deferredToolInfos,
        IReadOnlyCollection<string> discoveredSnapshot) {
        var deferredNames = new HashSet<string>(
            deferredToolInfos.Select(t => t.Name), StringComparer.Ordinal);
        var discoveredSet = new HashSet<string>(discoveredSnapshot, StringComparer.Ordinal);

        var filteredTools = new List<AnthropicToolDefinition>();
        var deferredNotDiscovered = new List<DeferredToolInfo>();

        foreach (var tool in allTools) {
            if (!deferredNames.Contains(tool.Name) || discoveredSet.Contains(tool.Name)) {
                filteredTools.Add(tool);
                continue;
            }
            var info = deferredToolInfos.First(t => t.Name == tool.Name);
            deferredNotDiscovered.Add(info);
        }

        if (deferredNotDiscovered.Count > 0) {
            var deferredDefs = BuildDeferredToolDefinitions(deferredNotDiscovered);
            filteredTools.AddRange(deferredDefs);
            // tool_search 提为 Kind=System 后已随 allTools 进场 — 防占位重复（TASK078）
            if (!filteredTools.Any(t => string.Equals(t.Name, SystemToolName.ToolSearch.ToValue(), StringComparison.Ordinal))) {
                filteredTools.Add(BuildToolSearchToolDefinition());
            }
        }

        return filteredTools;
    }

    internal static AnthropicContextManagement ConvertContextManagement(ContextManagementConfig config) {
        var edits = new List<AnthropicContextEditStrategy>(config.Edits.Count);
        foreach (var strategy in config.Edits) {
            edits.Add(strategy switch {
                ClearToolUsesStrategy s => new AnthropicClearToolUsesStrategy {
                    Trigger = s.Trigger is not null
                        ? new AnthropicContextTrigger { Type = s.Trigger.Type, Value = s.Trigger.Value }
                        : null,
                    Keep = s.Keep is not null
                        ? new AnthropicContextKeep { Type = s.Keep.Type, Value = s.Keep.Value }
                        : null,
                    ClearToolInputs = s.ClearToolInputs is not null
                        ? JsonElementHelper.FromPrimitives(s.ClearToolInputs)
                        : null,
                    ExcludeTools = s.ExcludeTools is not null
                        ? new List<string>(s.ExcludeTools)
                        : [],
                    ClearAtLeast = s.ClearAtLeast is not null
                        ? new AnthropicContextTokenThreshold { Type = s.ClearAtLeast.Type, Value = s.ClearAtLeast.Value }
                        : null,
                },
                ClearThinkingStrategy s => new AnthropicClearThinkingStrategy {
                    Keep = JsonElementHelper.FromPrimitives(s.Keep),
                },
                _ => throw new InvalidOperationException($"Unknown ContextEditStrategy type: {strategy.Type}")
            });
        }
        return new AnthropicContextManagement { Edits = edits };
    }

    internal static (List<AnthropicSystemContentBlock> System, List<AnthropicMessage> Messages) ConvertToAnthropicMessagesPublic(
        MessageList chatHistory)
        => ConvertToAnthropicMessages(chatHistory);

    private static (List<AnthropicSystemContentBlock> System, List<AnthropicMessage> Messages) ConvertToAnthropicMessages(
        MessageList chatHistory) {
        var systemBlocks = new List<AnthropicSystemContentBlock>();
        var messages = new List<AnthropicMessage>();
        var pendingToolResults = new List<AnthropicToolResultBlock>();

        foreach (var msg in chatHistory) {
            switch (msg.Role) {
                case MessageRole.System:
                var isStatic = CacheProtocol.IsStaticSystemBlock(msg);
                systemBlocks.Add(new AnthropicSystemContentBlock {
                    Text = msg.Content ?? string.Empty,
                    IsStatic = isStatic
                });
                break;

                case MessageRole.User:
                if (pendingToolResults.Count > 0) {
                    pendingToolResults.Add(CreateToolResultBlock(msg));
                    messages.Add(new AnthropicMessage {
                        Role = "user",
                        Content = pendingToolResults.Cast<AnthropicContentBlock>().ToList()
                    });
                    pendingToolResults.Clear();
                } else {
                    messages.Add(new AnthropicMessage { Role = "user", Content = msg.Content });
                }
                break;

                case MessageRole.Assistant:
                FlushToolResultsAsUserMessage(pendingToolResults, messages);
                messages.Add(BuildAssistantMessage(msg));
                break;

                case MessageRole.Tool:
                if (msg.Metadata != null &&
                    msg.Metadata.TryGetValue("ToolCallId", out var toolCallIdObj) &&
                    toolCallIdObj.TryGetString(out var toolCallId)) {
                    pendingToolResults.Add(new AnthropicToolResultBlock {
                        ToolUseId = ToolUseId.From(toolCallId),
                        Content = JsonElementHelper.FromString(msg.Content)
                    });
                }
                break;
            }
        }

        FlushToolResultsAsUserMessage(pendingToolResults, messages);

        return (systemBlocks, messages);
    }

    private static AnthropicMessage BuildAssistantMessage(ApiMessage msg) {
        if (msg.Metadata == null ||
            !msg.Metadata.TryGetValue("ToolCalls", out var toolCallsObj)) {
            return new AnthropicMessage { Role = "assistant", Content = msg.Content };
        }

        var contentBlocks = new List<AnthropicContentBlock>();
        if (!string.IsNullOrWhiteSpace(msg.Content)) {
            contentBlocks.Add(new AnthropicTextBlock { Text = msg.Content });
        }

        var toolCalls = ConvertToOpenAIToolCalls(toolCallsObj);
        if (toolCalls != null) {
            contentBlocks.AddRange(toolCalls.Select(tc => new AnthropicToolUseBlock {
                Id = tc.Id ?? "",
                Name = tc.Function?.Name ?? "",
                Input = tc.Function?.Arguments is not null
                    ? JsonElementHelper.FromJson(tc.Function.Arguments)
                    : null
            }));
        }

        return new AnthropicMessage { Role = "assistant", Content = contentBlocks };
    }

    private static void FlushToolResultsAsUserMessage(
        List<AnthropicToolResultBlock> pendingToolResults,
        List<AnthropicMessage> messages) {
        if (pendingToolResults.Count == 0) return;

        messages.Add(new AnthropicMessage {
            Role = "user",
            Content = pendingToolResults.Cast<AnthropicContentBlock>().ToList()
        });
        pendingToolResults.Clear();
    }

    internal static AnthropicToolResultBlock CreateToolResultBlock(ApiMessage msg) {
        var toolUseId = ToolUseId.Empty;
        if (msg.Metadata != null &&
            msg.Metadata.TryGetValue("ToolCallId", out var idObj) &&
            idObj.TryGetString(out var tid)) {
            toolUseId = ToolUseId.From(tid);
        }

        JsonElement? content;
        if (msg.ContentBlocks is { Count: > 0 }) {
            var blocks = new List<Dictionary<string, JsonElement>>();
            foreach (var block in msg.ContentBlocks) {
                if (block.Type == ToolContentType.Image && !string.IsNullOrEmpty(block.Data) && !string.IsNullOrEmpty(block.MimeType)) {
                    var sourceDict = new Dictionary<string, JsonElement> {
                        ["type"] = JsonElementHelper.FromString("base64"),
                        ["media_type"] = JsonElementHelper.FromString(block.MimeType),
                        ["data"] = JsonElementHelper.FromString(block.Data)
                    };
                    blocks.Add(new Dictionary<string, JsonElement> {
                        ["type"] = JsonElementHelper.FromString("image"),
                        ["source"] = JsonElementHelper.FromObject(sourceDict, ContractsJsonContext.Default.DictionaryStringJsonElement)
                    });
                } else if (block.Type == ToolContentType.Text && !string.IsNullOrEmpty(block.Text)) {
                    blocks.Add(new Dictionary<string, JsonElement> {
                        ["type"] = JsonElementHelper.FromString("text"),
                        ["text"] = JsonElementHelper.FromString(block.Text)
                    });
                }
            }
            content = blocks.Count > 0
                ? JsonElementHelper.FromObject(blocks, ContractsJsonContext.Default.ListDictionaryStringJsonElement)
                : JsonElementHelper.FromString(msg.Content);
        } else {
            content = JsonElementHelper.FromString(msg.Content);
        }

        return new AnthropicToolResultBlock {
            ToolUseId = toolUseId,
            Content = content
        };
    }

    /// <summary>
    /// 构建首轮 tools 字段 —— 唯一来源是 <c>resources/tools/base.yaml</c>（ADR 0157 步骤 8）。
    /// <para>其余工具不再进入协议原生 tools 字段，改由 LLM 用 bash 调 <c>jcc tool tree/find/call</c> 发现。
    /// 参数 schema 取内核元数据、描述取 base.yaml，理由同 <c>OpenAIQueryService.BuildBaseTools</c>。</para>
    /// </summary>
    internal static List<AnthropicToolDefinition> BuildBaseTools(IChatClient kernel) {
        var registry = BaseToolRegistry.LoadDefault();
        var mcp = EffectiveTools.IndexById(EffectiveTools.ResolveCurrent().Mcp);
        var tools = new List<AnthropicToolDefinition>();
        foreach (var pluginName in kernel.Plugins.GetPluginNames()) {
            if (kernel.Plugins.GetPlugin(pluginName) is IToolGroup group)
                tools.AddRange(CollectBaseTools(group, mcp, registry));
        }
        return tools;
    }

    private static List<AnthropicToolDefinition> CollectBaseTools(IToolGroup group, Dictionary<string, EffectiveTool> mcp, BaseToolRegistry registry) {
        var tools = new List<AnthropicToolDefinition>();
        foreach (var function in group.Functions) {
            if (!mcp.TryGetValue(function.Name, out var effectiveTool)) continue;   // 未按当前 profile 暴露为 mcp：留给 CLI 发现
            tools.Add(new AnthropicToolDefinition {
                Name = function.Name,
                Description = EffectiveTools.DescribeForProtocol(effectiveTool, registry),
                InputSchema = BuildAnthropicInputSchema(function.Parameters)
            });
        }
        return tools;
    }

    /// <summary>
    /// 两阶段工具加载 — 解析 tool_description_request,构建第二次 Anthropic 请求(含 tool_descriptions)
    /// </summary>
    internal static AnthropicMessagesRequest CreateSecondAnthropicRequestWithDescriptions(
        AnthropicMessagesRequest originalRequest, string descRequestContent, IChatClient kernel) {
        HashSet<string> toolNames;
        try {
            using var doc = JsonDocument.Parse(descRequestContent);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException($"Expected JSON Object but got {doc.RootElement.ValueKind}");
            toolNames = doc.RootElement.GetProperty("tools").EnumerateArray()
                .Where(t => t.ValueKind == JsonValueKind.String)
                .Select(t => t.GetString() ?? "")
                .Where(s => !string.IsNullOrEmpty(s))
                .ToHashSet(StringComparer.Ordinal);
        } catch (Exception ex) when (ex is JsonException or InvalidOperationException) {
            var truncLen = Math.Min(descRequestContent.Length, 200);
            if (truncLen > 0 && truncLen < descRequestContent.Length && char.IsLowSurrogate(descRequestContent[truncLen]) && char.IsHighSurrogate(descRequestContent[truncLen - 1]))
                truncLen--;
            throw new InvalidOperationException(
                $"Failed to parse tool_description_request JSON: {ex.Message} | Content: {descRequestContent[..truncLen]}", ex);
        }

        var descriptions = new List<AnthropicToolDefinition>();
        foreach (var pluginName in kernel.Plugins.GetPluginNames()) {
            var plugin = kernel.Plugins.GetPlugin(pluginName);
            if (plugin is not IToolGroup group)
                continue;
            foreach (var function in group.Functions) {
                if (toolNames.Contains(function.Name)) {
                    descriptions.Add(new AnthropicToolDefinition {
                        Name = function.Name,
                        Description = ToolPromptRegistration.GetDetailedDescription(function.Name) ?? function.Description,
                        InputSchema = BuildAnthropicInputSchema(function.Parameters)
                    });
                }
            }
        }

        return new AnthropicMessagesRequest {
            Model = originalRequest.Model,
            Messages = originalRequest.Messages,
            MaxTokens = originalRequest.MaxTokens,
            System = originalRequest.System,
            Stream = originalRequest.Stream,
            Temperature = originalRequest.Temperature,
            TopP = originalRequest.TopP,
            Tools = originalRequest.Tools,
            ToolChoice = originalRequest.ToolChoice,
            ToolGroups = originalRequest.ToolGroups,
            Thinking = originalRequest.Thinking,
            ContextManagement = originalRequest.ContextManagement,
            ToolDescriptions = descriptions
        };
    }

    private static List<AnthropicToolDefinition> BuildDeferredToolDefinitions(IEnumerable<DeferredToolInfo> deferredTools) {
        return deferredTools.Select(t => new AnthropicToolDefinition {
            Name = t.Name,
            Description = BuildDeferredToolDescription(t),
            InputSchema = null,
            DeferLoading = true
        }).ToList();
    }

    private static string BuildDeferredToolDescription(DeferredToolInfo t) {
        var path = t.Category is not null
            ? $"{t.Category}{(t.GroupName is not null ? $"[{t.GroupName}]" : string.Empty)}"
            : (t.GroupName is not null ? t.GroupName : "其他");
        var baseDesc = ToolPromptRegistration.GetDetailedDescription(t.Name) ?? t.Description;
        return $"[{path}] {baseDesc}";
    }

    private static AnthropicToolDefinition BuildToolSearchToolDefinition() {
        return new AnthropicToolDefinition {
            Name = SystemToolName.ToolSearch.ToValue(),
            Description = "Search for deferred tools by name or keyword. Use 'select:ToolName1,ToolName2' to directly select tools, 'map[主分组]' to browse a category, 'map[主分组][子分组]' to browse a sub-group, 'list_groups' to list all groups, or enter keywords to search. Deferred tools are loaded on-demand to save context window space.",
            InputSchema = new AnthropicInputSchema {
                Type = "object",
                Properties = new Dictionary<string, AnthropicSchemaProperty> {
                    ["query"] = new() {
                        Type = "string",
                        Description = "Search query: use 'select:tool_name' for exact selection, or keywords to search by name and description"
                    }
                },
                Required = new List<string> { "query" }
            }
        };
    }

    internal static AnthropicInputSchema BuildAnthropicInputSchema(IReadOnlyList<IToolParam> parameters) {
        if (parameters.Count == 0) {
            return new AnthropicInputSchema();
        }

        var props = new Dictionary<string, AnthropicSchemaProperty>();
        var required = new List<string>();

        foreach (var param in parameters) {
            props[param.Name] = new AnthropicSchemaProperty {
                Type = MapClrTypeToJsonSchemaType(param.ParameterType),
                Description = string.IsNullOrEmpty(param.Description) ? null : param.Description
            };

            if (param.IsRequired) {
                required.Add(param.Name);
            }
        }

        return new AnthropicInputSchema {
            Properties = props,
            Required = required.Count > 0 ? required : []
        };
    }

    #endregion
}
