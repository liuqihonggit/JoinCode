namespace JoinCode.Abstractions.Protocol;

/// <summary>补全结果 — Candidates 为候选列表；Degraded 表示动态源失败/超时但已降级为空或静态候选。</summary>
public sealed class CompletionOutcome {
    /// <summary>候选列表。</summary>
    public string[] Candidates { get; init; } = [];

    /// <summary>是否发生降级（动态源超时/被白名单拒绝/解析失败）。</summary>
    public bool Degraded { get; init; }

    /// <summary>降级或路径错误的原因（仅诊断用，不阻断补全）。</summary>
    public string? Reason { get; init; }

    /// <summary>成功结果。</summary>
    public static CompletionOutcome Ok(IEnumerable<string> candidates) => new() { Candidates = candidates.ToArray() };

    /// <summary>降级结果。</summary>
    public static CompletionOutcome DegradedOutcome(string reason, IEnumerable<string>? candidates = null) =>
        new() { Candidates = candidates?.ToArray() ?? [], Degraded = true, Reason = reason };
}

/// <summary>
/// 协议补全引擎（ADR 0271 / TASK424 P4）— 只读取 <see cref="JccProtocol"/>：
/// 命令/别名/静态枚举/参数候选全部来自协议；动态候选源通过注入的解析器求值，超时或拒绝只降级不抛错。
/// </summary>
public static class ProtocolCompletion {
    private static readonly char[] RouteSeparators = ['.', '/', ' ', '\t'];

    /// <summary>按协议补全：route 定位命令或参数，partial 为前缀。</summary>
    public static CompletionOutcome Complete(
        JccProtocol protocol, string? route, string? partial, Func<DynamicSource, CompletionOutcome>? dynamicResolver = null) {
        var segments = (route ?? string.Empty).Split(RouteSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var node = protocol.Root;
        var start = segments.Length > 0 && string.Equals(segments[0], protocol.Root.Name, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        for (var i = start; i < segments.Length; i++) {
            var segment = segments[i];
            var parameter = FindParameter(node, segment);
            if (parameter is not null && i == segments.Length - 1)
                return CompleteParameter(parameter, partial ?? string.Empty, dynamicResolver);
            var child = FindSubCommand(node, segment);
            if (child is null)
                return new CompletionOutcome { Reason = "未知路径: " + segment };
            node = child;
        }
        return CompleteNode(node, partial ?? string.Empty);
    }

    /// <summary>按协议补全（异步动态源版本）：route 定位命令或参数，partial 为前缀。</summary>
    public static async Task<CompletionOutcome> CompleteAsync(
        JccProtocol protocol, string? route, string? partial, Func<DynamicSource, Task<CompletionOutcome>>? dynamicResolver = null) {
        var segments = (route ?? string.Empty).Split(RouteSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var node = protocol.Root;
        var start = segments.Length > 0 && string.Equals(segments[0], protocol.Root.Name, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        for (var i = start; i < segments.Length; i++) {
            var segment = segments[i];
            var parameter = FindParameter(node, segment);
            if (parameter is not null && i == segments.Length - 1)
                return await CompleteParameterAsync(parameter, partial ?? string.Empty, dynamicResolver).ConfigureAwait(false);
            var child = FindSubCommand(node, segment);
            if (child is null)
                return new CompletionOutcome { Reason = "未知路径: " + segment };
            node = child;
        }
        return CompleteNode(node, partial ?? string.Empty);
    }

    private static async Task<CompletionOutcome> CompleteParameterAsync(
        Parameter parameter, string partial, Func<DynamicSource, Task<CompletionOutcome>>? dynamicResolver) {
        var candidates = StaticParameterCandidates(parameter, partial);
        if (parameter.DynamicSource is null)
            return CompletionOutcome.Ok(Distinct(candidates));
        if (dynamicResolver is null)
            return CompletionOutcome.DegradedOutcome("未配置动态候选执行器", Distinct(candidates));
        CompletionOutcome dynamic;
        try {
            dynamic = await dynamicResolver(parameter.DynamicSource).ConfigureAwait(false);
        } catch (Exception ex) {
            return CompletionOutcome.DegradedOutcome("动态候选执行失败: " + ex.Message, Distinct(candidates));
        }
        foreach (var value in dynamic.Candidates ?? [])
            AddIfMatch(candidates, value, partial);
        return new CompletionOutcome {
            Candidates = Distinct(candidates),
            Degraded = dynamic.Degraded,
            Reason = dynamic.Reason,
        };
    }

    private static List<string> StaticParameterCandidates(Parameter parameter, string partial) {
        var candidates = new List<string>();
        foreach (var value in parameter.EnumValues ?? [])
            AddIfMatch(candidates, value, partial);
        if (parameter.Type == ProtocolValueType.Bool) {
            AddIfMatch(candidates, "true", partial);
            AddIfMatch(candidates, "false", partial);
        }
        return candidates;
    }

    private static CompletionOutcome CompleteNode(CommandNode node, string partial) {
        var candidates = new List<string>();
        if (partial.Length > 0 && partial[0] == '-') {
            foreach (var parameter in node.Parameters ?? []) {
                if (parameter.Early == true)
                    continue;
                AddIfMatch(candidates, parameter.Name, partial);
                if (!string.IsNullOrEmpty(parameter.ShortName))
                    AddIfMatch(candidates, parameter.ShortName, partial);
                if (!string.IsNullOrEmpty(parameter.AliasOf))
                    AddIfMatch(candidates, parameter.AliasOf, partial);
            }
        } else {
            foreach (var child in node.SubCommands ?? []) {
                AddIfMatch(candidates, child.Name, partial);
                foreach (var alias in child.Aliases ?? [])
                    AddIfMatch(candidates, alias.Name, partial);
            }
        }
        return CompletionOutcome.Ok(Distinct(candidates));
    }

    private static CompletionOutcome CompleteParameter(
        Parameter parameter, string partial, Func<DynamicSource, CompletionOutcome>? dynamicResolver) {
        var candidates = new List<string>();
        foreach (var value in parameter.EnumValues ?? [])
            AddIfMatch(candidates, value, partial);
        if (parameter.Type == ProtocolValueType.Bool) {
            AddIfMatch(candidates, "true", partial);
            AddIfMatch(candidates, "false", partial);
        }
        if (parameter.DynamicSource is null)
            return CompletionOutcome.Ok(Distinct(candidates));
        if (dynamicResolver is null)
            return CompletionOutcome.DegradedOutcome("未配置动态候选执行器", Distinct(candidates));
        CompletionOutcome dynamic;
        try {
            dynamic = dynamicResolver(parameter.DynamicSource);
        } catch (Exception ex) {
            return CompletionOutcome.DegradedOutcome("动态候选执行失败: " + ex.Message, Distinct(candidates));
        }
        foreach (var value in dynamic.Candidates ?? [])
            AddIfMatch(candidates, value, partial);
        return new CompletionOutcome {
            Candidates = Distinct(candidates),
            Degraded = dynamic.Degraded,
            Reason = dynamic.Reason,
        };
    }

    private static Parameter? FindParameter(CommandNode node, string segment) {
        foreach (var parameter in node.Parameters ?? []) {
            if (string.Equals(parameter.Name, segment, StringComparison.OrdinalIgnoreCase)
                || string.Equals(parameter.ShortName, segment, StringComparison.OrdinalIgnoreCase)
                || string.Equals(parameter.AliasOf, segment, StringComparison.OrdinalIgnoreCase)
                || string.Equals(parameter.Id, segment, StringComparison.OrdinalIgnoreCase))
                return parameter;
        }
        return null;
    }

    private static CommandNode? FindSubCommand(CommandNode node, string segment) {
        foreach (var child in node.SubCommands ?? []) {
            if (string.Equals(child.Name, segment, StringComparison.OrdinalIgnoreCase)
                || string.Equals(child.Id, segment, StringComparison.OrdinalIgnoreCase))
                return child;
            foreach (var alias in child.Aliases ?? []) {
                if (string.Equals(alias.Name, segment, StringComparison.OrdinalIgnoreCase))
                    return child;
            }
        }
        return null;
    }

    private static void AddIfMatch(List<string> candidates, string value, string partial) {
        if (value.Length == 0)
            return;
        if (partial.Length == 0 || value.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
            candidates.Add(value);
    }

    private static string[] Distinct(List<string> candidates) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>(candidates.Count);
        foreach (var candidate in candidates) {
            if (seen.Add(candidate))
                result.Add(candidate);
        }
        return result.ToArray();
    }
}
