namespace Core.Bridge;

/// <summary>
/// 控制请求处理器
/// 处理来自 IDE 的控制命令
/// </summary>
public sealed class ControlRequestHandler : IMessageHandler {
    /// <summary>消息类型: control_request</summary>
    public string MessageType => "control_request";

    private static readonly FrozenDictionary<string, Func<ControlRequest, MessageHandlerContext, CancellationToken, Task<ControlResponse>>> CommandHandlers = new Dictionary<string, Func<ControlRequest, MessageHandlerContext, CancellationToken, Task<ControlResponse>>>(StringComparer.OrdinalIgnoreCase) {
        ["ping"] = HandlePingAsync,
        ["getStatus"] = HandleGetStatusAsync,
        ["clearCache"] = HandleClearCacheAsync,
        ["reloadSkills"] = HandleReloadSkillsAsync
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 处理控制请求 — 分发到 ping/getStatus/clearCache/reloadSkills 子命令
    /// </summary>
    /// <param name="message">Bridge 消息</param>
    /// <param name="context">消息处理器上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>控制响应消息</returns>
    public async Task<BridgeMessage> HandleAsync(BridgeMessage message, MessageHandlerContext context, CancellationToken cancellationToken = default) {
        context.Logger?.LogInformation("[ControlRequestHandler] 处理控制请求");

        if (message is not ControlRequest request) {
            return new ErrorMessage {
                Code = -32600,
                Message = "Invalid control_request"
            };
        }

        if (CommandHandlers.TryGetValue(request.Command, out var handler)) {
            return await handler(request, context, cancellationToken).ConfigureAwait(false);
        }

        return new ControlResponse {
            Id = Guid.NewGuid().ToString("N"),
            RequestId = RequestId.From(request.Id),
            Success = false,
            Error = $"Unknown command: {request.Command}"
        };
    }

    private static Task<ControlResponse> HandlePingAsync(ControlRequest request, MessageHandlerContext context, CancellationToken cancellationToken) {
        return Task.FromResult(new ControlResponse {
            Id = Guid.NewGuid().ToString("N"),
            RequestId = RequestId.From(request.Id),
            Success = true,
            Result = JsonSerializer.SerializeToElement(new PingTimestampData { Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, BridgeJsonContext.Default.PingTimestampData)
        });
    }

    private static async Task<ControlResponse> HandleGetStatusAsync(ControlRequest request, MessageHandlerContext context, CancellationToken cancellationToken) {
        var toolCount = context.ToolRegistry != null
            ? await context.ToolRegistry.GetCountAsync(cancellationToken).ConfigureAwait(false)
            : 0;
        var skills = context.SkillService is not null
            ? await context.SkillService.GetAvailableSkillsAsync(cancellationToken).ConfigureAwait(false)
            : null;
        var skillCount = skills?.Count ?? 0;
        var status = new ServerStatusData {
            ToolCount = toolCount,
            SkillCount = skillCount,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        return new ControlResponse {
            Id = Guid.NewGuid().ToString("N"),
            RequestId = RequestId.From(request.Id),
            Success = true,
            Result = JsonSerializer.SerializeToElement(status, BridgeJsonContext.Default.ServerStatusData)
        };
    }

    private static async Task<ControlResponse> HandleClearCacheAsync(ControlRequest request, MessageHandlerContext context, CancellationToken cancellationToken) {
        // 接入 ICacheService 清理缓存
        if (context.CacheService != null) {
            await context.CacheService.ClearAsync(cancellationToken).ConfigureAwait(false);
            context.Logger?.LogInformation("[ControlRequestHandler] 缓存已清理");
        } else {
            context.Logger?.LogWarning("[ControlRequestHandler] 缓存服务不可用，跳过清理");
        }

        return new ControlResponse {
            Id = Guid.NewGuid().ToString("N"),
            RequestId = RequestId.From(request.Id),
            Success = true,
            Result = JsonSerializer.SerializeToElement(new CacheClearedData { Cleared = true }, BridgeJsonContext.Default.CacheClearedData)
        };
    }

    private static async Task<ControlResponse> HandleReloadSkillsAsync(ControlRequest request, MessageHandlerContext context, CancellationToken cancellationToken) {
        // 接入 ISkillService 重新加载技能
        if (context.SkillService != null) {
            var ctx = new ExecutionContext(cancellationToken);
            var reloaded = await context.SkillService.ReloadAsync(skillName: null, ctx, cancellationToken).ConfigureAwait(false);
            context.Logger?.LogInformation("[ControlRequestHandler] 技能重新加载: {Result}", reloaded ? "成功" : "失败");
        } else {
            context.Logger?.LogWarning("[ControlRequestHandler] 技能服务不可用，跳过重新加载");
        }

        return new ControlResponse {
            Id = Guid.NewGuid().ToString("N"),
            RequestId = RequestId.From(request.Id),
            Success = true,
            Result = JsonSerializer.SerializeToElement(new SkillsReloadedData { Reloaded = true }, BridgeJsonContext.Default.SkillsReloadedData)
        };
    }
}
