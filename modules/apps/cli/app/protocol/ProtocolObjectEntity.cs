namespace JoinCode.App.Protocol;

/// <summary>
/// 协议对象实体 — 继承 <see cref="Entity"/> 并注册到 <see cref="EntityResolver"/> 全局对象表，
/// 让协议对象空间复用 ObjectId 分配/解析与 Entity 生命周期，而不是平行维护第二套 ID 表。
/// </summary>
internal sealed class ProtocolObjectEntity : Entity {
    /// <summary>协议 registry 类型 id。</summary>
    public string ObjectClass { get; }

    /// <summary>对象摘要（列表展示）。</summary>
    public string Summary { get; }

    /// <summary>对象字段键值列表。</summary>
    public ObjectValueEntry[] Values { get; }

    /// <summary>按既有 ObjectId 还原实体（持久化回灌）。</summary>
    /// <param name="objectId">已存在的对象标识。</param>
    /// <param name="objectClass">协议 registry 类型 id。</param>
    /// <param name="summary">对象摘要。</param>
    /// <param name="values">对象字段键值列表。</param>
    public ProtocolObjectEntity(ObjectId objectId, string objectClass, string summary, ObjectValueEntry[] values)
        : base(objectId, registerToSessionRouter: false) {
        ObjectClass = objectClass;
        Summary = summary;
        Values = values;
    }
}
