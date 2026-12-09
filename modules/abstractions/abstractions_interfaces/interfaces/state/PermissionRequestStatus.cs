namespace JoinCode.Abstractions.State;

/// <summary>
/// 权限请求状态枚举
/// </summary>
public enum PermissionRequestStatus {
    [EnumValue("pending")] Pending,
    [EnumValue("approved")] Approved,
    [EnumValue("rejected")] Rejected,
    [EnumValue("expired")] Expired
}
