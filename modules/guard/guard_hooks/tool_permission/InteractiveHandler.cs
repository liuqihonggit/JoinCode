namespace Core.Hooks.ToolPermission.Handlers;

/// <summary>
/// 权限持久化接口 — 将用户授权产生的权限更新写入持久存储
/// </summary>
public interface IPermissionPersistence {
    /// <summary>
    /// 异步持久化权限更新列表
    /// </summary>
    /// <param name="updates">权限更新列表</param>
    /// <param name="cancellationToken">取消令牌</param>
    Task PersistPermissionUpdatesAsync(List<PermissionUpdate> updates, CancellationToken cancellationToken = default);
}

/// <summary>
/// 交互式权限请求参数 — 描述一次需要用户交互确认的权限决策上下文
/// </summary>
public sealed record InteractivePermissionParams {
    /// <summary>权限上下文</summary>
    public required PermissionContext Context { get; init; }
    /// <summary>展示给用户的描述文本</summary>
    public required string Description { get; init; }
    /// <summary>权限询问决策结果</summary>
    public required PermissionAskDecision Result { get; init; }
    /// <summary>是否在弹出对话框前等待自动化检查完成</summary>
    public bool AwaitAutomatedChecksBeforeDialog { get; init; }
    /// <summary>桥接回调（与前端通信），可为空</summary>
    public IPermissionCallbacks? BridgeCallbacks { get; init; }
    /// <summary>权限持久化器，可为空</summary>
    public IPermissionPersistence? PermissionPersistence { get; init; }
    /// <summary>权限钩子执行器</summary>
    public required IPermissionHookExecutor HookExecutor { get; init; }
    /// <summary>命令分类器，可为空</summary>
    public ICommandClassifier? Classifier { get; init; }
    /// <summary>自动模式分类器，可为空</summary>
    public IAutoModeClassifier? AutoModeClassifier { get; init; }
}

/// <summary>
/// 交互式权限处理器 — 将权限询问推入队列并编排钩子、分类器、桥接回调的并行执行
/// </summary>
public sealed partial class InteractiveHandler : ServiceEntity {
    private readonly ILogger<InteractiveHandler>? _logger;
    private readonly IClockService _clock;

    /// <summary>
    /// 构造交互式权限处理器
    /// </summary>
    /// <param name="logger">日志器，可为空</param>
    /// <param name="clock">时钟服务，可为空则使用系统时钟</param>
    public InteractiveHandler(ILogger<InteractiveHandler>? logger = null, IClockService? clock = null) {
        _logger = logger;
        _clock = clock ?? SystemClockService.Instance;
    }

    /// <summary>
    /// 处理交互式权限请求 — 推入队列、设置桥接回调、并行触发钩子与分类器检查
    /// </summary>
    /// <param name="params">交互式权限参数</param>
    /// <param name="resolve">权限决策回调</param>
    public void Handle(InteractivePermissionParams @params, Action<PermissionDecision> resolve) {
        var ctx = @params.Context;
        var resolveOnce = new ResolveOnce<PermissionDecision>(resolve);
        var userInteracted = false;
        var permissionPromptStartTimeMs = Environment.TickCount;
        var displayInput = @params.Result.UpdatedInput ?? ctx.Input;

        var queueItem = new PermissionQueueItem {
            ToolUseId = ctx.ToolUseId,
            ToolName = ctx.ToolName,
            Description = @params.Description,
            Input = displayInput,
            PermissionResult = CreatePermissionResult(@params.Result),
            PermissionPromptStartTime = _clock.GetUtcNowOffset(),
            ClassifierCheckInProgress = @params.Result.PendingClassifierCheck != null && !@params.AwaitAutomatedChecksBeforeDialog,
            OnUserInteraction = () => HandleUserInteractionAsync(() => userInteracted = true, permissionPromptStartTimeMs),
            OnAbort = () => AbortFromQueueAsync(ctx, resolveOnce, permissionPromptStartTimeMs),
            OnAllow = (updatedInput, permissionUpdates, feedback) =>
                AllowFromQueueAsync(ctx, resolveOnce, displayInput, updatedInput, permissionUpdates, feedback, permissionPromptStartTimeMs),
            OnReject = feedback => RejectFromQueueAsync(ctx, resolveOnce, feedback, permissionPromptStartTimeMs),
            RecheckPermission = async () => {
                return null;
            }
        };

        ctx.PushToQueue(queueItem);

        SetupBridgeCallbacks(@params, resolveOnce, permissionPromptStartTimeMs, displayInput);

        if (!@params.AwaitAutomatedChecksBeforeDialog) {
            _ = ExecuteHooksAsync(@params, resolveOnce, permissionPromptStartTimeMs, userInteracted).WaitAsync(FeatureFlagCatalog.GetTimeSpan("InteractiveHandler.WaitTimeoutMs")).ConfigureAwait(false);
        }

        if (@params.Result.PendingClassifierCheck != null && !@params.AwaitAutomatedChecksBeforeDialog) {
            _ = ExecuteClassifierAsync(@params, resolveOnce, permissionPromptStartTimeMs, userInteracted).WaitAsync(FeatureFlagCatalog.GetTimeSpan("InteractiveHandler.WaitTimeout1Ms")).ConfigureAwait(false);
        }
    }

    private static Task HandleUserInteractionAsync(Action markInteracted, int permissionPromptStartTimeMs) {
        var GRACE_PERIOD_MS = FeatureFlagCatalog.GetInt("InteractiveHandler.GracePeriodMs");
        if (Environment.TickCount - permissionPromptStartTimeMs < GRACE_PERIOD_MS) {
            return Task.CompletedTask;
        }

        markInteracted();
        return Task.CompletedTask;
    }

    private static Task AbortFromQueueAsync(
        PermissionContext ctx, ResolveOnce<PermissionDecision> resolveOnce, int permissionPromptStartTimeMs) {
        if (!resolveOnce.Claim()) return Task.CompletedTask;

        ctx.LogDecision(
            new RejectDecisionArgs {
                RejectionSource = new PermissionRejectionSource {
                    Type = PermissionDecisionSourceType.UserAbort
                }
            },
            permissionPromptStartTimeMs);

        resolveOnce.Resolve(ctx.CancelAndAbort());
        return Task.CompletedTask;
    }

    private static async Task AllowFromQueueAsync(
        PermissionContext ctx,
        ResolveOnce<PermissionDecision> resolveOnce,
        Dictionary<string, JsonElement> displayInput,
        Dictionary<string, JsonElement>? updatedInput,
        List<PermissionUpdate>? permissionUpdates,
        string? feedback,
        int permissionPromptStartTimeMs) {
        if (!resolveOnce.Claim()) return;

        var decision = await ctx.HandleUserAllowAsync(
            updatedInput ?? displayInput,
            permissionUpdates ?? new List<PermissionUpdate>(),
            feedback,
            permissionPromptStartTimeMs).ConfigureAwait(false);

        resolveOnce.Resolve(decision);
    }

    private static async Task RejectFromQueueAsync(
        PermissionContext ctx,
        ResolveOnce<PermissionDecision> resolveOnce,
        string? feedback,
        int permissionPromptStartTimeMs) {
        if (!resolveOnce.Claim()) return;

        ctx.LogDecision(
            new RejectDecisionArgs {
                RejectionSource = new PermissionRejectionSource {
                    Type = PermissionDecisionSourceType.UserReject,
                    HasFeedback = !string.IsNullOrEmpty(feedback)
                }
            },
            permissionPromptStartTimeMs);

        resolveOnce.Resolve(ctx.CancelAndAbort(feedback));
    }

    private void SetupBridgeCallbacks(
        InteractivePermissionParams @params,
        ResolveOnce<PermissionDecision> resolveOnce,
        int permissionPromptStartTimeMs,
        Dictionary<string, JsonElement> displayInput) {
        if (@params.BridgeCallbacks == null) return;

        var ctx = @params.Context;
        var bridgeRequestId = RequestId.New();

        // PermissionUpdate → PermissionCallbackUpdate 映射
        var bridgeSuggestions = @params.Result.Suggestions?.ConvertAll(s =>
            new PermissionCallbackUpdate {
                ToolName = s.ToolName.Value,
                PermissionMode = s.Action,
            });

        @params.BridgeCallbacks.SendRequest(
            bridgeRequestId,
            ctx.ToolName,
            displayInput,
            ctx.ToolUseId,
            @params.Description,
            bridgeSuggestions,
            @params.Result.BlockedPath);

        var unsubscribe = @params.BridgeCallbacks.OnResponse(bridgeRequestId, response =>
            HandleBridgeResponseAsync(@params, resolveOnce, permissionPromptStartTimeMs, displayInput, response));

        ctx.CancellationToken.Register(() => {
            @params.BridgeCallbacks?.CancelRequest(bridgeRequestId);
            unsubscribe?.Invoke();
        });
    }

    private async Task HandleBridgeResponseAsync(
        InteractivePermissionParams @params,
        ResolveOnce<PermissionDecision> resolveOnce,
        int permissionPromptStartTimeMs,
        Dictionary<string, JsonElement> displayInput,
        PermissionCallbackResponse response) {
        if (!resolveOnce.Claim()) return;

        var ctx = @params.Context;
        ctx.RemoveFromQueue();

        if (response.Behavior == PermissionBehaviorEnumConstants.Allow) {
            await ApplyBridgeAllowAsync(@params, ctx, resolveOnce, permissionPromptStartTimeMs, displayInput, response).ConfigureAwait(false);
            return;
        }

        ctx.LogDecision(
            new RejectDecisionArgs {
                RejectionSource = new PermissionRejectionSource {
                    Type = PermissionDecisionSourceType.UserReject,
                    HasFeedback = !string.IsNullOrEmpty(response.Message)
                }
            },
            permissionPromptStartTimeMs);

        resolveOnce.Resolve(ctx.CancelAndAbort(response.Message));
    }

    private async Task ApplyBridgeAllowAsync(
        InteractivePermissionParams @params,
        PermissionContext ctx,
        ResolveOnce<PermissionDecision> resolveOnce,
        int permissionPromptStartTimeMs,
        Dictionary<string, JsonElement> displayInput,
        PermissionCallbackResponse response) {
        // PermissionCallbackUpdate → PermissionUpdate 映射 — 外部回传工具名按宽松边界解析，非法条目丢弃。
        List<PermissionUpdate>? permissionUpdates = null;
        if (response.UpdatedPermissions is { Count: > 0 } bridgeUpdates) {
            permissionUpdates = [];
            foreach (var u in bridgeUpdates) {
                if (!ToolName.TryParse(u.ToolName, out var toolName)) continue;
                permissionUpdates.Add(new PermissionUpdate {
                    ToolName = toolName,
                    Action = u.PermissionMode ?? string.Empty,
                    Destination = string.Empty,
                });
            }
        }

        if (permissionUpdates?.Count > 0 && @params.PermissionPersistence != null) {
            try {
                await @params.PermissionPersistence.PersistPermissionUpdatesAsync(
                    permissionUpdates, ctx.CancellationToken).ConfigureAwait(false);
            } catch (Exception ex) {
                _logger?.LogError(ex, "持久化权限更新失败: Tool={ToolName}", ctx.ToolName);
            }
        }

        ctx.LogDecision(
            new AcceptDecisionArgs {
                ApprovalSource = new PermissionApprovalSource {
                    Type = PermissionDecisionSourceType.User,
                    Permanent = permissionUpdates?.Count > 0
                }
            },
            permissionPromptStartTimeMs);

        resolveOnce.Resolve(ctx.BuildAllow(response.UpdatedInput ?? displayInput));
    }

    private async Task ExecuteHooksAsync(
        InteractivePermissionParams @params,
        ResolveOnce<PermissionDecision> resolveOnce,
        int permissionPromptStartTimeMs,
        bool userInteracted) {
        var ctx = @params.Context;

        if (resolveOnce.IsResolved() || userInteracted) return;

        try {
            await foreach (var hookResult in @params.HookExecutor.ExecuteHooksAsync(
                ctx.ToolName,
                ctx.ToolUseId,
                ctx.Input,
                null,
                @params.Result.Suggestions,
                ctx.CancellationToken)) {
                if (resolveOnce.IsResolved() || userInteracted) return;

                if (hookResult.PermissionRequestResult != null) {
                    if (!resolveOnce.Claim()) return;

                    ctx.RemoveFromQueue();

                    var result = hookResult.PermissionRequestResult;
                    if (result.Behavior == PermissionBehavior.Allow) {
                        var finalInput = result.UpdatedInput ?? @params.Result.UpdatedInput ?? ctx.Input;
                        var decision = await ctx.HandleHookAllowAsync(
                            finalInput,
                            result.UpdatedPermissions ?? new List<PermissionUpdate>(),
                            permissionPromptStartTimeMs).ConfigureAwait(false);
                        resolveOnce.Resolve(decision);
                    } else {
                        ctx.LogDecision(
                            new RejectDecisionArgs {
                                RejectionSource = new PermissionRejectionSource {
                                    Type = PermissionDecisionSourceType.Hook,
                                    HookName = hookResult.HookName,
                                    Reason = result.Message
                                }
                            },
                            permissionPromptStartTimeMs);

                        resolveOnce.Resolve(ctx.BuildDeny(
                            result.Message ?? "Permission denied by hook",
                            new HookDecisionReason {
                                HookName = hookResult.HookName,
                                Reason = result.Message
                            }));
                    }

                    return;
                }
            }
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            _logger?.LogError(ex, "异步 Hook 执行失败: Tool={ToolName}", ctx.ToolName);
        }
    }

    private async Task ExecuteClassifierAsync(
        InteractivePermissionParams @params,
        ResolveOnce<PermissionDecision> resolveOnce,
        int permissionPromptStartTimeMs,
        bool userInteracted) {
        var ctx = @params.Context;

        if (@params.Result.PendingClassifierCheck == null) return;
        if (resolveOnce.IsResolved() || userInteracted) return;

        try {
            var command = ExtractCommand(ctx.Input);
            if (string.IsNullOrEmpty(command)) return;

            var (autoApproved, matchedRule) = await EvaluateAutoApprovalAsync(@params, ctx, command).ConfigureAwait(false);

            if (resolveOnce.IsResolved() || userInteracted) return;
            if (autoApproved) {
                if (!resolveOnce.Claim()) return;

                ctx.UpdateQueueItem(item => {
                    item.ClassifierCheckInProgress = false;
                    item.ClassifierAutoApproved = true;
                    item.ClassifierMatchedRule = matchedRule;
                });

                var decision = await ctx.HandleUserAllowAsync(
                    @params.Result.UpdatedInput ?? ctx.Input,
                    new List<PermissionUpdate>(),
                    permissionPromptStartTimeMs: permissionPromptStartTimeMs,
                    decisionReason: new ClassifierPermissionDecisionReason {
                        Classifier = "BashClassifier",
                        Reason = matchedRule ?? "auto-approved"
                    }).ConfigureAwait(false);

                resolveOnce.Resolve(decision);
            } else {
                ctx.UpdateQueueItem(item => {
                    item.ClassifierCheckInProgress = false;
                });
            }
        } catch (OperationCanceledException) {
            ctx.UpdateQueueItem(item => {
                item.ClassifierCheckInProgress = false;
            });
        } catch (Exception ex) {
            _logger?.LogError(ex, "异步分类器检查失败: Tool={ToolName}", ctx.ToolName);

            ctx.UpdateQueueItem(item => {
                item.ClassifierCheckInProgress = false;
            });
        }
    }

    private static async Task<(bool AutoApproved, string? MatchedRule)> EvaluateAutoApprovalAsync(
        InteractivePermissionParams @params, PermissionContext ctx, string command) {
        var workingDir = Environment.CurrentDirectory;
        var autoApproved = false;
        string? matchedRule = null;

        if (@params.Classifier != null) {
            var classification = @params.Classifier.Classify(
                ShellCommand.Parse(command),
                workingDir);

            if (classification.Category == CommandCategory.ReadOnly) {
                autoApproved = true;
                matchedRule = "read-only command";
            }
        }

        if (!autoApproved && @params.AutoModeClassifier != null) {
            var request = new ClassificationRequest {
                ToolName = ctx.ToolName,
                Parameters = ctx.Input,
                OperationType = OperationType.Execute
            };

            var result = await @params.AutoModeClassifier.ClassifyAsync(request, ctx.CancellationToken).ConfigureAwait(false);

            if (result.Action == SecurityAction.AutoApprove && ShouldAutoApprove(result.Confidence)) {
                autoApproved = true;
                matchedRule = result.Reason;
            }
        }

        return (autoApproved, matchedRule);
    }

    /// <summary>自动批准的置信度阈值 — 分类器置信度 ≥ 此值且 Action=AutoApprove 时自动放行。</summary>
    internal static readonly double AutoApproveConfidenceThreshold = FeatureFlagCatalog.GetDouble("InteractiveHandler.AutoApproveConfidenceThreshold"); // yaml默认 0.85

    /// <summary>
    /// 判断给定置信度是否达到自动批准阈值 — 纯函数,无副作用,便于边界测试。
    /// </summary>
    /// <param name="confidence">分类器输出的置信度,范围通常为 [0.0, 1.0]。</param>
    /// <param name="threshold">自动批准阈值,默认 <see cref="AutoApproveConfidenceThreshold"/>。</param>
    /// <returns>置信度 ≥ 阈值时返回 true;NaN 永远返回 false(IEEE 754 语义)。</returns>
    internal static bool ShouldAutoApprove(double confidence, double? threshold = null) {
        if (confidence < 0.0 || confidence > 1.0) throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "置信度必须在 [0, 1]");
        var effectiveThreshold = threshold ?? AutoApproveConfidenceThreshold;
        if (effectiveThreshold < 0.0 || effectiveThreshold > 1.0) throw new ArgumentOutOfRangeException(nameof(threshold), effectiveThreshold, "阈值必须在 [0, 1]");
        return confidence >= effectiveThreshold;
    }

    internal static string? ExtractCommand(Dictionary<string, JsonElement> input) {
        ArgumentNullException.ThrowIfNull(input);
        if (input.TryGetValue("command", out var cmd) && cmd.ValueKind == JsonValueKind.String)
            return cmd.GetString();
        return null;
    }

    internal static PermissionResult CreatePermissionResult(PermissionDecision result) {
        ArgumentNullException.ThrowIfNull(result);
        return result switch {
            PermissionAllowDecision => PermissionResult.Granted(),
            PermissionDenyDecision d => PermissionResult.Denied(d.Message),
            PermissionAskDecision a => PermissionResult.PendingConfirmation(a.Message ?? "需要用户确认"),
            _ => PermissionResult.PendingConfirmation("需要用户确认")
        };
    }
}