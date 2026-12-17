namespace JoinCode.Gui.WebHost;

/// <summary>
/// messageFeedback / sessionFeedback 相关的一元 RPC 处理器。
/// <para>从 <see cref="DshRpcDispatcher"/> 拆出的独立职责，Dispatcher 只保留路由表与构造。</para>
/// </summary>
internal sealed class DshFeedbackRpcHandlers {
    private readonly DshHostServices _services;

    /// <summary>构造反馈处理器。</summary>
    public DshFeedbackRpcHandlers(DshHostServices services) {
        _services = services;
    }

    /// <summary>messageFeedback/list：会话反馈列表（会话不存在返回契约错误联合体）</summary>
    public async Task<DshRpcResult> MessageFeedbackList(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshMessageFeedbackListRequest)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"messageFeedback/list 需要 request.sessionId；收到 args={Describe(args)}。");
        }
        if (!await _services.Sessions.ExistsAsync(request.SessionId, cancellationToken)) {
            return Ok(new DshMessageFeedbackListResult {
                Ok = false,
                Error = SerializeFeedbackError(new DshMessageFeedbackSessionNotFoundError { SessionId = request.SessionId }),
            });
        }
        await _services.Feedback.InitializeAsync(cancellationToken);
        return Ok(new DshMessageFeedbackListResult {
            Value = new DshMessageFeedbackListValue { Items = [.. _services.Feedback.List(request.SessionId)] },
        });
    }

    /// <summary>messageFeedback/put：写入/替换反馈（ifVersion 为乐观并发版本，null 期望新建）</summary>
    public async Task<DshRpcResult> MessageFeedbackPut(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshMessageFeedbackPutArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.MessageId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"messageFeedback/put 需要 request.sessionId 与 request.messageId；收到 args={Describe(args)}。");
        }
        if (DshFeedbackRatingExtensions.FromValue(request.Rating) is null) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"messageFeedback/put 的 rating 只接受 positive/negative；收到 \"{request.Rating}\"。");
        }
        if (request.Category is { } category && DshFeedbackCategoryExtensions.FromValue(category) is null) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"messageFeedback/put 的 category 不是 DSH 分类词汇（other/task-result/instruction-following/product-interaction/service-stability/resource-cost/security-privacy-permission）；收到 \"{category}\"。");
        }
        if (request.Note is { } note) {
            if (string.IsNullOrWhiteSpace(note)) {
                return Ok(new DshMessageFeedbackPutResult {
                    Ok = false,
                    Error = SerializeFeedbackError(new DshMessageFeedbackNoteBlankError()),
                });
            }
            var bytes = Encoding.UTF8.GetByteCount(note);
            if (bytes > DshMessageFeedbackStore.MaxNoteBytes) {
                return Ok(new DshMessageFeedbackPutResult {
                    Ok = false,
                    Error = SerializeFeedbackError(new DshMessageFeedbackNoteTooLargeError {
                        MaxBytes = DshMessageFeedbackStore.MaxNoteBytes,
                        ActualBytes = bytes,
                    }),
                });
            }
        }
        if (await ValidateFeedbackTargetAsync(request.SessionId, request.MessageId, cancellationToken) is { } missing) {
            return missing;
        }
        await _services.Feedback.InitializeAsync(cancellationToken);
        var outcome = _services.Feedback.Put(
            request.SessionId,
            request.MessageId,
            request.Rating,
            request.Note,
            request.Category,
            request.IfVersion);
        return outcome.Saved is null
            ? Ok(new DshMessageFeedbackPutResult {
                Ok = false,
                Error = SerializeFeedbackError(new DshMessageFeedbackVersionConflictError { Current = outcome.Current }),
            })
            : Ok(new DshMessageFeedbackPutResult { Value = outcome.Saved });
    }

    private async Task<DshRpcResult?> ValidateFeedbackTargetAsync(
        string sessionId, string messageId, CancellationToken cancellationToken)
    {
        if (!await _services.Sessions.ExistsAsync(sessionId, cancellationToken)) {
            return Ok(new DshMessageFeedbackPutResult {
                Ok = false,
                Error = SerializeFeedbackError(new DshMessageFeedbackSessionNotFoundError { SessionId = sessionId }),
            });
        }
        if (!await _services.Sessions.IsAssistantMessageAsync(sessionId, messageId, cancellationToken)) {
            return Ok(new DshMessageFeedbackPutResult {
                Ok = false,
                Error = SerializeFeedbackError(new DshMessageFeedbackTargetNotFoundError {
                    SessionId = sessionId,
                    MessageId = messageId,
                }),
            });
        }
        return null;
    }

    /// <summary>messageFeedback/delete：按版本删除反馈（目标已不存在返回 absent=true）</summary>
    public async Task<DshRpcResult> MessageFeedbackDelete(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshMessageFeedbackDeleteArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.MessageId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"messageFeedback/delete 需要 request.sessionId、request.messageId 与 request.ifVersion；收到 args={Describe(args)}。");
        }
        if (!await _services.Sessions.ExistsAsync(request.SessionId, cancellationToken)) {
            return Ok(new DshMessageFeedbackDeleteResult {
                Ok = false,
                Error = SerializeFeedbackError(new DshMessageFeedbackSessionNotFoundError { SessionId = request.SessionId }),
            });
        }
        await _services.Feedback.InitializeAsync(cancellationToken);
        var outcome = _services.Feedback.Delete(request.SessionId, request.MessageId, request.IfVersion);
        return outcome.Removed
            ? Ok(new DshMessageFeedbackDeleteResult { Value = new DshMessageFeedbackDeleteValue() })
            : Ok(new DshMessageFeedbackDeleteResult {
                Ok = false,
                Error = SerializeFeedbackError(new DshMessageFeedbackVersionConflictError { Current = outcome.Current }),
            });
    }

    /// <summary>sessionFeedback/record：把用户反馈写进会话日志事件（log-only，不启动模型工作）</summary>
    public async Task<DshRpcResult> SessionFeedbackRecord(JsonElement args, CancellationToken cancellationToken) {
        var request = args.Deserialize(DshJsonContext.Default.DshRequestEnvelopeDshSessionFeedbackRecordArgs)?.Request;
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId)) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"sessionFeedback/record 需要 request.sessionId；收到 args={Describe(args)}。");
        }
        if (request.Category is { } category && DshFeedbackCategoryExtensions.FromValue(category) is null) {
            return DshRpcResults.Fail("gateway/bad-request",
                $"sessionFeedback/record 的 category 不是 DSH 分类词汇（other/task-result/instruction-following/product-interaction/service-stability/resource-cost/security-privacy-permission）；收到 \"{category}\"。");
        }
        if (!await _services.Sessions.ExistsAsync(request.SessionId, cancellationToken)) {
            return Ok(new DshSessionFeedbackRecordResult {
                Ok = false,
                Error = SerializeFeedbackError(new DshMessageFeedbackSessionNotFoundError { SessionId = request.SessionId }),
            });
        }
        var text = request.Text?.Trim();
        await _services.Streams.PublishAsync(
            request.SessionId,
            "feedback/record",
            new DshFeedbackRecordData {
                Text = string.IsNullOrEmpty(text) ? null : text,
                Category = request.Category,
            });
        return Ok(new DshSessionFeedbackRecordResult { Value = new DshSessionFeedbackRecordValue() });
    }

    private static DshRpcResult Ok(DshMessageFeedbackListResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshMessageFeedbackListResult));

    private static DshRpcResult Ok(DshMessageFeedbackPutResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshMessageFeedbackPutResult));

    private static DshRpcResult Ok(DshMessageFeedbackDeleteResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshMessageFeedbackDeleteResult));

    private static DshRpcResult Ok(DshSessionFeedbackRecordResult value) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(value, DshJsonContext.Default.DshSessionFeedbackRecordResult));

    /// <summary>反馈错误体序列化（每类错误字段集严格对齐契约联合体）</summary>
    private static JsonElement SerializeFeedbackError(DshMessageFeedbackSessionNotFoundError error) =>
        JsonSerializer.SerializeToElement(error, DshJsonContext.Default.DshMessageFeedbackSessionNotFoundError);

    /// <summary>目标消息不存在错误体</summary>
    private static JsonElement SerializeFeedbackError(DshMessageFeedbackTargetNotFoundError error) =>
        JsonSerializer.SerializeToElement(error, DshJsonContext.Default.DshMessageFeedbackTargetNotFoundError);

    /// <summary>版本冲突错误体</summary>
    private static JsonElement SerializeFeedbackError(DshMessageFeedbackVersionConflictError error) =>
        JsonSerializer.SerializeToElement(error, DshJsonContext.Default.DshMessageFeedbackVersionConflictError);

    /// <summary>备注空白错误体</summary>
    private static JsonElement SerializeFeedbackError(DshMessageFeedbackNoteBlankError error) =>
        JsonSerializer.SerializeToElement(error, DshJsonContext.Default.DshMessageFeedbackNoteBlankError);

    /// <summary>备注超长错误体</summary>
    private static JsonElement SerializeFeedbackError(DshMessageFeedbackNoteTooLargeError error) =>
        JsonSerializer.SerializeToElement(error, DshJsonContext.Default.DshMessageFeedbackNoteTooLargeError);

    /// <summary>把收到的 args 原样摘出（截断），供拒绝提示里指认到底传了什么</summary>
    private static string Describe(JsonElement args) {
        if (args.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) {
            return "(空)";
        }
        var raw = args.GetRawText();
        return raw.Length <= 200 ? raw : raw[..200] + "…";
    }
}