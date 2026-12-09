namespace JoinCode.Abstractions.State;

/// <summary>
/// 通知类型
/// [EnumValue] 特性由 EnumMetadataGenerator 自动生成 NotificationTypeEnumConstants + NotificationTypeExtensions
/// </summary>
public enum NotificationType {
    /// <summary>信息</summary>
    [EnumValue("info")] Info = 0,

    /// <summary>成功</summary>
    [EnumValue("success")] Success = 1,

    /// <summary>警告</summary>
    [EnumValue("warning")] Warning = 2,

    /// <summary>错误</summary>
    [EnumValue("error")] Error = 3
}
