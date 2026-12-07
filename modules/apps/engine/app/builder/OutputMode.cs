namespace JoinCode;

/// <summary>
/// CLI 输出形状 — 将 <c>--json</c> / <c>--format</c> / <c>--output-format</c> / <c>--input-format</c>
/// 的字符串组合归一为单一枚举，消除「bool + 字符串 + 多个派生属性」的组合不一致。
/// </summary>
public enum OutputMode {
    /// <summary>人类可读文本（默认）。</summary>
    Text,

    /// <summary>单个 JSON 信封（--json / --format json）。</summary>
    Json,

    /// <summary>逐行 JSON 事件流（--format ndjson / --output-format stream-json / --input-format stream-json）。</summary>
    Ndjson,
}