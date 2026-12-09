namespace JoinCode.Gui.WebHost;

/// <summary>权限选择投影（值是引擎 <see cref="PermissionMode"/> 枚举词汇）</summary>
internal sealed class DshSessionPermissionProjection {
    /// <summary>当前生效的权限预设</summary>
    public string CurrentValue { get; set; } = "auto";
}
