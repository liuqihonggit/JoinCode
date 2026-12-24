namespace Core.Hooks.ToolPermission;

/// <summary>
/// 权限队列操作接口 — 管理权限请求队列的增删改
/// </summary>
public interface IPermissionQueueOperations {
    /// <summary>
    /// 推入权限队列项
    /// </summary>
    void Push(PermissionQueueItem item);

    /// <summary>
    /// 按工具使用ID移除队列项
    /// </summary>
    void Remove(ToolUseId toolUseId);

    /// <summary>
    /// 按工具使用ID更新队列项
    /// </summary>
    void Update(ToolUseId toolUseId, Action<PermissionQueueItem> patch);
}
