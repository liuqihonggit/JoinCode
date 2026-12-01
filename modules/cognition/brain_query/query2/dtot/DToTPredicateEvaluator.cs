namespace Core.Query.DToT;

/// <summary>
/// 结构化谓词求值器 — 纯函数，无 IO、无时钟，可穷举真值表测试（DSG055 §8.2）。
/// <para>
/// 类型不匹配一律返回 <see langword="false"/>（fail-closed）：状态机 yml 写错时宁可走
/// 兜底转移，也不做隐式字符串/数字转换把错误藏起来。
/// </para>
/// </summary>
internal static class DToTPredicateEvaluator {
    /// <summary>
    /// 求值单条谓词。
    /// </summary>
    /// <param name="predicate">谓词。</param>
    /// <param name="facts">当前事实集合。</param>
    /// <returns>谓词是否成立。</returns>
    public static bool Evaluate(DToTPredicate predicate, IReadOnlyDictionary<string, FactValue> facts) {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(facts);

        var exists = facts.TryGetValue(predicate.Fact, out var actual);
        switch (predicate.Op) {
            case PredicateOp.Exists:
                return exists;
            case PredicateOp.NotExists:
                return !exists;
            case PredicateOp.IsEmpty:
                return !exists || actual.IsEmpty;
            case PredicateOp.NotEmpty:
                return exists && !actual.IsEmpty;
        }

        if (!exists) {
            return false;
        }

        return predicate.Op switch {
            PredicateOp.Eq => TypesMatch(actual, predicate.Value) && actual.Equals(predicate.Value),
            PredicateOp.Ne => !TypesMatch(actual, predicate.Value) || !actual.Equals(predicate.Value),
            PredicateOp.Gt => TryCompareInt(actual, predicate.Value, out var gt) && gt > 0,
            PredicateOp.Gte => TryCompareInt(actual, predicate.Value, out var gte) && gte >= 0,
            PredicateOp.Lt => TryCompareInt(actual, predicate.Value, out var lt) && lt < 0,
            PredicateOp.Lte => TryCompareInt(actual, predicate.Value, out var lte) && lte <= 0,
            PredicateOp.In => IsMember(actual, predicate.Value),
            PredicateOp.NotIn => !IsMember(actual, predicate.Value),
            _ => false,
        };
    }

    private static bool TypesMatch(FactValue left, FactValue right) => left.Kind == right.Kind;

    private static bool TryCompareInt(FactValue left, FactValue right, out int comparison) {
        comparison = 0;
        if (left.Kind != FactKind.Int || right.Kind != FactKind.Int) {
            return false;
        }
        comparison = left.IntValue.CompareTo(right.IntValue);
        return true;
    }

    /// <summary>判断事实是否为集合元素 — 字符串比字符串，整数比整数，类型不符返回 false。</summary>
    private static bool IsMember(FactValue actual, FactValue collection) {
        if (collection.Kind != FactKind.StringArray) {
            return false;
        }

        return actual.Kind switch {
            FactKind.String => collection.Items.Contains(actual.StringValue, StringComparer.Ordinal),
            FactKind.Int => collection.Items.Any(item =>
                int.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed == actual.IntValue),
            _ => false,
        };
    }

    /// <summary>
    /// 解析 yml 中的运算符文本（snake_case）。
    /// </summary>
    /// <param name="raw">运算符文本。</param>
    /// <param name="op">解析结果。</param>
    /// <returns>是否识别。</returns>
    public static bool TryParseOp(string raw, out PredicateOp op) {
        switch (raw) {
            case "eq": op = PredicateOp.Eq; return true;
            case "ne": op = PredicateOp.Ne; return true;
            case "gt": op = PredicateOp.Gt; return true;
            case "gte": op = PredicateOp.Gte; return true;
            case "lt": op = PredicateOp.Lt; return true;
            case "lte": op = PredicateOp.Lte; return true;
            case "in": op = PredicateOp.In; return true;
            case "not_in": op = PredicateOp.NotIn; return true;
            case "is_empty": op = PredicateOp.IsEmpty; return true;
            case "not_empty": op = PredicateOp.NotEmpty; return true;
            case "exists": op = PredicateOp.Exists; return true;
            case "not_exists": op = PredicateOp.NotExists; return true;
            default: op = default; return false;
        }
    }
}
