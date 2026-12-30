namespace JoinCode.CliCommands;

/// <summary>
/// 动态入口（<c>tool_exposure.yaml</c> 的 <c>dynamic_tools</c>）的 CLI 直达实现（ADR 0266）。
/// <para>动态工具永不进模型 tools 字段：门控打开时由聊天记录追加公告送达，模型用 bash 执行
/// <c>jcc tool call &lt;id&gt;</c>；本类在子进程内直接执行（不启动分组 exe、不初始化引擎 DI），
/// 通过 <c>JCC_SESSION_ID</c> 绑定当前 agent 会话：<c>slash_call</c> 写入跨进程待执行队列，
/// <c>recall_map</c> 直接读当前会话的上下文地图索引。</para>
/// </summary>
internal static class DynamicToolCliCommand {
    internal static ToolExposureSpec? TryResolve(string id) {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var normalized = CliArgNormalizer.NormalizeNodeName(id);
        foreach (var spec in ToolExposureManifest.LoadDefault().DynamicTools) {
            if (string.Equals(spec.Id, id, StringComparison.OrdinalIgnoreCase)
                || string.Equals(spec.Id, normalized, StringComparison.OrdinalIgnoreCase))
                return spec;
        }
        return null;
    }

    internal static string RenderHelp(ToolExposureSpec spec) {
        var sb = new StringBuilder(256);
        sb.Append("工具: ").AppendLine(spec.Id);
        sb.Append("用途: ").AppendLine(spec.Summary ?? string.Empty);
        sb.Append("参数: ").AppendLine(spec.Params ?? string.Empty);
        sb.Append("调用: jcc tool call ").Append(spec.Id).AppendLine(" --<参数> <值>");
        sb.Append("说明: 动态入口不在模型 tools 字段中（前缀缓存稳定），由聊天记录公告在门控满足时送达。");
        return sb.ToString();
    }

    internal static async Task<int> RunAsync(
        ToolExposureSpec spec,
        IReadOnlyDictionary<string, string> arguments,
        CancellationToken ct) {
        var authorization = await CliHostToolAuthorization.AuthorizeAsync(spec.Id, ct).ConfigureAwait(false);
        if (!authorization.Allowed) {
            return WriteError(
                $"[CLI-AUTH] denied | tool: {spec.Id} | layer: {authorization.Layer} | reason: {authorization.Reason}");
        }
        var rawSession = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.SessionVariable);
        if (string.IsNullOrWhiteSpace(rawSession)) {
            return WriteError(
                $"动态工具 '{spec.Id}' 需要在 agent shell 内调用（缺少 {CliAuthorizationEnvironment.SessionVariable}）。"
                + $"正确写法: 在对话中等待追加公告后执行 jcc tool call {spec.Id} ...");
        }
        var sessionId = global::JoinCode.Abstractions.Ids.SessionId.From(rawSession.Trim());
        return spec.Id switch {
            "slash_call" => await RunSlashCallAsync(sessionId, arguments, ct).ConfigureAwait(false),
            "recall_map" => await RunRecallMapAsync(sessionId, arguments, ct).ConfigureAwait(false),
            _ => WriteError($"动态工具 '{spec.Id}' 尚未接入 CLI 执行器")
        };
    }

    private static async Task<int> RunSlashCallAsync(
        global::JoinCode.Abstractions.Ids.SessionId sessionId,
        IReadOnlyDictionary<string, string> arguments,
        CancellationToken ct) {
        arguments.TryGetValue("command", out var command);
        arguments.TryGetValue("arguments", out var rawArguments);
        if (string.IsNullOrWhiteSpace(command))
            return WriteError("缺少必填参数 --command string（例如 --command compact）");
        var queueRoot = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.WorkspaceRootVariable);
        await using var queue = new AiSlashInvokeQueue(new PhysicalFileSystem(), logger: null, rootDirectory: queueRoot);
        var result = await queue.EnqueueAsync(sessionId, command, rawArguments, ct).ConfigureAwait(false);
        var text = $"{result.State}: {result.Message} session={sessionId.Value}";
        return result.Accepted ? WriteSuccess(text) : WriteError(text);
    }

    private static async Task<int> RunRecallMapAsync(
        global::JoinCode.Abstractions.Ids.SessionId sessionId,
        IReadOnlyDictionary<string, string> arguments,
        CancellationToken ct) {
        if (!JccAiContextMapMode.Retrieval)
            return WriteError("recall_map is disabled (ContextMapRetrieval=0).");
        var mapId = GetString(arguments, "map_id") ?? GetString(arguments, "mapId");
        var query = GetString(arguments, "query");
        if (!TryReadBool(arguments, "read", out var read))
            return WriteError("--read 只接受 true/false（或 1/0、yes/no）");
        if (!TryReadLimit(arguments, out var limit))
            return WriteError("--limit 必须是正整数（默认 5）");
        try {
            var store = new FileContextMapIndexStore(new PhysicalFileSystem());
            var reader = new RecallMapReader(store);
            var text = await reader.ReadAsync(sessionId, global::JoinCode.Abstractions.Ids.MapId.From(mapId), read, query, limit, ct).ConfigureAwait(false);
            var maxChars = Math.Max(1, FeatureFlagCatalog.GetInt("ContextMapRetrieval.MaxTokens")) * 4;
            if (text.Length > maxChars) text = text[..maxChars] + "\n…（recall_map 已按 token 上限截断）";
            return WriteSuccess(text);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            return WriteError($"recall_map failed: {ex.Message}");
        }
    }

    private static string? GetString(IReadOnlyDictionary<string, string> arguments, string key) =>
        arguments.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static bool TryReadBool(IReadOnlyDictionary<string, string> arguments, string key, out bool value) {
        value = false;
        if (!arguments.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw)) return true;
        switch (raw.Trim().ToLowerInvariant()) {
            case "true":
            case "1":
            case "yes":
            case "on":
                value = true;
                return true;
            case "false":
            case "0":
            case "no":
            case "off":
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadLimit(IReadOnlyDictionary<string, string> arguments, out int limit) {
        limit = 5;
        if (!arguments.TryGetValue("limit", out var raw) || string.IsNullOrWhiteSpace(raw)) return true;
        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) && limit > 0;
    }

    private static int WriteSuccess(string text) {
        Console.Out.WriteLine(Cli.Output.CliOutputEnvelope<string>.Success(text.Replace("\r\n", "\n")).ToJsonString());
        return 0;
    }

    private static int WriteError(string message) {
        Console.Out.WriteLine(Cli.Output.CliOutputEnvelope.Fail(new CliStructuredError("TOOL_ERROR", message, null, false)).ToString());
        return 1;
    }
}