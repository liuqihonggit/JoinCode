namespace JoinCode.Abstractions.Tools;

/// <summary>
/// jcc 宿主内的 CLI 工具授权 broker — 命名管道只接受当前用户，令牌映射到 agent 作用域。
/// <para>工具 exe 只发请求；角色工具域、策略 effect、参数白名单全在这里判定。</para>
/// </summary>
internal sealed class CliAuthorizationBroker : IAsyncDisposable {
    /// <summary>一次性 grant 的存活窗口 — 授权与执行之间只隔一次往返，30 秒足够且限制重放面。</summary>
    internal static readonly TimeSpan GrantLifetime = FeatureFlagCatalog.GetTimeSpan("CliAuthorizationBroker.GrantLifetimeMs");

    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly ConcurrentDictionary<string, CliAuthorizationScope> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<GrantId, GrantRecord> _grants = new();
    private readonly Dictionary<string, LoadedCliToolPolicy> _policyCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _enforcePolicyTrust;
    private readonly TimeProvider _timeProvider;

    public CliAuthorizationBroker(bool enforcePolicyTrust = false, TimeProvider? timeProvider = null) {
        _enforcePolicyTrust = enforcePolicyTrust;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pipeName = "jcc-cli-auth-" + Guid.NewGuid().ToString("N");
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public CliAuthorizationSession CreateSession(CliAuthorizationScope scope) {
        ArgumentNullException.ThrowIfNull(scope);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _sessions[token] = scope;
        return new CliAuthorizationSession(_pipeName, token);
    }

    public async ValueTask DisposeAsync() {
        _cts.Cancel();
        await _acceptLoop.ConfigureAwait(false);
        _cts.Dispose();
    }

    private async Task AcceptLoopAsync() {
        NamedPipeServerStream? pending = null;
        try {
            while (!_cts.IsCancellationRequested) {
                try {
                    pending ??= CreateServer();
                    await pending.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                    var current = pending;
                    // 先预建下一条监听实例再处理当前连接：auto-redeem 会立即发起第二次连接，
                    // 若等处理完才重建，存在「旧实例销毁、新实例未就绪」窗口 → Connection reset。
                    pending = CreateServer();
                    await HandleConnectionAsync(current, _cts.Token).ConfigureAwait(false);
                    await current.DisposeAsync().ConfigureAwait(false);
                } catch (OperationCanceledException) {
                    return;
                } catch (IOException) {
                    // 管道被调用方提前关闭：销毁后重建下一条，不能让 broker 整体退出。
                    if (pending is not null) {
                        await pending.DisposeAsync().ConfigureAwait(false);
                        pending = null;
                    }
                } catch (UnauthorizedAccessException) {
                    // CurrentUserOnly 拒绝其他用户：不泄露内部细节，继续等待合法连接。
                }
            }
        } finally {
            if (pending is not null) await pending.DisposeAsync().ConfigureAwait(false);
        }
    }

    private NamedPipeServerStream CreateServer() => new(
        _pipeName,
        PipeDirection.InOut,
        maxNumberOfServerInstances: NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task HandleConnectionAsync(NamedPipeServerStream server, CancellationToken ct) {
        using var reader = new StreamReader(server, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        CliAuthorizationResponse response;
        try {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(line)) {
                response = ToResponse(CliAuthorizationDecision.Deny("Protocol", "授权请求为空；调用方必须发送单行 JSON。"));
            } else {
                var request = JsonSerializer.Deserialize(line, CliNodeJsonContext.Default.CliAuthorizationRequest);
                if (request is null) {
                    response = ToResponse(CliAuthorizationDecision.Deny("Protocol", "授权请求 JSON 为空；检查调用方序列化 DTO。"));
                } else if (request.ScopeSnapshot) {
                    response = Snapshot(request);
                } else if (request.Redeem) {
                    var redemption = EvaluateRedemption(request);
                    response = ToResponse(redemption.Decision);
                    if (!response.Allowed) WriteAudit(request, redemption, response);
                } else {
                    var evaluation = Evaluate(request);
                    response = ToResponse(evaluation.Decision);
                    if (response.Allowed) {
                        response = response with { GrantId = IssueGrant(request, evaluation) };
                    }
                    WriteAudit(request, evaluation, response);
                }
            }
        } catch (JsonException ex) {
            response = ToResponse(CliAuthorizationDecision.Deny(
                "Protocol",
                $"授权请求 JSON 无效：{ex.Message}；调用方必须使用 CliAuthorizationRequest DTO。"));
        } catch (Exception ex) when (ex is IOException or InvalidOperationException) {
            response = ToResponse(CliAuthorizationDecision.Deny(
                "Protocol",
                $"授权请求处理失败：{ex.Message}；检查策略镜像与协议版本。"));
        }

        var json = JsonSerializer.Serialize(response, CliNodeJsonContext.Default.CliAuthorizationResponse);
        await writer.WriteLineAsync(json).ConfigureAwait(false);
    }

    private CliAuthorizationResponse Snapshot(CliAuthorizationRequest request) {
        var scope = ResolveSession(request.Token);
        if (scope is null) {
            return ToResponse(CliAuthorizationDecision.Deny(
                "Auth.Token",
                "CLI 授权 token 无效或已过期；通过 jcc tool call 重新发起，不要手工拼接环境变量。"));
        }

        return new CliAuthorizationResponse {
            Allowed = true,
            Reason = "Scope.Snapshot",
            Layer = "Host.Scope",
            AllowedTools = [.. scope.AllowedTools],
            DeniedTools = [.. scope.DeniedTools]
        };
    }

    private sealed record Evaluation(
        CliAuthorizationDecision Decision,
        CliToolPolicyManifest? Policy = null,
        Sha256Hex? PolicySha256Hex = null);

    /// <summary>一次性 grant 的绑定内容 — 兑换时必须逐项相等，任一项不符即拒绝。</summary>
    private sealed record GrantRecord {
        public required string TokenDigest { get; init; }
        public required string GroupId { get; init; }
        public required string ToolId { get; init; }
        public required string ExecutableName { get; init; }
        public required string ArgumentDigest { get; init; }
        public Sha256Hex? PolicySha256Hex { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
    }

    private Evaluation Evaluate(CliAuthorizationRequest request) {
        var scope = ResolveSession(request.Token);
        if (scope is null) {
            return new Evaluation(CliAuthorizationDecision.Deny(
                "Auth.Token",
                "CLI 授权 token 无效或已过期；通过 jcc tool call 重新发起，不要手工拼接环境变量。"));
        }

        if (request.ScopeOnly) {
            return new Evaluation(CliToolPolicyEvaluator.EvaluateScopeOnly(scope, request.ToolId));
        }

        LoadedCliToolPolicy loaded;
        try {
            var cacheKey = request.PolicyImagePath + "|" + request.ExecutableName;
            loaded = _policyCache.TryGetValue(cacheKey, out var cached)
                ? cached
                : LoadAndCachePolicy(cacheKey, request.PolicyImagePath, request.ExecutableName);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                         or InvalidOperationException or BadImageFormatException) {
            return new Evaluation(CliAuthorizationDecision.Deny(
                "Policy.Load",
                $"无法读取目标 exe 的内嵌权限策略：{ex.Message}；重新编译工具组并检查 policy.yaml 是否嵌入。"));
        }

        if (_enforcePolicyTrust) {
            string? trustError;
            try {
                trustError = CliToolPolicyTrustCatalog.Default.Verify(
                    loaded.Manifest.PolicyId, loaded.Sha256Hex, request.ExecutableName);
            } catch (Exception ex) when (ex is IOException or InvalidOperationException or YamlException) {
                trustError = $"信任目录不可用：{ex.Message}";
            }
            if (trustError is not null) {
                return new Evaluation(CliAuthorizationDecision.Deny(
                    "Policy.Trust",
                    $"{trustError}；重新编译工具组并运行 Generate-CliToolPolicies.py 刷新 policy_trust.yaml。"));
            }
        }

        var decision = CliToolPolicyEvaluator.Evaluate(
            loaded.Manifest,
            scope,
            request.GroupId,
            request.ExecutableName,
            request.ToolId,
            request.Arguments);
        return new Evaluation(decision, loaded.Manifest, loaded.Sha256Hex);
    }

    /// <summary>
    /// 签发一次性 grant — 绑定参数摘要、exe 身份、令牌摘要与策略哈希；兑换即失效。
    /// </summary>
    private GrantId IssueGrant(CliAuthorizationRequest request, Evaluation evaluation) {
        PruneExpiredGrants();
        var grantId = GrantId.From(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
        _grants[grantId] = new GrantRecord {
            TokenDigest = DigestToken(request.Token),
            GroupId = request.GroupId,
            ToolId = request.ToolId,
            ExecutableName = request.ExecutableName,
            ArgumentDigest = DigestArguments(request.Arguments) ?? "",
            PolicySha256Hex = evaluation.PolicySha256Hex,
            ExpiresAt = _timeProvider.GetUtcNow() + GrantLifetime
        };
        return grantId;
    }

    /// <summary>
    /// 兑换 grant — 先摘除再校验（重放/绑定不符都会消耗 grant），任一步不符立即 fail-closed。
    /// </summary>
    private Evaluation EvaluateRedemption(CliAuthorizationRequest request) {
        var scope = ResolveSession(request.Token);
        if (scope is null) {
            return new Evaluation(CliAuthorizationDecision.Deny(
                "Auth.Token",
                "CLI 授权 token 无效或已过期；通过 jcc tool call 重新发起，不要手工拼接环境变量。"));
        }
        if (request.GrantId is null || request.GrantId.Value.IsEmpty
            || !_grants.TryRemove(request.GrantId.Value, out var grant)) {
            return new Evaluation(CliAuthorizationDecision.Deny(
                "Grant.Unknown",
                "grant 不存在或已被使用；每次执行都必须重新申请授权，禁止重放旧凭据。"));
        }
        if (_timeProvider.GetUtcNow() > grant.ExpiresAt) {
            return new Evaluation(CliAuthorizationDecision.Deny(
                "Grant.Expired",
                $"grant 已过期（有效期 {GrantLifetime.TotalSeconds:0} 秒）；重新发起授权。"));
        }
        if (!FixedTimeEquals(grant.TokenDigest, DigestToken(request.Token))) {
            return new Evaluation(CliAuthorizationDecision.Deny(
                "Grant.Mismatch",
                "grant 不属于当前会话；跨会话复用凭据已拒绝。"));
        }
        if (!string.Equals(grant.GroupId, request.GroupId, StringComparison.Ordinal)
            || !string.Equals(grant.ToolId, request.ToolId, StringComparison.Ordinal)
            || !string.Equals(grant.ExecutableName, request.ExecutableName, StringComparison.OrdinalIgnoreCase)) {
            return new Evaluation(CliAuthorizationDecision.Deny(
                "Grant.Mismatch",
                "grant 绑定的工具或 exe 与本次调用不一致；重新发起授权。"));
        }
        if (!string.Equals(grant.ArgumentDigest, DigestArguments(request.Arguments) ?? "", StringComparison.Ordinal)) {
            return new Evaluation(CliAuthorizationDecision.Deny(
                "Grant.Mismatch",
                "grant 绑定的参数与本次调用不一致；授权后不得改参，重新发起授权。"));
        }
        if (grant.PolicySha256Hex is { } expectedPolicyHash) {
            Sha256Hex actualHash;
            try {
                var cacheKey = request.PolicyImagePath + "|" + request.ExecutableName;
                var loaded = _policyCache.TryGetValue(cacheKey, out var cached)
                    ? cached
                    : LoadAndCachePolicy(cacheKey, request.PolicyImagePath, request.ExecutableName);
                actualHash = loaded.Sha256Hex;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                             or InvalidOperationException or BadImageFormatException) {
                return new Evaluation(CliAuthorizationDecision.Deny(
                    "Grant.Policy",
                    $"兑换时无法复核策略哈希：{ex.Message}；重新编译工具组后再执行。"));
            }
            if (!FixedTimeEquals(expectedPolicyHash.Value, actualHash.Value)) {
                return new Evaluation(CliAuthorizationDecision.Deny(
                    "Grant.Policy",
                    "策略内容在授权与执行之间发生变化；grant 已作废，重新发起授权。"));
            }
        }
        return new Evaluation(CliAuthorizationDecision.Allow("Grant.Redeemed"));
    }

    private void PruneExpiredGrants() {
        var now = _timeProvider.GetUtcNow();
        foreach (var pair in _grants) {
            if (now > pair.Value.ExpiresAt) _grants.TryRemove(pair.Key, out _);
        }
    }

    private static string DigestToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static bool FixedTimeEquals(string expectedHex, string actualHex) {
        var expected = Encoding.UTF8.GetBytes(expectedHex);
        var actual = Encoding.UTF8.GetBytes(actualHex);
        return expected.Length == actual.Length
            && CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    /// <summary>写一行审计；未配置路径或写盘失败都不改变授权判定（审计是旁路，不是门禁）。</summary>
    private void WriteAudit(CliAuthorizationRequest request, Evaluation evaluation, CliAuthorizationResponse response) {
        var path = Environment.GetEnvironmentVariable(CliAuthorizationEnvironment.AuditLogVariable);
        if (string.IsNullOrWhiteSpace(path)) return;

        var scope = ResolveSession(request.Token);
        var entry = new CliAuthorizationAuditEntry {
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
            AgentId = scope?.AgentId,
            SessionId = scope?.SessionId,
            PermissionMode = scope?.PermissionMode,
            GroupId = request.GroupId,
            ToolId = request.ToolId,
            ExecutableName = request.ExecutableName,
            PolicyId = evaluation.Policy?.PolicyId,
            PolicyVersion = evaluation.Policy?.PolicyVersion,
            ArgumentDigest = DigestArguments(request.Arguments),
            ParameterNames = request.Arguments.Count == 0
                ? null
                : request.Arguments.Keys.Order(StringComparer.Ordinal).ToArray(),
            Allowed = response.Allowed,
            Layer = response.Layer,
            Reason = response.Reason
        };
        try {
            var line = JsonSerializer.Serialize(entry, CliNodeJsonContext.Default.CliAuthorizationAuditEntry);
            File.AppendAllText(path, line + Environment.NewLine);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Debug.WriteLine($"[CLI-AUDIT] 审计写入失败（不影响判定）: {ex.Message}");
        }
    }

    private static string? DigestArguments(Dictionary<string, string> arguments) {
        if (arguments.Count == 0) return null;
        var canonical = string.Join('\n', arguments
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Key + "=" + pair.Value));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private LoadedCliToolPolicy LoadAndCachePolicy(string cacheKey, string path, string executableName) {
        var loaded = CliToolPolicyResourceReader.LoadWithHashFromExecutable(path, executableName);
        _policyCache[cacheKey] = loaded;
        return loaded;
    }

    private CliAuthorizationScope? ResolveSession(string candidateToken) {
        if (string.IsNullOrEmpty(candidateToken)) return null;
        var candidateBytes = Encoding.UTF8.GetBytes(candidateToken);
        foreach (var pair in _sessions) {
            var expectedBytes = Encoding.UTF8.GetBytes(pair.Key);
            if (candidateBytes.Length == expectedBytes.Length
                && CryptographicOperations.FixedTimeEquals(candidateBytes, expectedBytes)) {
                return pair.Value;
            }
        }
        return null;
    }

    private static CliAuthorizationResponse ToResponse(CliAuthorizationDecision decision) => new() {
        Allowed = decision.Allowed,
        Reason = decision.Reason,
        Layer = decision.Layer
    };
}
