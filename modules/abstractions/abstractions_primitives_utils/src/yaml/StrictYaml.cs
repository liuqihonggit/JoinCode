namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 严格 YAML 校验助手 — 收敛各配置数据类重复的 key 白名单、布尔与数值校验。
/// <para>全部错误通过 <see cref="SimpleYaml.Fail"/> 抛出，统一带 <c>来源:行:列</c>；
/// 只做校验不做反射绑定，保持 NativeAOT 安全（DSG067 / ADR 0232）。</para>
/// </summary>
public static class StrictYaml {
    /// <summary>校验映射只包含白名单内的标量 key；出现未知或非标量 key 立即抛错。</summary>
    /// <param name="map">待校验映射。</param>
    /// <param name="allowed">允许的 key 集合。</param>
    /// <param name="source">来源标识。</param>
    /// <param name="scope">作用域描述（错误信息前缀）。</param>
    public static void EnsureOnlyKeys(YamlMappingNode map, IEnumerable<string> allowed, string source, string scope) {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(allowed);
        foreach (var key in map.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is null
                || !allowed.Contains(scalar.Value, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"{scope} 包含未知字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
    }

    /// <summary>读取必填布尔字段（只接受 <c>true</c> / <c>false</c>）。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">字段名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>布尔值。</returns>
    public static bool RequireBool(YamlMappingNode map, string key, string source) {
        var raw = SimpleYaml.RequireScalar(map, key, source);
        return raw switch {
            "true" => true,
            "false" => false,
            _ => throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须是 true 或 false，实际为 '{raw}'"),
        };
    }

    /// <summary>读取必填有限浮点字段（InvariantCulture，拒绝 NaN/Infinity）。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">字段名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>有限浮点值。</returns>
    public static double RequireFiniteDouble(YamlMappingNode map, string key, string source) {
        var raw = SimpleYaml.RequireScalar(map, key, source);
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value)) {
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须是有限数字，实际为 '{raw}'");
        }
        return value;
    }

    /// <summary>读取必填非负有限浮点字段。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">字段名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>非负有限浮点值。</returns>
    public static double RequireNonNegativeDouble(YamlMappingNode map, string key, string source) {
        var value = RequireFiniteDouble(map, key, source);
        if (value < 0)
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 不能为负数");
        return value;
    }

    /// <summary>读取必填整数字段（缺失报 <c>{scope}.{key} 必填且必须为整数</c>）。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">字段名。</param>
    /// <param name="source">来源标识。</param>
    /// <param name="scope">作用域描述（错误信息前缀）。</param>
    /// <returns>整数值。</returns>
    public static int RequireInt(YamlMappingNode map, string key, string source, string scope) =>
        SimpleYaml.TryGetInt(map, key, source)
        ?? throw SimpleYaml.Fail(source, map, $"{scope}.{key} 必填且必须为整数");

    /// <summary>读取必填正整数（缺失或小于等于 0 抛错）。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">字段名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>正整数。</returns>
    public static int RequirePositiveInt(YamlMappingNode map, string key, string source) {
        var value = SimpleYaml.TryGetInt(map, key, source)
            ?? throw SimpleYaml.Fail(source, map, $"缺少必填字段 '{key}'");
        if (value <= 0)
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须大于 0");
        return value;
    }

    /// <summary>读取必填非负整数（缺失或小于 0 抛错）。</summary>
    /// <param name="map">父映射。</param>
    /// <param name="key">字段名。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>非负整数。</returns>
    public static int RequireNonNegativeInt(YamlMappingNode map, string key, string source) {
        var value = SimpleYaml.TryGetInt(map, key, source)
            ?? throw SimpleYaml.Fail(source, map, $"缺少必填字段 '{key}'");
        if (value < 0)
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 不能为负数");
        return value;
    }
}