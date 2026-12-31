namespace JoinCode.Abstractions.Values;

/// <summary>
/// 语义化版本号 — 跨接口传递的强类型版本；只做纯解析、归一化与比较，不做版本兼容/升级判定，不执行任何 IO。
/// <para>归一化规则（<see cref="Parse"/>/<see cref="TryParse"/> 写死）：仅主版本号 "1" 归一化为 1.0.0；
/// 两段式 "1.2" 归一化为 1.2.0；三段式 "1.2.3" 原样保留。支持可选预发布标识（如 "1.2.3-beta.1"）
/// 与构建元数据（如 "1.2.3+build.5"）；构建元数据不参与优先级比较与相等性判定。
/// default(SemanticVersion) 为「未设置」空版本（<see cref="IsEmpty"/>），不是合法版本号。
/// JSON 线上格式为裸字符串（归一化后的规范形式）。</para>
/// </summary>
[JsonConverter(typeof(SemanticVersionJsonConverter))]
public readonly record struct SemanticVersion : IComparable<SemanticVersion> {
    /// <summary>空版本 — 与 default(SemanticVersion) 等值，不是合法版本号。</summary>
    public static SemanticVersion Empty => default;

    private readonly (int Major, int Minor, int Patch, string? PreRelease, string? BuildMetadata)? _fields;

    /// <summary>主版本号 — 空版本返回 0。</summary>
    public int Major => _fields?.Major ?? 0;

    /// <summary>次版本号 — 空版本返回 0。</summary>
    public int Minor => _fields?.Minor ?? 0;

    /// <summary>修订号 — 空版本返回 0。</summary>
    public int Patch => _fields?.Patch ?? 0;

    /// <summary>预发布标识（如 beta.1）；正式发布为 null。</summary>
    public string? PreRelease => _fields?.PreRelease;

    /// <summary>构建元数据（如 build.5）；不参与优先级比较与相等性判定。</summary>
    public string? BuildMetadata => _fields?.BuildMetadata;

    /// <summary>是否为空版本（未设置）。</summary>
    public bool IsEmpty => _fields is null;

    /// <summary>规范形式字符串（如 1.2.3-beta.1）；空版本返回空串。</summary>
    public string Value => ToString();

    /// <summary>解析版本字符串 — null/空白、段数非法、段号非数字或预发布/元数据标识非法时抛出。</summary>
    /// <param name="value">版本字符串，支持 1 / 1.2 / 1.2.3 / 1.2.3-beta.1 / 1.2.3+build.5。</param>
    public static SemanticVersion Parse(string value) {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!TryParse(value, out var result))
            throw new ArgumentException($"SemanticVersion 需要语义化版本号（1 / 1.2 / 1.2.3[-beta.1][+build.5]），实际为 \"{value}\"", nameof(value));
        return result;
    }

    /// <summary>尝试解析版本字符串 — null/空白或格式非法返回 false 并给出空版本。</summary>
    /// <param name="value">待解析版本字符串。</param>
    /// <param name="result">解析结果；失败时为空版本。</param>
    public static bool TryParse(string? value, out SemanticVersion result) {
        result = Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var core = value.Trim();
        string? buildMetadata = null;
        var plus = core.IndexOf('+');
        if (plus >= 0) {
            buildMetadata = core[(plus + 1)..];
            core = core[..plus];
            if (!IsMetadataSegment(buildMetadata)) return false;
        }

        string? preRelease = null;
        var dash = core.IndexOf('-');
        if (dash >= 0) {
            preRelease = core[(dash + 1)..];
            core = core[..dash];
            if (!IsPreRelease(preRelease)) return false;
        }

        var segments = core.Split('.');
        if (segments.Length is < 1 or > 3) return false;
        if (!TryParseSegment(segments[0], out var major)) return false;
        var minor = 0;
        var patch = 0;
        if (segments.Length >= 2 && !TryParseSegment(segments[1], out minor)) return false;
        if (segments.Length == 3 && !TryParseSegment(segments[2], out patch)) return false;

        result = new SemanticVersion(major, minor, patch, preRelease, buildMetadata);
        return true;
    }

    /// <summary>按 SemVer 优先级比较：主/次/修订号数值比较（1.10 &gt; 1.9），预发布按标识逐段比较，构建元数据不参与。</summary>
    public int CompareTo(SemanticVersion other) {
        if (IsEmpty && other.IsEmpty) return 0;
        if (IsEmpty) return -1;
        if (other.IsEmpty) return 1;

        var core = Major.CompareTo(other.Major);
        if (core != 0) return core;
        core = Minor.CompareTo(other.Minor);
        if (core != 0) return core;
        core = Patch.CompareTo(other.Patch);
        if (core != 0) return core;

        // 无预发布标识的版本优先于带预发布标识的版本。
        var leftPreRelease = PreRelease;
        var rightPreRelease = other.PreRelease;
        if (leftPreRelease is null && rightPreRelease is null) return 0;
        if (leftPreRelease is null) return 1;
        if (rightPreRelease is null) return -1;

        var leftIds = leftPreRelease.Split('.');
        var rightIds = rightPreRelease.Split('.');
        var common = Math.Min(leftIds.Length, rightIds.Length);
        for (var i = 0; i < common; i++) {
            var left = leftIds[i];
            var right = rightIds[i];
            var leftNumeric = int.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out var leftNumber);
            var rightNumeric = int.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var rightNumber);
            int identifierCompare;
            if (leftNumeric && rightNumeric) {
                identifierCompare = leftNumber.CompareTo(rightNumber);
            } else if (leftNumeric) {
                identifierCompare = -1;
            } else if (rightNumeric) {
                identifierCompare = 1;
            } else {
                identifierCompare = string.CompareOrdinal(left, right);
            }
            if (identifierCompare != 0) return identifierCompare;
        }

        return leftIds.Length.CompareTo(rightIds.Length);
    }

    private SemanticVersion(int major, int minor, int patch, string? preRelease, string? buildMetadata) =>
        _fields = (major, minor, patch, preRelease, buildMetadata);

    /// <summary>按主/次/修订号与预发布标识比较相等；构建元数据不参与相等性判定。</summary>
    public bool Equals(SemanticVersion other) {
        if (IsEmpty && other.IsEmpty) return true;
        if (IsEmpty || other.IsEmpty) return false;
        return Major == other.Major
            && Minor == other.Minor
            && Patch == other.Patch
            && string.Equals(PreRelease, other.PreRelease, StringComparison.Ordinal);
    }

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, PreRelease);

    /// <summary>返回规范形式字符串（空版本返回空串）。</summary>
    public override string ToString() {
        if (_fields is not { } fields) return string.Empty;
        var canonical = $"{fields.Major}.{fields.Minor}.{fields.Patch}";
        if (fields.PreRelease is not null) canonical += "-" + fields.PreRelease;
        if (fields.BuildMetadata is not null) canonical += "+" + fields.BuildMetadata;
        return canonical;
    }

    private static bool TryParseSegment(string segment, out int number) {
        number = 0;
        if (segment.Length == 0 || segment.Length > 10) return false;
        foreach (var c in segment) {
            if (!char.IsAsciiDigit(c)) return false;
        }
        // SemVer 数值标识不允许前导零（段本身为 "0" 除外）。
        if (segment.Length > 1 && segment[0] == '0') return false;
        return int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    private static bool IsPreRelease(string preRelease) {
        if (preRelease.Length == 0) return false;
        foreach (var identifier in preRelease.Split('.')) {
            if (identifier.Length == 0) return false;
            if (!IsIdentifier(identifier)) return false;
        }
        return true;
    }

    private static bool IsMetadataSegment(string metadata) {
        if (metadata.Length == 0) return false;
        foreach (var identifier in metadata.Split('.')) {
            if (identifier.Length == 0) return false;
            if (!IsIdentifier(identifier)) return false;
        }
        return true;
    }

    private static bool IsIdentifier(string identifier) {
        foreach (var c in identifier) {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-') return false;
        }
        return true;
    }
}

/// <summary>
/// SemanticVersion 的 JSON 转换器 — 线上格式保持裸字符串，null 反序列化为空版本，格式非法或非字符串 token 抛 <see cref="JsonException"/>。
/// </summary>
public sealed class SemanticVersionJsonConverter : JsonConverter<SemanticVersion> {
    /// <summary>允许 null 进入 Read，由 Read 归一化为空版本。</summary>
    public override bool HandleNull => true;

    /// <summary>读取 JSON 字符串为 SemanticVersion。</summary>
    public override SemanticVersion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch {
        JsonTokenType.Null => SemanticVersion.Empty,
        JsonTokenType.String => ReadString(reader.GetString()),
        _ => throw new JsonException($"SemanticVersion 需要字符串，实际为 {reader.TokenType}")
    };

    /// <summary>把 SemanticVersion 写为 JSON 字符串。</summary>
    public override void Write(Utf8JsonWriter writer, SemanticVersion value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);

    private static SemanticVersion ReadString(string? text) =>
        SemanticVersion.TryParse(text, out var version) ? version
            : throw new JsonException($"SemanticVersion 需要语义化版本号，实际为 \"{text}\"");
}
