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

    /// <summary>按既有记录合并更新字段；返回更新后的记录；不存在或不支持返回 null。</summary>
    ProtocolObjectRecord? UpdateRecord(RegistryType type, ProtocolObjectRecord existing, Dictionary<string, string> values, string summary);

    /// <summary>按 objectId 删除记录；返回是否实际移除。</summary>
    bool DeleteRecord(string objectId);

    /// <summary>校验 objectId 文本格式是否可解析（宿主走 ObjectId 解析；兄弟文件存储接受非空文本）。</summary>
    bool TryParseObjectId(string objectId);

    /// <summary>按 objectId 查找已存在记录；不存在返回 false。</summary>
    bool TryFindRecord(string objectId, out ProtocolObjectRecord record);
}

/// <summary>
/// ObjectRef 引用校验适配 — 配置项 `--set` 为 ObjectRef 类型时校验 objectId 格式/存在性/类型；
/// 宿主走 EntityResolver 真实实体表，兄弟 exe 走共享对象存储。校验失败由运行时拒绝写入且不落盘。
/// </summary>
public interface IProtocolObjectRefValidator {
    /// <summary>校验引用；合法返回 true；非法返回 false 并在 <paramref name="error"/> 给出明确错误文本。</summary>
    bool TryValidateRef(ConfigEntry entry, string objectId, out string error);
}
