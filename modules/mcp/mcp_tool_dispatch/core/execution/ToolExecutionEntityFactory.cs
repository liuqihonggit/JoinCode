namespace McpToolRegistry;

/// <summary>
/// 工具执行实体工厂 — 所有工具都创建 Entity，部分工具创建子类（有额外字段）
/// 不做白名单预判：所有工具都有 Entity，子类仅为需要额外字段的工具服务
/// sessionId 默认从 SessionContext.Current 继承，无需显式传参
/// </summary>
public static class ToolExecutionEntityFactory {
    /// <summary>
    /// 创建工具执行实体 — 按工具名分派到对应子类（Bash/Web/Sleep/Repl/AskUser），其余创建基类实例
    /// </summary>
    /// <param name="toolName">工具名称（大小写不敏感）</param>
    /// <param name="toolUseId">工具使用 ID，可为空</param>
    /// <param name="spanId">遥测跨度 ID，可为空</param>
    /// <param name="arguments">工具参数字典，用于填充子类特有字段</param>
    /// <param name="sessionId">会话 ID，默认从 SessionContext.Current 继承</param>
    /// <returns>对应工具的执行实体实例</returns>
    public static ToolExecutionEntity Create(
        string toolName,
        ToolUseId? toolUseId = null,
        string? spanId = null,
        Dictionary<string, JsonElement>? arguments = null,
        ObjectId sessionId = default) {
        return toolName.ToLowerInvariant() switch {
            ShellToolNameEnumConstants.Bash or ShellToolNameEnumConstants.Powershell => CreateBashEntity(arguments, toolUseId, spanId, sessionId),
            WebToolNameEnumConstants.WebFetch or WebToolNameEnumConstants.WebSearch => CreateWebEntity(arguments, toolUseId, spanId, sessionId),
            SystemToolNameEnumConstants.Sleep or SystemToolNameEnumConstants.SleepUntil => CreateSleepEntity(arguments, toolUseId, spanId, sessionId),
            SystemToolNameEnumConstants.Repl => CreateReplEntity(arguments, toolUseId, spanId, sessionId),
            "ask_user" => CreateUserInteractionEntity(arguments, toolUseId, spanId, sessionId),
            _ => new ToolExecutionEntity(toolName, toolUseId, spanId, sessionId: sessionId)
        };
    }

    private static BashProcessEntity CreateBashEntity(
        Dictionary<string, JsonElement>? arguments, ToolUseId? toolUseId, string? spanId, ObjectId sessionId) {
        var command = arguments?.TryGetValue("command", out var cmd) == true ? SafeGetString(cmd) : null;
        var workingDir = arguments?.TryGetValue("working_directory", out var wd) == true ? SafeGetString(wd) : null;
        return new BashProcessEntity(command: command, workingDirectory: workingDir, toolUseId: toolUseId, spanId: spanId, sessionId: sessionId);
    }

    private static WebFetchEntity CreateWebEntity(
        Dictionary<string, JsonElement>? arguments, ToolUseId? toolUseId, string? spanId, ObjectId sessionId) {
        var url = arguments?.TryGetValue("url", out var u) == true ? SafeGetString(u) : null;
        return new WebFetchEntity(url: url, toolUseId: toolUseId, spanId: spanId, sessionId: sessionId);
    }

    private static SleepEntity CreateSleepEntity(
        Dictionary<string, JsonElement>? arguments, ToolUseId? toolUseId, string? spanId, ObjectId sessionId) {
        var duration = arguments?.TryGetValue("duration_seconds", out var d) == true ? d.GetInt32() : 0;
        var reason = arguments?.TryGetValue("reason", out var r) == true ? SafeGetString(r) : null;
        return new SleepEntity(durationSeconds: duration, reason: reason, toolUseId: toolUseId, spanId: spanId, sessionId: sessionId);
    }

    private static ReplSessionEntity CreateReplEntity(
        Dictionary<string, JsonElement>? arguments, ToolUseId? toolUseId, string? spanId, ObjectId sessionId) {
        var language = arguments?.TryGetValue("language", out var l) == true ? SafeGetString(l) ?? "csharp" : "csharp";
        return new ReplSessionEntity(language: language, toolUseId: toolUseId, spanId: spanId, sessionId: sessionId);
    }

    private static UserInteractionEntity CreateUserInteractionEntity(
        Dictionary<string, JsonElement>? arguments, ToolUseId? toolUseId, string? spanId, ObjectId sessionId) {
        var question = arguments?.TryGetValue("question", out var q) == true ? SafeGetString(q) : null;
        return new UserInteractionEntity(question: question, toolUseId: toolUseId, spanId: spanId, sessionId: sessionId);
    }

    /// <summary>
    /// 安全获取字符串 — 非字符串类型（数字/布尔/null）转为字符串表示，避免 JsonElement.GetString() 抛 InvalidOperationException
    /// </summary>
    private static string? SafeGetString(JsonElement element) {
        return element.ValueKind switch {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Null => null,
            _ => element.GetRawText()
        };
    }
}