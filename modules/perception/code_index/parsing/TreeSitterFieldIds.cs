namespace JoinCode.CodeIndex.Ast;

/// <summary>TreeSitter field ID 预计算 — 消除 GetChildForField(string) 的 UTF8 编码+byte[] 分配</summary>
internal static class TreeSitterFieldIds {
    private static ushort _name;
    private static ushort _type;
    private static ushort _function;
    private static ushort _expression;
    private static ushort _right;
    private static ushort _returns;
    private static bool _initialized;

    /// <summary>从 Language 预计算全部 field ID（仅首次调用生效）</summary>
    public static void Initialize(TreeSitter.Language language) {
        if (_initialized) return;
        _name = language.GetFieldIdFromName("name");
        _type = language.GetFieldIdFromName("type");
        _function = language.GetFieldIdFromName("function");
        _expression = language.GetFieldIdFromName("expression");
        _right = language.GetFieldIdFromName("right");
        _returns = language.GetFieldIdFromName("returns");
        _initialized = true;
    }

    /// <summary>"name" 字段 ID</summary>
    public static ushort Name => _name;
    /// <summary>"type" 字段 ID</summary>
    public static ushort Type => _type;
    /// <summary>"function" 字段 ID</summary>
    public static ushort Function => _function;
    /// <summary>"expression" 字段 ID</summary>
    public static ushort Expression => _expression;
    /// <summary>"right" 字段 ID</summary>
    public static ushort Right => _right;
    /// <summary>"returns" 字段 ID</summary>
    public static ushort Returns => _returns;
}
