namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// 协议对象存储适配 — 宿主走 EntityResolver 全局对象表；兄弟 exe 走轻量 JSON 文件；
/// 列表/详情投影、字段校验与 capability 判定由 <see cref="ProtocolObjectRuntime"/> 统一完成。
/// </summary>
public interface IProtocolObjectStore {
    /// <summary>读取当前全部持久化对象记录。</summary>
    ProtocolObjectRecord[] LoadRecords();

    /// <summary>写入全部对象记录（整体替换）。</summary>
    void SaveRecords(ProtocolObjectRecord[] records);

    /// <summary>创建一条协议对象记录（分配 objectId 并注册到宿主对象表；兄弟 exe 按文件存储生成）。</summary>
    ProtocolObjectRecord CreateRecord(RegistryType type, Dictionary<string, string> values, string summary);

    /// <summary>校验 objectId 文本格式是否可解析（宿主走 ObjectId 解析；兄弟文件存储接受非空文本）。</summary>
    bool TryParseObjectId(string objectId);

    /// <summary>按 objectId 查找已存在记录；不存在返回 false。</summary>
    bool TryFindRecord(string objectId, out ProtocolObjectRecord record);
}
