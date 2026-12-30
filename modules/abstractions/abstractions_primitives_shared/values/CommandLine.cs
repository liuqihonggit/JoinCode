namespace JoinCode.Abstractions.Values;

/// <summary>
/// 命令行文本 — 跨接口传递的强类型命令；保留原始文本，不代替结构化安全判定。
/// <para>null/空白归一化为空命令（<see cref="IsEmpty"/>），与 default 等值；<see cref="Parse"/> 拒绝空值与超长文本。
/// 解析/分段/危险判定仍走 <c>ShellCommand.Parse</c>（经 <c>ToShellCommand</c> 扩展方法调用），类型本身不做 shell 解析。
/// JSON 线上格式为裸字符串（保留输入原文）。</para>
/// </summary>
[JsonConverter(typeof(CommandLineJsonConverter))]
public readonly record struct CommandLine : IComparable<CommandLine> {
    /// <summary>命令文本字符数上限 — 防止超长载荷进入命令链。</summary>
    public const int MaxChars = 64 * 1024;

    /// <summary>空命令 — 与 default(CommandLine) 等值。</summary>
    public static CommandLine Empty => default;

    private readonly string? _value;

    /// <summary>原始命令文本 — 空命令返回空串。</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>是否为空命令。</summary>
    public bool IsEmpty => _value is null;

    /// <summary>从字符串构造 CommandLine — null/空白归一化为空命令，其余保留原文（不 trim、不解析）。</summary>
    /// <param name="value">原始命令文本，允许 null/空白。</param>
    public static CommandLine From(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Empty : new CommandLine(value);

    /// <summary>解析字符串为 CommandLine — null/空白或超过 <see cref="MaxChars"/> 字符时抛出。</summary>
    /// <param name="value">命令文本，不得为 null/空白或超长。</param>
    public static CommandLine Parse(string value) {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > MaxChars)
            throw new ArgumentException($"命令文本超过长度上限 {MaxChars} 字符", nameof(value));
        return new CommandLine(value);
    }

    /// <summary>尝试解析字符串为 CommandLine — 空或超长返回 false 并给出空命令。</summary>
    /// <param name="value">待解析命令文本。</param>
    /// <param name="result">解析结果；失败时为空命令。</param>
    public static bool TryParse(string? value, out CommandLine result) {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxChars) {
            result = Empty;
            return false;
        }
        result = new CommandLine(value);
        return true;
    }

    /// <summary>按原始命令文本序比较 CommandLine。</summary>
    public int CompareTo(CommandLine other) => string.CompareOrdinal(Value, other.Value);

    private CommandLine(string value) => _value = value;

    /// <summary>返回原始命令文本（空命令返回空串）。</summary>
    public override string ToString() => Value;
}

/// <summary>
/// CommandLine 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空命令，空串/超长/非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class CommandLineJsonConverter : JsonConverter<CommandLine> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空命令。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 CommandLine。</summary>
    public override CommandLine Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => CommandLine.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"CommandLine 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 CommandLine 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, CommandLine value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);

    private static CommandLine ReadString(string? text) =>
        CommandLine.TryParse(text, out var command) ? command
            : throw new JsonException($"CommandLine 需要非空且不超过 {CommandLine.MaxChars} 字符的命令文本");
}
