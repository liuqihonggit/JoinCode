namespace JoinCode.App.Protocol;

/// <summary>
/// 宿主对象存储适配 — 把真实 <see cref="Session"/> / <see cref="PlanEntity"/> 实体投影为协议对象记录，
/// 并与持久化文件记录合并（真实实体在同 ObjectId 上优先）；存取/校验统一走 L0 <see cref="ProtocolObjectRuntime"/>。
/// 真实实体不存在时回退到持久化协议对象；无法映射到真实实体类型时才构造 <see cref="ProtocolObjectEntity"/> 兜底记录。
/// </summary>
internal sealed class HostObjectStore : IProtocolObjectStore {
    /// <summary>宿主 exe 归属名（写入持久化记录的 ownerExe 标记）。</summary>
    public const string OwnerExe = "jcc";

    /// <inheritdoc/>
    public ProtocolObjectRecord[] LoadRecords() {
        var byId = new Dictionary<string, ProtocolObjectRecord>(StringComparer.Ordinal);
        foreach (var record in ProtocolObjectStore.LoadFile().Objects ?? []) {
            if (string.IsNullOrEmpty(record.OwnerExe) || string.Equals(record.OwnerExe, OwnerExe, StringComparison.Ordinal))
                byId[record.ObjectId] = record;
        }
        foreach (var session in EntityResolver.GetAll<Session>())
            byId[session.ObjectId.ToString()] = ProjectSession(session);
        foreach (var plan in EntityResolver.GetAll<PlanEntity>())
            byId[plan.ObjectId.ToString()] = ProjectPlan(plan);
        return byId.Values.ToArray();
    }

    /// <inheritdoc/>
    public void SaveRecords(ProtocolObjectRecord[] records) =>
        ProtocolObjectStore.SaveFile(new ProtocolObjectStoreFile { Objects = records });

    /// <inheritdoc/>
    public ProtocolObjectRecord CreateRecord(RegistryType type, Dictionary<string, string> values, string summary) {
        var typeId = type.TypeId.Value;
        if (string.Equals(typeId, "session", StringComparison.Ordinal))
            return CreateSession(values, summary);
        if (string.Equals(typeId, "plan", StringComparison.Ordinal))
            return CreatePlan(values, summary);

        if (!Enum.TryParse<ObjectType>(typeId, ignoreCase: true, out var objectType)
            || objectType == ObjectType.None
            || !Enum.IsDefined(objectType))
            throw new InvalidOperationException("registry typeId 未映射到 ObjectType: " + typeId);

        var objectId = new ObjectId(objectType, summary);
        var entries = values.Select(static kv => new ObjectValueEntry { Name = kv.Key, Value = kv.Value }).ToArray();
        _ = new ProtocolObjectEntity(objectId, typeId, summary, entries);
        return new ProtocolObjectRecord {
            ObjectId = objectId.ToString(),
            ObjectClass = typeId,
            OwnerExe = OwnerExe,
            Summary = summary,
            Fields = entries,
        };
    }

    /// <inheritdoc/>
    public ProtocolObjectRecord? UpdateRecord(RegistryType type, ProtocolObjectRecord existing, Dictionary<string, string> values, string summary) {
        if (ObjectId.TryParse(existing.ObjectId, out var objectId) && !objectId.IsEmpty)
            ApplyEntityUpdate(objectId, values);

        var entries = values.Select(static kv => new ObjectValueEntry { Name = kv.Key, Value = kv.Value }).ToArray();
        return new ProtocolObjectRecord {
            ObjectId = existing.ObjectId,
            ObjectClass = existing.ObjectClass,
            OwnerExe = existing.OwnerExe,
            Summary = summary,
            Fields = entries,
        };
    }

    /// <inheritdoc/>
    public bool DeleteRecord(string objectId) {
        var existed = TryFindRecord(objectId, out _);
        if (!ObjectId.TryParse(objectId, out var objectIdValue) || objectIdValue.IsEmpty)
            return existed;
        if (EntityResolver.TryResolve<Entity>(objectIdValue, out var entity))
            entity.DisposeAsync().AsTask().GetAwaiter().GetResult();
        return existed;
    }

    private static void ApplyEntityUpdate(ObjectId objectId, Dictionary<string, string> values) {
        if (EntityResolver.TryResolve<Session>(objectId, out var session)) {
            if (values.TryGetValue("model", out var model))
                session.CurrentModel = model;
            return;
        }
        if (EntityResolver.TryResolve<PlanEntity>(objectId, out var plan)) {
            if (values.TryGetValue("status", out var statusText) && TryParseStatus(statusText, out var status))
                plan.Status = status;
        }
    }

    /// <inheritdoc/>
    public bool TryParseObjectId(string objectId) =>
        !string.IsNullOrWhiteSpace(objectId) && ObjectId.TryParse(objectId, out var id) && !id.IsEmpty;

    /// <inheritdoc/>
    public bool TryFindRecord(string objectId, out ProtocolObjectRecord record) {
        if (ObjectId.TryParse(objectId, out var objectIdValue) && !objectIdValue.IsEmpty) {
            if (EntityResolver.TryResolve<Session>(objectIdValue, out var session)) {
                record = ProjectSession(session);
                return true;
            }
            if (EntityResolver.TryResolve<PlanEntity>(objectIdValue, out var plan)) {
                record = ProjectPlan(plan);
                return true;
            }
        }
        return ProtocolObjectStore.TryFindRecord(objectId, out record);
    }

    private static ProtocolObjectRecord CreateSession(Dictionary<string, string> values, string summary) {
        var title = values.TryGetValue("title", out var t) ? t : summary;
        var model = values.TryGetValue("model", out var m) ? m : null;
        var session = new Session(systemPrompt: null, currentModel: model, displayName: title);
        var record = ProjectCreatedSession(session, title, model);
        session.DisposeAsync().AsTask().GetAwaiter().GetResult();
        return record;
    }

    private static ProtocolObjectRecord ProjectCreatedSession(Session session, string title, string? model) {
        var entries = new[] {
            new ObjectValueEntry { Name = "title", Value = title },
            new ObjectValueEntry { Name = "model", Value = model ?? string.Empty },
        };
        return new ProtocolObjectRecord {
            ObjectId = session.ObjectId.ToString(),
            ObjectClass = "session",
            OwnerExe = OwnerExe,
            Summary = title,
            Fields = entries,
        };
    }

    private static ProtocolObjectRecord CreatePlan(Dictionary<string, string> values, string summary) {
        var title = values.TryGetValue("title", out var t) ? t : summary;
        ObjectId sessionId = default;
        if (values.TryGetValue("session", out var refText) && ObjectId.TryParse(refText, out var sid))
            sessionId = sid;
        var plan = new PlanEntity(description: title, sessionId: sessionId);
        if (values.TryGetValue("status", out var statusText) && TryParseStatus(statusText, out var status))
            plan.Status = status;
        var record = ProjectCreatedPlan(plan, title, sessionId);
        plan.DisposeAsync().AsTask().GetAwaiter().GetResult();
        return record;
    }

    private static ProtocolObjectRecord ProjectCreatedPlan(PlanEntity plan, string title, ObjectId sessionId) {
        var entries = new[] {
            new ObjectValueEntry { Name = "title", Value = title },
            new ObjectValueEntry { Name = "status", Value = StatusText(plan.Status) },
            new ObjectValueEntry { Name = "session", Value = sessionId.IsEmpty ? string.Empty : sessionId.ToString() },
        };
        return new ProtocolObjectRecord {
            ObjectId = plan.ObjectId.ToString(),
            ObjectClass = "plan",
            OwnerExe = OwnerExe,
            Summary = title,
            Fields = entries,
        };
    }

    private static ProtocolObjectRecord ProjectSession(Session session) => new() {
        ObjectId = session.ObjectId.ToString(),
        ObjectClass = "session",
        OwnerExe = OwnerExe,
        Summary = session.DisplayName,
        Fields = [
            new ObjectValueEntry { Name = "title", Value = session.DisplayName },
            new ObjectValueEntry { Name = "model", Value = session.CurrentModel ?? string.Empty },
        ],
    };

    private static ProtocolObjectRecord ProjectPlan(PlanEntity plan) => new() {
        ObjectId = plan.ObjectId.ToString(),
        ObjectClass = "plan",
        OwnerExe = OwnerExe,
        Summary = plan.Description ?? plan.DisplayName,
        Fields = [
            new ObjectValueEntry { Name = "title", Value = plan.Description ?? string.Empty },
            new ObjectValueEntry { Name = "status", Value = StatusText(plan.Status) },
            new ObjectValueEntry { Name = "session", Value = plan.SessionId.IsEmpty ? string.Empty : plan.SessionId.ToString() },
        ],
    };

    private static string StatusText(JoinCode.Abstractions.Models.Plan.PlanStatus status) => status switch {
        JoinCode.Abstractions.Models.Plan.PlanStatus.Draft => "draft",
        JoinCode.Abstractions.Models.Plan.PlanStatus.AwaitingApproval => "awaiting_approval",
        JoinCode.Abstractions.Models.Plan.PlanStatus.Executing => "executing",
        JoinCode.Abstractions.Models.Plan.PlanStatus.Completed => "completed",
        JoinCode.Abstractions.Models.Plan.PlanStatus.Cancelled => "cancelled",
        JoinCode.Abstractions.Models.Plan.PlanStatus.Failed => "failed",
        _ => status.ToString(),
    };

    private static bool TryParseStatus(string text, out JoinCode.Abstractions.Models.Plan.PlanStatus status) {
        status = JoinCode.Abstractions.Models.Plan.PlanStatus.Draft;
        switch (text.ToLowerInvariant()) {
            case "draft": status = JoinCode.Abstractions.Models.Plan.PlanStatus.Draft; return true;
            case "awaiting_approval": status = JoinCode.Abstractions.Models.Plan.PlanStatus.AwaitingApproval; return true;
            case "executing": status = JoinCode.Abstractions.Models.Plan.PlanStatus.Executing; return true;
            case "completed": status = JoinCode.Abstractions.Models.Plan.PlanStatus.Completed; return true;
            case "cancelled": status = JoinCode.Abstractions.Models.Plan.PlanStatus.Cancelled; return true;
            case "failed": status = JoinCode.Abstractions.Models.Plan.PlanStatus.Failed; return true;
            default: return false;
        }
    }
}
