namespace JoinCode.Abstractions.ChatCommands;

/// <summary>
/// /config 命令子操作集合。
/// 适用范围: /config [get|set|list|remove|where|check|guide]
/// get/set 为 Config 专属(读取/写入配置项),list/remove 复用 CRUD 语义但纳入此枚举统一管理特性参数。
/// where 为 DSG070 新增：回答「某个键在哪个文件的哪个字段」；check 做配置健康自检。
/// guide 为 ADR 0261 新增：多步交互逐项配置。
///
/// 使用示例:
/// - FromValue("get")    → ConfigAction.Get
/// - FromValue("SET")    → ConfigAction.Set (OrdinalIgnoreCase)
/// - ConfigAction.List.ToValue() → "list"
/// </summary>
public enum ConfigAction {
    /// <summary>获取单个配置项的值</summary>
    [EnumValue("get")] Get,

    /// <summary>设置配置项的值</summary>
    [EnumValue("set")] Set,

    /// <summary>列出所有配置项</summary>
    [EnumValue("list")] List,

    /// <summary>移除配置项</summary>
    [EnumValue("remove")] Remove,

    /// <summary>查看配置项所在文件与字段路径</summary>
    [EnumValue("where")] Where,

    /// <summary>配置健康自检（可读性 / 类型 / 选项 / 冲突旧源）</summary>
    [EnumValue("check")] Check,

    /// <summary>多步交互逐项配置</summary>
    [EnumValue("guide")] Guide,
}
