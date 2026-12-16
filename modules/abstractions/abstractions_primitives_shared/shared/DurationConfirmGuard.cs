namespace JoinCode.Abstractions.Configuration.FeatureFlags;

/// <summary>
/// 时长单位 — 声明式时长参数目录里每个参数值的语义单位。
/// <para>门卫据此把 AI 填写的原始数值换算成「秒 / 毫秒」两个客观量回显，逼迫 AI 复核数量级。</para>
/// </summary>
public enum DurationUnit {
    /// <summary>参数值是秒。</summary>
    Seconds,

    /// <summary>参数值是毫秒。</summary>
    Milliseconds,
}

/// <summary>
/// 时长二阶段确认判定结果。
/// </summary>
/// <param name="Decision">判定：放行 / 需确认。</param>
/// <param name="Message">拒绝消息（含客观换算事实与确认码）；放行时为 null。</param>
/// <param name="ConfirmHash">本轮生成的确认码；放行时为 null。</param>
/// <param name="MatchedParameterName">命中的时长参数名；放行时为 null。</param>
public sealed record DurationConfirmDecision(
    DurationConfirmVerdict Decision,
    string? Message,
    string? ConfirmHash,
    string? MatchedParameterName) {
    /// <summary>是否应拦截执行。</summary>
    public bool ShouldBlock => Decision != DurationConfirmVerdict.Pass;
}

/// <summary>门卫判定枚举。</summary>
public enum DurationConfirmVerdict {
    /// <summary>放行。</summary>
    Pass,

    /// <summary>第一轮：超阈值，回显事实并要求回传确认码。</summary>
    RequireConfirmation,

    /// <summary>第二轮：确认码或参数值不匹配（疑似单位/意图漂移）。</summary>
    Mismatch,
}

/// <summary>
/// 时长参数单位防错门卫 — ADR 0216。
/// <para>
/// AI 填写时长参数时存在秒/毫秒数量级混淆风险（如想等 120 毫秒却给声明为秒的 <c>timeout</c> 填 120，
/// 实际等了 120 秒）。本门卫是纯逻辑唯一判定真相，宿主中间件与 CLI local 路径都调用它，保证同一参数同一结论。
/// </para>
/// <para>
/// 协议：换算后秒数超过阈值时，第一轮回显「你输入了 X 秒 = Y 毫秒」+ 6 位确认码（SHA256 前 6 位），
/// 第二轮必须原样回传 <c>duration_confirm_hash</c> 且参数值逐字一致才放行（防参数漂移，复刻 ArgvHashNode）。
/// </para>
/// <para>开关与阈值走 <see cref="FeatureFlagCatalog"/>（AGENTS §3.2-10）；无法解析即 fail-closed。</para>
/// </summary>
public static class DurationConfirmGuard {
    /// <summary>第二轮回传确认码的参数名（两路径通用）。</summary>
    public const string ConfirmHashParameter = "duration_confirm_hash";

    /// <summary>hash 长度：与 ArgvHashNode 一致（SHA256 前 6 位 hex）。</summary>
    private const int HashLength = 6;

    /// <summary>
    /// 声明式时长参数目录 — 键为「工具键」（大小写不敏感），值为该工具下 {参数名 → 单位}。
    /// <para>新增 AI 可填的时长参数只改这里，不改门卫逻辑；工具键同时登记别名以覆盖宿主名与 CLI id。</para>
    /// </summary>
    private static readonly FrozenDictionary<string, FrozenDictionary<string, DurationUnit>> DurationParameters =
        new Dictionary<string, Dictionary<string, DurationUnit>>(StringComparer.OrdinalIgnoreCase) {
            // 宿主基础工具：Bash.timeout（base.yaml:107，单位=秒，默认 120）。
            ["Bash"] = new(StringComparer.OrdinalIgnoreCase) {
                ["timeout"] = DurationUnit.Seconds,
            },
            // CLI local 工具：sleep（SystemCommands.cs:55）。
            ["sleep"] = new(StringComparer.OrdinalIgnoreCase) {
                ["duration_seconds"] = DurationUnit.Seconds,
                ["tick_interval_seconds"] = DurationUnit.Seconds,
            },
        }.ToFrozenDictionary(
            static p => p.Key,
            static p => p.Value.ToFrozenDictionary(static q => q.Key, static q => q.Value),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>是否登记了某个工具的时长参数（供中间件快速跳过无时长参数的工具）。</summary>
    public static bool HasDurationParameters(string toolKey) =>
        !string.IsNullOrWhiteSpace(toolKey) && DurationParameters.ContainsKey(toolKey);

    /// <summary>
    /// 评估一次工具调用是否需要时长二阶段确认。
    /// </summary>
    /// <param name="toolKey">工具键（如 Bash / sleep，大小写不敏感）。</param>
    /// <param name="arguments">参数字典（键大小写不敏感查找由调用方保证传入原始字典；本方法按 OrdinalIgnoreCase 匹配）。</param>
    /// <param name="providedHash">第二轮回传的确认码；null/空表示第一轮。</param>
    /// <returns>判定结果。</returns>
    public static DurationConfirmDecision Evaluate(
        string toolKey,
        IReadOnlyDictionary<string, string> arguments,
        string? providedHash) {
        // 开关关闭 → 门卫整体 no-op（AGENTS §3.2-10）。key 与 JccFeatureFlag 枚举成员一致。
        if (!FeatureFlagCatalog.GetBool("DurationConfirm")) return Pass();

        if (string.IsNullOrWhiteSpace(toolKey)
            || arguments is null
            || !DurationParameters.TryGetValue(toolKey, out var specs)) {
            return Pass();
        }

        var thresholdSeconds = FeatureFlagCatalog.GetInt("DurationConfirmGuard.ConfirmAboveSeconds");

        // 第二轮（带确认码）：这是对「刚才那次超阈值调用」的确认重发。
        // 必须存在一个登记参数的当前值算出的 hash == 提供的 hash，才放行；
        // 任何改值（含改到阈值以下）都会让 hash 失配 → 拦截，杜绝「改数值沿用旧码」。
        // 想改用别的数值：去掉确认码重新发起（走第一轮，阈值内则直接放行）。
        if (!string.IsNullOrWhiteSpace(providedHash)) {
            var normalizedProvided = providedHash.Trim().TrimStart('#');
            foreach (var (paramName, unit) in specs) {
                if (!TryGetArgument(arguments, paramName, out var rawValue)) continue;
                if (!TryToSeconds(rawValue, unit, out var seconds)) {
                    // fail-closed：确认轮出现无法解析的登记参数 → 拒绝。
                    return Mismatch(toolKey, paramName, rawValue, unit, seconds: null, providedHash,
                        ComputeHash(toolKey, paramName, rawValue, unit));
                }
                var expected = ComputeHash(toolKey, paramName, rawValue, unit);
                if (string.Equals(expected, normalizedProvided, StringComparison.OrdinalIgnoreCase)) {
                    return Pass();
                }
            }
            // 没有任何参数匹配提供的确认码 → 漂移/伪造，拒绝。
            return MismatchForUnmatchedHash(toolKey, specs, arguments, providedHash);
        }

        // 第一轮（无确认码）：找第一个超阈值的登记参数 → 拦截回显。
        foreach (var (paramName, unit) in specs) {
            if (!TryGetArgument(arguments, paramName, out var rawValue)) continue;
            if (!TryToSeconds(rawValue, unit, out var seconds)) {
                // fail-closed：登记参数的值无法解析 → 按需要确认处理，不静默放行。
                return RequireConfirmation(toolKey, paramName, rawValue, unit, seconds: null, thresholdSeconds);
            }
            if (seconds > thresholdSeconds) {
                return RequireConfirmation(toolKey, paramName, rawValue, unit, seconds, thresholdSeconds);
            }
        }

        return Pass();
    }

    /// <summary>
    /// 计算确认码：SHA256(工具\0参数\0值\0单位) 前 6 位小写 hex。
    /// <para>复刻 ArgvHashNode 范式：确认码绑定原始参数值，防意图漂移而非加密。</para>
    /// </summary>
    public static string ComputeHash(string toolKey, string parameterName, string rawValue, DurationUnit unit) {
        var canonical = string.Join('\0', toolKey, parameterName, rawValue, unit.ToString());
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hashBytes).AsSpan(0, HashLength).ToString().ToLowerInvariant();
    }

    private static bool TryGetArgument(
        IReadOnlyDictionary<string, string> arguments,
        string name,
        out string value) {
        // 先精确匹配，再大小写不敏感匹配（调用方多为大小写不敏感字典，但兜底防漏）。
        if (arguments.TryGetValue(name, out var found)) {
            value = found;
            return true;
        }
        foreach (var pair in arguments) {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)) {
                value = pair.Value;
                return true;
            }
        }
        value = string.Empty;
        return false;
    }

    private static bool TryToSeconds(string rawValue, DurationUnit unit, out double seconds) {
        seconds = 0;
        if (!long.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw)) return false;
        seconds = unit == DurationUnit.Milliseconds ? raw / 1000.0 : raw;
        return true;
    }

    private static DurationConfirmDecision Pass() =>
        new(DurationConfirmVerdict.Pass, null, null, null);

    private static DurationConfirmDecision RequireConfirmation(
        string toolKey, string paramName, string rawValue, DurationUnit unit,
        double? seconds, int thresholdSeconds, string? hash = null) {
        var facts = BuildFacts(paramName, rawValue, unit, seconds);
        var code = hash ?? ComputeHash(toolKey, paramName, rawValue, unit);
        var message = $"""
            时长参数需要二阶段确认（第一轮）— 工具未执行。

            {facts}
            确认码：#{code}（仅用于防参数漂移，不是批准凭证）

            ✅ 单位无误：原样重发并在参数中附 {ConfirmHashParameter}={code}
            ✅ 单位填错：改用正确单位的数值重新发起（视为新一轮第一轮）
            ❌ 禁止：改数值但沿用旧确认码 — 判为参数漂移并拒绝
            ⚠️ 超过 {thresholdSeconds} 秒的时长必须二次确认，请复核数量级后再继续。
            """;
        return new DurationConfirmDecision(
            DurationConfirmVerdict.RequireConfirmation, message, code, paramName);
    }

    private static DurationConfirmDecision Mismatch(
        string toolKey, string paramName, string rawValue, DurationUnit unit,
        double? seconds, string? provided, string expected) {
        var facts = BuildFacts(paramName, rawValue, unit, seconds);
        var message = $"""
            时长二阶段确认失败：确认码不匹配（防参数/单位漂移）。

            {facts}
            提供的确认码：{provided ?? "(未提供)"}
            期望的确认码：#{expected}

            ✅ 作废重发：原样重发本轮参数并附正确的 {ConfirmHashParameter}={expected}
            ⚠️ 若单位填错，请改用正确单位的数值重新发起（视为新一轮第一轮）。
            """;
        return new DurationConfirmDecision(
            DurationConfirmVerdict.Mismatch, message, expected, paramName);
    }

    /// <summary>第二轮提供的确认码与任何登记参数都不匹配时，构造带期望码提示的拒绝。</summary>
    private static DurationConfirmDecision MismatchForUnmatchedHash(
        string toolKey,
        FrozenDictionary<string, DurationUnit> specs,
        IReadOnlyDictionary<string, string> arguments,
        string providedHash) {
        var (paramName, unit, rawValue) = specs
            .Select(spec => (Name: spec.Key, Unit: spec.Value, Raw: TryGetArgument(arguments, spec.Key, out var v) ? v : string.Empty))
            .FirstOrDefault();
        var expected = string.IsNullOrEmpty(rawValue)
            ? "(本次调用未提供时长参数，确认码作废；请去掉确认码重新发起)"
            : ComputeHash(toolKey, paramName, rawValue, unit);
        var seconds = TryToSeconds(rawValue, unit, out var s) ? s : (double?)null;
        return Mismatch(toolKey, paramName, rawValue, unit, seconds, providedHash, expected);
    }

    private static string BuildFacts(string paramName, string rawValue, DurationUnit unit, double? seconds) {
        var unitLabel = unit == DurationUnit.Seconds ? "秒" : "毫秒";
        var millis = seconds * 1000;
        return seconds is null
            ? $"- 参数：{paramName}={rawValue}（声明单位：{unitLabel}）\n- 换算：无法解析为数值，按需要确认处理"
            : $"- 参数：{paramName}={rawValue}（声明单位：{unitLabel}）\n- 换算：你输入了 {seconds.Value:0.###} 秒，是 {millis:0} 毫秒";
    }
}
