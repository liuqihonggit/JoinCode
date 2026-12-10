namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// AST 元素类型 — 对应 TS 的 CommandElementType
/// </summary>
public enum PsElementType {
    /// <summary>脚本块 { ... }</summary>
    [EnumValue("scriptBlock")] ScriptBlock,
    /// <summary>子表达式 $(...) / @(...) / (...)</summary>
    [EnumValue("subExpression")] SubExpression,
    /// <summary>可展开字符串 "..."</summary>
    [EnumValue("expandableString")] ExpandableString,
    /// <summary>.NET 方法调用</summary>
    [EnumValue("memberInvocation")] MemberInvocation,
    /// <summary>变量引用</summary>
    [EnumValue("variable")] Variable,
    /// <summary>字符串常量</summary>
    StringConstant,
    /// <summary>参数 -Xxx</summary>
    Parameter,
    /// <summary>其他</summary>
    Other,
}
