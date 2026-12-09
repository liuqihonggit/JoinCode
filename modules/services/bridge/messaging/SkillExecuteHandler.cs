namespace Core.Bridge;

/// <summary>
/// 技能执行处理器
/// 执行指定的技能
/// </summary>
public sealed class SkillExecuteHandler : IMessageHandler {
    /// <summary>消息类型: skill/execute</summary>
    public string MessageType => "skill/execute";

    /// <summary>
    /// 处理技能执行请求 — 从 SkillService 查找并执行指定技能
    /// </summary>
    /// <param name="message">Bridge 消息</param>
    /// <param name="context">消息处理器上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>技能执行响应消息</returns>
    public async Task<BridgeMessage> HandleAsync(BridgeMessage message, MessageHandlerContext context, CancellationToken cancellationToken = default) {
        context.Logger?.LogInformation("[SkillExecuteHandler] 处理技能执行请求");

        if (message is not SkillExecuteRequest request) {
            return new ErrorMessage {
                Code = -32600,
                Message = "Invalid skill/execute request"
            };
        }

        if (context.SkillService == null) {
            return new ErrorMessage {
                Code = -32603,
                Message = "Skill service not available"
            };
        }

        try {
            var skill = await context.SkillService.GetSkillAsync(request.SkillName, cancellationToken).ConfigureAwait(false);
            if (skill == null) {
                return new SkillExecuteResponse {
                    Id = Guid.NewGuid().ToString("N"),
                    Success = false,
                    Error = $"Skill not found: {request.SkillName}"
                };
            }

            var parameters = request.Parameters ?? new Dictionary<string, JsonElement>();
            var ctx = new ExecutionContext(cancellationToken);
            var result = await context.SkillService.ExecuteAsync(request.SkillName, parameters, ctx).ConfigureAwait(false);

            return new SkillExecuteResponse {
                Id = Guid.NewGuid().ToString("N"),
                Success = result.Success,
                Result = result.Success ? JsonSerializer.SerializeToElement(new SkillOutputData { Output = result.Output }, BridgeJsonContext.Default.SkillOutputData) : null,
                Error = result.ErrorMessage,
                ExecutionTimeMs = result.DurationMs ?? 0
            };
        } catch (Exception ex) {
            context.Logger?.LogError(ex, "[SkillExecuteHandler] 技能执行失败: {SkillName}", request.SkillName);
            return new SkillExecuteResponse {
                Id = Guid.NewGuid().ToString("N"),
                Success = false,
                Error = ex.Message
            };
        }
    }
}
