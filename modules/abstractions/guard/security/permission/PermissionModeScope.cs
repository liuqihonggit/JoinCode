namespace JoinCode.Abstractions.Security.Permission;

/// <summary>
/// 当前权限模式作用域 — 供工具层与 shell 防御链判断是否无人值守（ADR 0214）。
/// <para>由权限中间件在调用下游前进入；AI 工具参数无法伪造 AsyncLocal。</para>
/// </summary>
public static class PermissionModeScope {
    private static readonly AsyncLocal<PermissionMode?> s_mode = new();

    /// <summary>当前模式；未经过权限管道时为 null。</summary>
    public static PermissionMode? Current => s_mode.Value;

    /// <summary>是否无人值守模式（Bypass / Unattended）。</summary>
    public static bool IsUnattended => Current is PermissionMode.Bypass or PermissionMode.Unattended;

    /// <summary>进入模式作用域；释放后恢复原值。</summary>
    /// <param name="mode">当前权限模式。</param>
    /// <returns>作用域句柄。</returns>
    public static IDisposable Enter(PermissionMode mode) {
        var previous = s_mode.Value;
        s_mode.Value = mode;
        return new RestoreScope(previous);
    }

    private sealed class RestoreScope(PermissionMode? previous) : IDisposable {
        /// <inheritdoc />
        public void Dispose() => s_mode.Value = previous;
    }
}