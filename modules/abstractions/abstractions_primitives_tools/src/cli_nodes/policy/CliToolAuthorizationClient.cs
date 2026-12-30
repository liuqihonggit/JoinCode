namespace JoinCode.Abstractions.Tools;

/// <summary>工具 exe / jcc 启动器使用的 broker 客户端。</summary>
internal static class CliToolAuthorizationClient {
    /// <summary>
    /// 申请授权并默认立即兑换一次性 grant — 兑换失败按拒绝处理（fail-closed）。
    /// <paramref name="redeemGrant"/> 仅供测试/诊断跳过兑换，执行路径不得关闭。
    /// </summary>
    public static async Task<CliAuthorizationDecision> AuthorizeAsync(
        CliAuthorizationSession session,
        string groupId,
        string toolId,
        string policyImagePath,
        string executableName,
        IReadOnlyDictionary<string, string> arguments,
        CancellationToken cancellationToken,
        bool scopeOnly = false,
        bool redeemGrant = true) {
        var decision = await RequestDecisionAsync(
            session, groupId, toolId, policyImagePath, executableName, arguments,
            cancellationToken, scopeOnly).ConfigureAwait(false);
        if (!decision.Allowed || !redeemGrant || decision.GrantId is null) return decision;
        var redeemed = await RedeemGrantAsync(
            session, decision.GrantId.Value, groupId, toolId, policyImagePath, executableName,
            arguments, cancellationToken, scopeOnly).ConfigureAwait(false);
        // 兑换成功不改变放行层（Host.Allow/Policy.Allow 仍是对外语义），只清掉 grant。
        return redeemed.Allowed ? decision with { GrantId = null } : redeemed;
    }

    /// <summary>兑换一次 grant；单次有效，重放或绑定不符一律拒绝。</summary>
    public static async Task<CliAuthorizationDecision> RedeemGrantAsync(
        CliAuthorizationSession session,
        GrantId grantId,
        string groupId,
        string toolId,
        string policyImagePath,
        string executableName,
        IReadOnlyDictionary<string, string> arguments,
        CancellationToken cancellationToken,
        bool scopeOnly = false) {
        var request = new CliAuthorizationRequest {
            Token = session.Token,
            GroupId = groupId,
            ToolId = toolId,
            PolicyImagePath = policyImagePath,
            ExecutableName = executableName,
            Arguments = new Dictionary<string, string>(arguments, StringComparer.Ordinal),
            ScopeOnly = scopeOnly,
            Redeem = true,
            GrantId = grantId
        };
        var reply = await SendAsync(session, request, cancellationToken).ConfigureAwait(false);
        return ToDecision(reply);
    }

    private static async Task<CliAuthorizationDecision> RequestDecisionAsync(
        CliAuthorizationSession session,
        string groupId,
        string toolId,
        string policyImagePath,
        string executableName,
        IReadOnlyDictionary<string, string> arguments,
        CancellationToken cancellationToken,
        bool scopeOnly) {
        var request = new CliAuthorizationRequest {
            Token = session.Token,
            GroupId = groupId,
            ToolId = toolId,
            PolicyImagePath = policyImagePath,
            ExecutableName = executableName,
            Arguments = new Dictionary<string, string>(arguments, StringComparer.Ordinal),
            ScopeOnly = scopeOnly
        };
        var reply = await SendAsync(session, request, cancellationToken).ConfigureAwait(false);
        return ToDecision(reply);
    }

    private static CliAuthorizationDecision ToDecision(BrokerReply reply) =>
        reply.Response is null
            ? CliAuthorizationDecision.Deny("Auth.Transport", reply.Error ?? "CLI 授权 broker 未返回响应。")
            : new CliAuthorizationDecision {
                Allowed = reply.Response.Allowed,
                Reason = reply.Response.Reason,
                Layer = reply.Response.Layer,
                GrantId = reply.Response.GrantId
            };

    /// <summary>读取当前会话的工具域快照；transport 失败返回 null（发现裁剪是尽力而为，执行判定仍 fail-closed）。</summary>
    public static async Task<CliToolScopeSnapshot?> GetScopeSnapshotAsync(
        CliAuthorizationSession session,
        CancellationToken cancellationToken) {
        var request = new CliAuthorizationRequest {
            Token = session.Token,
            GroupId = "scope",
            ToolId = "",
            PolicyImagePath = "",
            ExecutableName = "",
            Arguments = new Dictionary<string, string>(StringComparer.Ordinal),
            ScopeSnapshot = true
        };
        var reply = await SendAsync(session, request, cancellationToken).ConfigureAwait(false);
        if (reply.Response is not { Allowed: true }) return null;
        return new CliToolScopeSnapshot {
            AllowedTools = reply.Response.AllowedTools ?? [],
            DeniedTools = reply.Response.DeniedTools ?? []
        };
    }

    private sealed record BrokerReply(CliAuthorizationResponse? Response, string? Error);

    private static async Task<BrokerReply> SendAsync(
        CliAuthorizationSession session,
        CliAuthorizationRequest request,
        CancellationToken cancellationToken) {
        try {
            await using var pipe = new NamedPipeClientStream(
                ".",
                session.PipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);
            await pipe.ConnectAsync(FeatureFlagCatalog.GetTimeSpan("CliToolAuthorizationClient.ConnectTimeoutMs"), cancellationToken).ConfigureAwait(false);
            using var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

            var line = JsonSerializer.Serialize(request, CliNodeJsonContext.Default.CliAuthorizationRequest);
            await writer.WriteLineAsync(line).ConfigureAwait(false);

            var responseLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(responseLine)) {
                return new BrokerReply(null,
                    "CLI 授权 broker 未返回响应；确认 jcc 宿主仍在运行，并改用 jcc tool call 重试。");
            }
            var response = JsonSerializer.Deserialize(responseLine, CliNodeJsonContext.Default.CliAuthorizationResponse);
            return response is null
                ? new BrokerReply(null, "CLI 授权 broker 返回空响应；改用 jcc tool call 重试。")
                : new BrokerReply(response, null);
        } catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException) {
            return new BrokerReply(null,
                $"无法连接 CLI 授权 broker：{ex.Message}；确认通过 jcc tool call 调用，或检查宿主进程是否已退出。");
        }
    }

    public static Task<CliAuthorizationDecision> AuthorizeCurrentProcessAsync(
        string groupId,
        string toolId,
        IReadOnlyDictionary<string, string> arguments,
        CancellationToken cancellationToken) {
        var policyImagePath = ResolveEntryImagePath();
        if (string.IsNullOrWhiteSpace(policyImagePath)) {
            return Task.FromResult(CliAuthorizationDecision.Deny(
                "Auth.Identity",
                "无法定位当前工具 exe 的镜像路径；请通过 jcc tool call 启动分组 exe。"));
        }
        var executableName = Path.GetFileName(Environment.ProcessPath ?? policyImagePath);
        return AuthorizeCoreAsync(
            groupId,
            toolId,
            arguments,
            policyImagePath,
            executableName,
            Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.PipeVariable),
            Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.TokenVariable),
            cancellationToken);
    }

    /// <summary>
    /// 授权判定核心 — exe 未嵌入策略时保持旧行为（迁移期的唯一放行口），
    /// 一旦嵌入策略就必须有 broker 会话，缺会话按 fail-closed 拒绝。
    /// </summary>
    /// <param name="groupId">工具组 ID。</param>
    /// <param name="toolId">工具 ID。</param>
    /// <param name="arguments">已规范化参数。</param>
    /// <param name="policyImagePath">承载内嵌策略的镜像路径。</param>
    /// <param name="executableName">目标可执行文件名。</param>
    /// <param name="pipeName">broker 管道名，可为 null。</param>
    /// <param name="token">broker 会话令牌，可为 null。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>授权判定。</returns>
    internal static Task<CliAuthorizationDecision> AuthorizeCoreAsync(
        string groupId,
        string toolId,
        IReadOnlyDictionary<string, string> arguments,
        string policyImagePath,
        string executableName,
        string? pipeName,
        string? token,
        CancellationToken cancellationToken) {
        bool hasPolicy;
        try {
            hasPolicy = CliToolPolicyResourceReader.HasEmbeddedPolicy(policyImagePath);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException) {
            return Task.FromResult(CliAuthorizationDecision.Deny(
                "Auth.Identity",
                $"无法检查工具 exe 是否嵌入权限策略：{ex.Message}；重新编译工具组后再调用。"));
        }
        if (!hasPolicy) {
            return Task.FromResult(CliAuthorizationDecision.Allow("Policy.NotEnforced"));
        }

        if (string.IsNullOrWhiteSpace(pipeName) || string.IsNullOrWhiteSpace(token)) {
            return Task.FromResult(CliAuthorizationDecision.Deny(
                "Auth.Missing",
                "未找到 CLI 授权会话；该工具组已嵌入权限策略，直接运行 exe 已被禁止。正确写法: jcc tool call <分组> <工具> --参数 值"));
        }

        return AuthorizeAsync(
            new CliAuthorizationSession(pipeName, token),
            groupId,
            toolId,
            policyImagePath,
            executableName,
            arguments,
            cancellationToken);
    }

    public static Task<CliAuthorizationDecision> AuthorizeHostToolAsync(
        string pipeName,
        string token,
        string toolName,
        CancellationToken cancellationToken) {
        var imagePath = ResolveEntryImagePath() ?? Environment.ProcessPath ?? "jcc";
        var executableName = Path.GetFileName(Environment.ProcessPath ?? imagePath);
        return AuthorizeAsync(
            new CliAuthorizationSession(pipeName, token),
            groupId: "host",
            toolId: toolName,
            policyImagePath: imagePath,
            executableName: executableName,
            arguments: new Dictionary<string, string>(StringComparer.Ordinal),
            cancellationToken,
            scopeOnly: true);
    }

    /// <summary>
    /// 解析承载内嵌策略的镜像：常规构建取同目录程序集 DLL；AOT 单文件回退到宿主 exe。
    /// <para>不使用 Assembly.Location —— 单文件发布下它恒为空且触发 IL3000。</para>
    /// </summary>
    internal static string? ResolveEntryImagePath() {
        var assemblyName = Assembly.GetEntryAssembly()?.GetName().Name;
        if (!string.IsNullOrWhiteSpace(assemblyName)) {
            var candidate = Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll");
            if (File.Exists(candidate)) return candidate;
        }
        return Environment.ProcessPath;
    }
}
