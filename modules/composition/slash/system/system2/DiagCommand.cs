namespace JoinCode.ChatCommands;

/// <summary>
/// /diag 命令 — 查看崩溃快照和诊断信息
/// 通过 ICrashSnapshotStore 查询最近崩溃、按围栏过滤、确认快照、查看详情
/// 支持子操作：recent、fence、ack、detail
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Diag, Description = "查看崩溃快照和诊断信息", Usage = "/diag [recent|fence <name>|ack <id>|detail <id>]", Category = ChatCommandCategory.System, IsHidden = true, IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "诊断操作", Enum = new[] { "recent", "fence", "ack", "detail" })]
[ChatCommandArg("name", Type = "string", Description = "fence 围栏名 / ack|detail 快照 ID")]
public sealed class DiagCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /diag 命令 — 根据子操作分发最近记录、按围栏查询、确认、详情查询
    /// </summary>
    /// <param name="context">命令执行上下文，包含参数与服务容器</param>
    /// <returns>命令执行结果（始终为 Continue，表示不中断主对话流）</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = GetNormalizedArgs(context);
        if (IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("子命令: recent（默认）, fence <name>, ack <id>, detail <id>");
            return Task.FromResult(ChatCommandResult.Continue());
        }
        var store = context.Services.GetService<ICrashSnapshotStore>();
        if (store is null) {
            TerminalHelper.WriteLine("CrashSnapshotStore 未初始化 — 诊断功能不可用");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        var parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0 || parts[0] is "recent" or "") {
            ShowRecent(store);
        } else if (parts[0] is "fence" && parts.Length > 1) {
            ShowByFence(store, parts[1]);
        } else if (parts[0] is "ack" && parts.Length > 1) {
            Acknowledge(store, parts[1]);
        } else if (parts[0] is "detail" && parts.Length > 1) {
            ShowDetail(store, parts[1]);
        } else {
            TerminalHelper.WriteLine("用法: /diag [recent|fence <name>|ack <id>|detail <id>]");
        }

        return Task.FromResult(ChatCommandResult.Continue());
    }

    private static void ShowRecent(ICrashSnapshotStore store) {
        var report = ((CrashSnapshotStore)store).FormatReport(20);
        TerminalHelper.WriteLine(report);
    }

    private static void ShowByFence(ICrashSnapshotStore store, string fenceName) {
        var snapshots = store.GetByFence(fenceName);
        if (snapshots.Count == 0) {
            TerminalHelper.WriteLine($"围栏 '{fenceName}' 无崩溃记录");
            return;
        }

        TerminalHelper.WriteLine($"围栏 '{fenceName}' 崩溃记录 ({snapshots.Count} 条):");
        foreach (var s in snapshots.Take(20)) {
            TerminalHelper.WriteLine($"  [{s.Severity.ToValue()}] {s.ExceptionType}: {s.ExceptionMessage}");
        }
    }

    private static void Acknowledge(ICrashSnapshotStore store, string idText) {
        if (!Guid.TryParse(idText, out var id)) {
            TerminalHelper.WriteLine($"无效的快照 ID: {idText}");
            return;
        }

        var snapshot = store.GetById(id);
        if (snapshot is null) {
            TerminalHelper.WriteLine($"快照 {id:N} 不存在");
            return;
        }

        store.Acknowledge(id);
        TerminalHelper.WriteLine($"快照 {id:N} 已确认");
    }

    private static void ShowDetail(ICrashSnapshotStore store, string idText) {
        if (!Guid.TryParse(idText, out var id)) {
            TerminalHelper.WriteLine($"无效的快照 ID: {idText}");
            return;
        }

        var snapshot = store.GetById(id);
        if (snapshot is null) {
            TerminalHelper.WriteLine($"快照 {id:N} 不存在");
            return;
        }

        TerminalHelper.WriteLine($"═══ 崩溃快照 {snapshot.Id:N} ═══");
        WriteSnapshotHeader(snapshot);
        WriteExceptionChain(snapshot);
        WriteStackTrace(snapshot);
        WriteExecutionContext(snapshot);
        WriteTagsAndAttachments(snapshot);
    }

    private static void WriteSnapshotHeader(CrashSnapshot snapshot) {
        TerminalHelper.WriteLine($"围栏:   {snapshot.FenceName}");
        TerminalHelper.WriteLine($"严重度: {snapshot.Severity.ToValue()}");
        TerminalHelper.WriteLine($"状态:   {snapshot.State}");
        TerminalHelper.WriteLine($"时间:   {snapshot.CapturedAt:yyyy-MM-dd HH:mm:ss.fff}");
        TerminalHelper.WriteLine();

        TerminalHelper.WriteLine($"异常类型: {snapshot.ExceptionType}");
        TerminalHelper.WriteLine($"异常消息: {snapshot.ExceptionMessage}");
        if (snapshot.ErrorCode is not null)
            TerminalHelper.WriteLine($"错误码:   {snapshot.ErrorCode}");
        if (snapshot.ErrorCategory is not null)
            TerminalHelper.WriteLine($"错误类别: {snapshot.ErrorCategory}");
        TerminalHelper.WriteLine();
    }

    private static void WriteExceptionChain(CrashSnapshot snapshot) {
        if (snapshot.ExceptionChain.Depth <= 1) return;

        TerminalHelper.WriteLine($"异常链 (深度 {snapshot.ExceptionChain.Depth}):");
        foreach (var frame in snapshot.ExceptionChain.Frames) {
            var prefix = frame.Depth == 0 ? "→" : "↳";
            TerminalHelper.WriteLine($"  {prefix} [{frame.Depth}] {frame.ExceptionType}: {frame.Message}");
            if (frame.ErrorCode is not null)
                TerminalHelper.WriteLine($"       错误码: {frame.ErrorCode}");
        }
        TerminalHelper.WriteLine();
    }

    private static void WriteStackTrace(CrashSnapshot snapshot) {
        if (snapshot.StackTrace is null) return;

        TerminalHelper.WriteLine("堆栈:");
        var lines = snapshot.StackTrace.Split('\n');
        foreach (var line in lines.Take(15))
            TerminalHelper.WriteLine($"  {line.TrimEnd('\r')}");
        if (lines.Length > 15)
            TerminalHelper.WriteLine($"  ... (共 {lines.Length} 行)");
        TerminalHelper.WriteLine();
    }

    private static void WriteExecutionContext(CrashSnapshot snapshot) {
        var ctx = snapshot.ExecutionContext;
        if (ctx.OperationName is null && ctx.ToolName is null && ctx.TurnIndex is null) return;

        TerminalHelper.WriteLine("执行上下文:");
        if (ctx.OperationName is not null) TerminalHelper.WriteLine($"  操作: {ctx.OperationName}");
        if (ctx.ToolName is not null) TerminalHelper.WriteLine($"  工具: {ctx.ToolName}");
        if (ctx.ToolGroup is not null) TerminalHelper.WriteLine($"  工具组: {ctx.ToolGroup}");
        if (ctx.TurnIndex is not null) TerminalHelper.WriteLine($"  轮次: {ctx.TurnIndex}");
        if (ctx.RequestId is not null) TerminalHelper.WriteLine($"  请求ID: {ctx.RequestId}");
        if (ctx.SessionId is not null) TerminalHelper.WriteLine($"  会话ID: {ctx.SessionId}");
        if (ctx.ModelId is not null) TerminalHelper.WriteLine($"  模型: {ctx.ModelId}");
        foreach (var (key, value) in ctx.Extra)
            TerminalHelper.WriteLine($"  {key}: {value}");
        TerminalHelper.WriteLine();
    }

    private static void WriteTagsAndAttachments(CrashSnapshot snapshot) {
        if (snapshot.Tags.Count > 0) {
            TerminalHelper.WriteLine("标签:");
            foreach (var (key, value) in snapshot.Tags)
                TerminalHelper.WriteLine($"  {key}: {value}");
            TerminalHelper.WriteLine();
        }

        if (snapshot.Attachments.Count > 0) {
            TerminalHelper.WriteLine("附件:");
            foreach (var (name, content) in snapshot.Attachments)
                TerminalHelper.WriteLine($"  {name}: {(content.SafeTruncate(200))}");
        }
    }
}