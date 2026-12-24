
namespace Core.Bridge;

/// <summary>
/// 桥接远程核心(v1) — partial 类,负责注册 v1 传输回调
/// </summary>
public static partial class BridgeRemoteCore {
    /// <summary>
    /// 注册 v1 传输回调 — 对齐 TS 端 wireTransport
    /// </summary>
    internal static void WireV1TransportCallbacks(
        IReplBridgeTransport transport, SessionId sessionId, BridgeCoreParams parameters, BridgeInitState state,
        BridgeWorkPollLoop pollLoop, ILogger? logger, CancellationToken ct) {
        transport.SetOnConnect(() => HandleV1Connected(transport, sessionId, parameters, state, pollLoop, logger));
        transport.SetOnData(data => HandleV1Data(data, transport, sessionId, parameters, state, ct));
        transport.SetOnClose(code => HandleV1Closed(code ?? 0, transport, sessionId, parameters, state, pollLoop, logger));
    }

    private static void HandleV1Connected(IReplBridgeTransport transport, SessionId sessionId, BridgeCoreParams parameters, BridgeInitState state, BridgeWorkPollLoop pollLoop, ILogger? logger) {
        if (state.TornDown) return;
        if (pollLoop.CurrentTransport != transport) return;
        logger?.LogInformation("Bridge v1: 传输已连接");
        var currentToken = parameters.GetAccessToken();
        if (!string.IsNullOrEmpty(currentToken)) {
            Environment.SetEnvironmentVariable(JccEnvVar.SessionAccessToken.ToValue(), currentToken);
        }
        if (!state.InitialFlushDone && parameters.InitialMessages is { Length: > 0 }) {
            state.InitialFlushDone = true;
            _ = FlushHistoryAsync(parameters.InitialMessages, parameters.InitialHistoryCap, parameters.ToSDKMessages,
                transport, sessionId, state.InitCts.Token, parameters.PreviouslyFlushedUUIDs)
                .ContinueWith(task => {
                    if (task.IsFaulted) logger?.LogError("Bridge v1: flushHistory 失败: {Message}", task.Exception?.InnerException?.Message);
                    if (state.TornDown) return;
                    DrainFlushGate(state.FlushGate, state.RecentPostedUUIDs, parameters.ToSDKMessages, transport, sessionId, state.InitCts.Token);
                    parameters.OnStateChange?.Invoke(BridgeState.Connected, null);
                }, state.InitCts.Token);
        } else if (!state.FlushGate.Active) {
            parameters.OnStateChange?.Invoke(BridgeState.Connected, null);
        }
    }

    private static void HandleV1Data(string data, IReplBridgeTransport transport, SessionId sessionId, BridgeCoreParams parameters, BridgeInitState state, CancellationToken ct) {
        BridgeMessaging.HandleIngressMessage(data, state.RecentPostedUUIDs, state.RecentInboundUUIDs,
            onInboundMessage: parameters.OnInboundMessage,
            onPermissionResponse: parameters.OnPermissionResponse,
            onControlRequest: async request => {
                var handlers = new ServerControlRequestHandlers {
                    Transport = transport, SessionId = sessionId, OutboundOnly = parameters.OutboundOnly,
                    OnInterrupt = parameters.OnInterrupt, OnSetModel = parameters.OnSetModel,
                    OnSetMaxThinkingTokens = parameters.OnSetMaxThinkingTokens, OnSetPermissionMode = parameters.OnSetPermissionMode,
                };
                await BridgeMessaging.HandleServerControlRequestAsync(request, handlers, ct).ConfigureAwait(false);
            });
    }

    private static void HandleV1Closed(int code, IReplBridgeTransport transport, SessionId sessionId, BridgeCoreParams parameters, BridgeInitState state, BridgeWorkPollLoop pollLoop, ILogger? logger) {
        if (pollLoop.CurrentTransport != transport) return;
        logger?.LogWarning("Bridge v1: 传输永久关闭 (code={Code})", code);
        var closedSeq = transport.GetLastSequenceNum();
        if (closedSeq > state.LastTransportSequenceNum) state.LastTransportSequenceNum = closedSeq;
        pollLoop.ClearTransport();
        pollLoop.Wake();
        var dropped = state.FlushGate.Drop();
        if (dropped > 0) logger?.LogDebug("Bridge v1: 传输关闭时丢弃 {Count} 条排队消息 (code={Code})", dropped, code);
        if (code == 1000) {
            parameters.OnStateChange?.Invoke(BridgeState.Failed, "session ended");
            return;
        }
        parameters.OnStateChange?.Invoke(BridgeState.Reconnecting, $"Transport closed (code {code}), reconnecting...");
        _ = FireAndForgetTask<Unit>.Run(async ct => {
            try {
                var handle = BridgeHandle.GetHandle() as V1BridgeHandle;
                if (handle is not null) {
                    var reconnected = await handle.ReconnectAsync(state.InitCts.Token).ConfigureAwait(false);
                    if (!reconnected && !state.TornDown) {
                        logger?.LogError("Bridge v1: 环境重连失败");
                        parameters.OnStateChange?.Invoke(BridgeState.Failed, "Reconnect failed");
                    }
                }
            } catch (Exception ex) {
                logger?.LogError(ex, "Bridge v1: 重连异常");
                if (!state.TornDown) parameters.OnStateChange?.Invoke(BridgeState.Failed, $"Reconnect error: {ex.Message}");
            }
        }, "bridge-v1-reconnect");
    }
}