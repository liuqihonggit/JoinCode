namespace Core.Query.DToT;

/// <summary>
/// 事实值类别 — 轻量联合类型，避免 <see cref="object"/> 装箱，AOT 友善（DSG055 §8.2）。
/// </summary>
internal enum FactKind {
    /// <summary>字符串。</summary>
    String,
    /// <summary>整数。</summary>
    Int,
    /// <summary>布尔。</summary>
    Bool,
    /// <summary>字符串数组。</summary>
    StringArray,
}

/// <summary>
/// D-ToT 谓词求值用的轻量事实值 — 只承载状态机 yml 里出现过的四类值。
/// </summary>
[JsonConverter(typeof(FactValueJsonConverter))]
internal readonly struct FactValue : IEquatable<FactValue> {
    private FactValue(FactKind kind, string stringValue, int intValue, bool boolValue, string[] items) {
        Kind = kind;
        StringValue = stringValue;
        IntValue = intValue;
        BoolValue = boolValue;
        Items = items;
    }

    /// <summary>值类别。</summary>
    public FactKind Kind { get; }

    /// <summary>字符串值（仅 <see cref="FactKind.String"/> 有效）。</summary>
    public string StringValue { get; }

    /// <summary>整数值（仅 <see cref="FactKind.Int"/> 有效）。</summary>
    public int IntValue { get; }

    /// <summary>布尔值（仅 <see cref="FactKind.Bool"/> 有效）。</summary>
    public bool BoolValue { get; }

    /// <summary>字符串数组值（仅 <see cref="FactKind.StringArray"/> 有效）。</summary>
    public string[] Items { get; }

    /// <summary>构造字符串事实。</summary>
    public static FactValue FromString(string value) => new(FactKind.String, value, 0, false, []);

    /// <summary>构造整数事实。</summary>
    public static FactValue FromInt(int value) => new(FactKind.Int, string.Empty, value, false, []);

    /// <summary>构造布尔事实。</summary>
    public static FactValue FromBool(bool value) => new(FactKind.Bool, string.Empty, 0, value, []);

    /// <summary>构造字符串数组事实。</summary>
    public static FactValue FromArray(string[] value) => new(FactKind.StringArray, string.Empty, 0, false, value);

    /// <summary>该值在语义上是否为空（空串/空白串/空数组/0/false）。</summary>
    public bool IsEmpty => Kind switch {
        FactKind.String => string.IsNullOrWhiteSpace(StringValue),
        FactKind.Int => IntValue == 0,
        FactKind.Bool => !BoolValue,
        FactKind.StringArray => Items.Length == 0,
        _ => true,
    };

    /// <inheritdoc />
    public bool Equals(FactValue other) {
        if (Kind != other.Kind) return false;
        return Kind switch {
            FactKind.String => string.Equals(StringValue, other.StringValue, StringComparison.Ordinal),
            FactKind.Int => IntValue == other.IntValue,
            FactKind.Bool => BoolValue == other.BoolValue,
            FactKind.StringArray => Items.AsSpan().SequenceEqual(other.Items),
            _ => false,
        };
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FactValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Kind switch {
        FactKind.String => HashCode.Combine(Kind, StringValue),
        FactKind.Int => HashCode.Combine(Kind, IntValue),
        FactKind.Bool => HashCode.Combine(Kind, BoolValue),
        FactKind.StringArray => CombineItems(Items),
        _ => (int)Kind,
    };

    private static int CombineItems(string[] items) {
        var hash = new HashCode();
        hash.Add(FactKind.StringArray);
        foreach (var item in items) {
            hash.Add(item, StringComparer.Ordinal);
        }
        return hash.ToHashCode();
    }

    /// <summary>以字符串形式呈现（用于证据文本与日志）。</summary>
    public override string ToString() => Kind switch {
        FactKind.String => StringValue,
        FactKind.Int => IntValue.ToString(CultureInfo.InvariantCulture),
        FactKind.Bool => BoolValue ? "true" : "false",
        FactKind.StringArray => string.Join(",", Items),
        _ => string.Empty,
    };
}

/// <summary>
/// <see cref="FactValue"/> 的 JSON 转换器 — 手写读写，不依赖反射（AOT 安全）。
/// </summary>
internal sealed class FactValueJsonConverter : JsonConverter<FactValue> {
    /// <inheritdoc />
    public override FactValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        using var document = JsonDocument.ParseValue(ref reader);
        var element = document.RootElement;
        return element.ValueKind switch {
            JsonValueKind.String => FactValue.FromString(element.GetString() ?? string.Empty),
            JsonValueKind.Number => element.TryGetInt32(out var number) ? FactValue.FromInt(number) : FactValue.FromString(element.GetRawText()),
            JsonValueKind.True => FactValue.FromBool(true),
            JsonValueKind.False => FactValue.FromBool(false),
            JsonValueKind.Array => FactValue.FromArray(element.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray()),
            _ => FactValue.FromString(element.GetRawText()),
        };
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, FactValue value, JsonSerializerOptions options) {
        switch (value.Kind) {
            case FactKind.String:
                writer.WriteStringValue(value.StringValue);
                break;
            case FactKind.Int:
                writer.WriteNumberValue(value.IntValue);
                break;
            case FactKind.Bool:
                writer.WriteBooleanValue(value.BoolValue);
                break;
            case FactKind.StringArray:
                writer.WriteStartArray();
                foreach (var item in value.Items) {
                    writer.WriteStringValue(item);
                }
                writer.WriteEndArray();
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }
}

/// <summary>谓词运算符 — 全量固定枚举，不扩展（DSG055 §8.2）。</summary>
internal enum PredicateOp {
    /// <summary>相等。</summary>
    Eq,
    /// <summary>不等。</summary>
    Ne,
    /// <summary>大于（整数）。</summary>
    Gt,
    /// <summary>大于等于（整数）。</summary>
    Gte,
    /// <summary>小于（整数）。</summary>
    Lt,
    /// <summary>小于等于（整数）。</summary>
    Lte,
    /// <summary>属于集合。</summary>
    In,
    /// <summary>不属于集合。</summary>
    NotIn,
    /// <summary>为空。</summary>
    IsEmpty,
    /// <summary>非空。</summary>
    NotEmpty,
    /// <summary>存在。</summary>
    Exists,
    /// <summary>不存在。</summary>
    NotExists,
}

/// <summary>结构化转移谓词 <c>{ fact, op, value }</c>。</summary>
/// <param name="Fact">被求值的事实名。</param>
/// <param name="Op">运算符。</param>
/// <param name="Value">比较值（is_empty/exists 类运算符忽略）。</param>
internal sealed record DToTPredicate(string Fact, PredicateOp Op, FactValue Value);

/// <summary>转移边。</summary>
/// <param name="When">可判定谓词。</param>
/// <param name="To">目标节点 id 或保留字。</param>
internal sealed record DToTTransition(DToTPredicate When, string To);

/// <summary>节点类别。</summary>
internal enum DToTNodeKind {
    /// <summary>纯确定性工具节点，无 LLM。</summary>
    Deterministic,
    /// <summary>有界 LLM 调用节点。</summary>
    LlmBounded,
    /// <summary>唯一允许打断用户的节点。</summary>
    UserInteraction,
}

/// <summary>状态机节点定义 — 本体里的一个节点：id + 类别 + 行为 + 事实契约 + 转移。</summary>
/// <param name="Id">节点 id（图内唯一，也是快照里的当前节点）。</param>
/// <param name="Kind">节点类别（确定性 / 有界 LLM / 唯一允许打断用户）。</param>
/// <param name="Handler">行为实现名，对应 <see cref="DToTNodeHandlers"/> 注册表；状态机只按它派发。</param>
/// <param name="Tools">声明使用的工具（供预算/审计读，不参与派发）。</param>
/// <param name="ToolMode">工具并行模式，可为空。</param>
/// <param name="TimeoutMs">节点级超时（毫秒），可为空。</param>
/// <param name="Prompt">有界 LLM 节点的提示词名，可为空。</param>
/// <param name="MaxTokens">有界 LLM 节点的 token 上限，可为空。</param>
/// <param name="Inputs">读取的事实。</param>
/// <param name="Outputs">写出的事实。</param>
/// <param name="Transitions">按序求值的转移。</param>
internal sealed record DToTNode(
    string Id,
    DToTNodeKind Kind,
    string Handler,
    IReadOnlyList<string> Tools,
    string? ToolMode,
    int? TimeoutMs,
    string? Prompt,
    int? MaxTokens,
    IReadOnlyList<string> Inputs,
    IReadOnlyList<string> Outputs,
    IReadOnlyList<DToTTransition> Transitions);

/// <summary>整机确定性预算。</summary>
internal sealed record DToTBudget(int TotalMs, int MaxLlmCalls, int MaxTurnsAtS3);

/// <summary>状态机图定义。</summary>
internal sealed record DToTGraph(
    string Id,
    int Version,
    string Entry,
    DToTBudget Budget,
    IReadOnlyDictionary<string, DToTNode> Nodes);

/// <summary>图定义 + 换向门策略 + 词表 + 文案的加载结果。</summary>
/// <param name="Graph">状态机图。</param>
/// <param name="Policy">L2 换向门策略。</param>
/// <param name="Keywords">确定性词表（任务语义/检索/意图解析）。</param>
/// <param name="Texts">用户可见文案。</param>
internal sealed record DToTGraphCatalog(
    DToTGraph Graph,
    DToTPolicy Policy,
    DToTKeywordCatalog Keywords,
    DToTTextCatalog Texts);

/// <summary>单条证据 — 每次转移必带，禁止「无证据转移」。</summary>
/// <param name="NodeId">产证节点。</param>
/// <param name="Source">来源：git / docs / memory / code / test。</param>
/// <param name="Query">实际执行的检索式（可复现）。</param>
/// <param name="HitCount">命中条数。</param>
/// <param name="TopRefs">前 N 条 文件:行号 / commit hash。</param>
internal sealed record EvidenceRecord(
    string NodeId,
    string Source,
    string Query,
    int HitCount,
    string[] TopRefs);

/// <summary>完成度判定。</summary>
internal enum CompletionVerdict {
    /// <summary>代码中不存在实现。</summary>
    Absent,
    /// <summary>部分实现（代码或测试缺一）。</summary>
    Partial,
    /// <summary>代码与测试都存在。</summary>
    Fully,
}

/// <summary>用户意图分类（S3 三分支）。</summary>
internal enum IntentKind {
    /// <summary>未判定/解析失败。</summary>
    Unknown,
    /// <summary>了解现状。</summary>
    Purpose,
    /// <summary>报告缺陷。</summary>
    Defect,
    /// <summary>需求变更。</summary>
    RequirementChange,
}

/// <summary>逐条打勾清单项。</summary>
internal sealed record EchoChecklistItem(
    string CheckName,
    string Verdict,
    EvidenceRecord[] Evidence,
    bool Passed);

/// <summary>D-ToT 状态快照 — 原子落盘，支撑 S3 跨轮恢复与审计。</summary>
internal sealed record DToTStateSnapshot(
    string SessionId,
    string StateId,
    string CurrentNodeId,
    Dictionary<string, FactValue> Facts,
    List<EvidenceRecord> Evidence,
    List<DirectionChange> DirectionChanges,
    int S3Turns,
    DateTimeOffset UpdatedAt);

/// <summary>图运行终态。</summary>
internal enum DToTTerminal {
    /// <summary>放行旧链路（正常执行）。</summary>
    Pass,
    /// <summary>确定性短路回显，不调用模型。</summary>
    ShortCircuitEcho,
    /// <summary>异常/超时统一放行。</summary>
    FailOpen,
    /// <summary>停在 S3，等待下一轮用户回答。</summary>
    Suspended,
}

/// <summary>一次图运行的结果。</summary>
/// <param name="Terminal">终态。</param>
/// <param name="SuspendNodeId">Suspended 时停留的节点。</param>
/// <param name="OutputText">短路口显或 S3 追问文本。</param>
/// <param name="Snapshot">本次运行结束时的状态快照。</param>
internal sealed record DToTRunResult(
    DToTTerminal Terminal,
    string? SuspendNodeId,
    string? OutputText,
    DToTStateSnapshot Snapshot);

/// <summary>图内保留目标字。</summary>
internal static class DToTReservedTargets {
    /// <summary>放行旧链路。</summary>
    public const string Pass = "__pass__";
    /// <summary>确定性短路回显。</summary>
    public const string ShortCircuitEcho = "__short_circuit_echo__";
    /// <summary>异常/超时统一落点。</summary>
    public const string FailOpen = "__fail_open__";

    /// <summary>保留字集合。</summary>
    public static readonly FrozenSet<string> All = new[] { Pass, ShortCircuitEcho, FailOpen }.ToFrozenSet(StringComparer.Ordinal);
}

/// <summary>状态机固定节点 id — 与 resources/dtot/state_machine.yml 一一对应。</summary>
internal static class DToTNodes {
    /// <summary>接收用户消息并判定是否任务语义。</summary>
    public const string Receive = "dtot.receive";
    /// <summary>三路历史检索。</summary>
    public const string CheckHistory = "dtot.check.history";
    /// <summary>完成度验证。</summary>
    public const string VerifyCompletion = "dtot.verify.completion";
    /// <summary>缺陷/变更级代码检索（2b/2c）。</summary>
    public const string VerifyDefect = "dtot.verify.defect";
    /// <summary>意图追问（唯一打断点）。</summary>
    public const string ClarifyIntent = "dtot.clarify.intent";
    /// <summary>意图解析失败后的纯问句兜底。</summary>
    public const string ClarifyFallback = "dtot.clarify.fallback";
    /// <summary>逐条打勾回显。</summary>
    public const string Echo = "dtot.echo";
    /// <summary>路由决策。</summary>
    public const string Dispatch = "dtot.dispatch";
}

/// <summary>事实表读取助手 — 类型不符/缺失时返回调用方给的兜底值，不做隐式转换。</summary>
internal static class DToTFactValues {
    /// <summary>读取字符串事实。</summary>
    /// <param name="facts">事实表。</param>
    /// <param name="key">事实名。</param>
    /// <param name="fallback">缺失或类型不符时的兜底值。</param>
    public static string GetString(IReadOnlyDictionary<string, FactValue> facts, string key, string fallback = "") =>
        facts.TryGetValue(key, out var value) && value.Kind == FactKind.String ? value.StringValue : fallback;

    /// <summary>读取布尔事实。</summary>
    /// <param name="facts">事实表。</param>
    /// <param name="key">事实名。</param>
    public static bool GetBool(IReadOnlyDictionary<string, FactValue> facts, string key) =>
        facts.TryGetValue(key, out var value) && value.Kind == FactKind.Bool && value.BoolValue;
}
