namespace Core.Tests.Query.DToT;

/// <summary>
/// D-ToT 谓词求值器真值表 — 12 个运算符全覆盖，类型不匹配一律 false（DSG055 §8.2/§8.7）。
/// </summary>
[Collection("DToT-Env")]
public sealed class DToTPredicateEvaluatorTests {
    private static bool Eval(string fact, PredicateOp op, FactValue value, params (string Key, FactValue Value)[] facts) {
        var map = facts.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
        return DToTPredicateEvaluator.Evaluate(new DToTPredicate(fact, op, value), map);
    }

    private static readonly FactValue S = FactValue.FromString("purpose");
    private static readonly FactValue I = FactValue.FromInt(2);
    private static readonly FactValue B = FactValue.FromBool(true);

    [Fact]
    public void Eq_MatchesSameKindAndValue() {
        Eval("k", PredicateOp.Eq, S, ("k", S)).Should().BeTrue();
        Eval("k", PredicateOp.Eq, FactValue.FromString("defect"), ("k", S)).Should().BeFalse();
        Eval("k", PredicateOp.Eq, I, ("k", S)).Should().BeFalse("跨类型不做隐式转换");
    }

    [Fact]
    public void Ne_IsInverseOfEq() {
        Eval("k", PredicateOp.Ne, FactValue.FromString("defect"), ("k", S)).Should().BeTrue();
        Eval("k", PredicateOp.Ne, I, ("k", S)).Should().BeTrue("类型不匹配视为不等");
    }

    [Theory]
    [InlineData("gt", 3, false)]
    [InlineData("gt", 2, false)]
    [InlineData("gte", 2, true)]
    [InlineData("lt", 1, false)]
    [InlineData("lt", 2, false)]
    [InlineData("lte", 2, true)]
    public void Comparators_WorkOnIntsOnly(string op, int right, bool expected) {
        DToTPredicateEvaluator.TryParseOp(op, out var predicateOp).Should().BeTrue();
        Eval("k", predicateOp, FactValue.FromInt(right), ("k", I)).Should().Be(expected);
        Eval("k", predicateOp, FactValue.FromInt(right), ("k", S)).Should().BeFalse("非整数不参与大小比较");
    }

    [Fact]
    public void In_And_NotIn_SupportStringAndIntMembership() {
        var domain = FactValue.FromArray(["purpose", "defect"]);
        Eval("k", PredicateOp.In, domain, ("k", S)).Should().BeTrue();
        Eval("k", PredicateOp.In, domain, ("k", FactValue.FromString("absent"))).Should().BeFalse();
        Eval("k", PredicateOp.NotIn, domain, ("k", FactValue.FromString("absent"))).Should().BeTrue();
        Eval("k", PredicateOp.In, FactValue.FromArray(["1", "2", "3"]), ("k", I)).Should().BeTrue();
    }

    [Fact]
    public void Emptiness_FollowsKindSemantics() {
        Eval("k", PredicateOp.IsEmpty, FactValue.FromString(""), ("k", FactValue.FromString(""))).Should().BeTrue();
        Eval("k", PredicateOp.IsEmpty, FactValue.FromString(""), ("k", FactValue.FromArray([]))).Should().BeTrue();
        Eval("k", PredicateOp.IsEmpty, FactValue.FromString(""), ("k", FactValue.FromInt(0))).Should().BeTrue();
        Eval("k", PredicateOp.IsEmpty, FactValue.FromString(""), ("k", FactValue.FromBool(false))).Should().BeTrue();
        Eval("k", PredicateOp.NotEmpty, FactValue.FromString(""), ("k", B)).Should().BeTrue();
        Eval("k", PredicateOp.IsEmpty, FactValue.FromString(""), ("missing", B)).Should().BeTrue("缺失事实按空处理");
    }

    [Fact]
    public void Exists_OnlyChecksPresence() {
        Eval("k", PredicateOp.Exists, FactValue.FromString(""), ("k", FactValue.FromString(""))).Should().BeTrue();
        Eval("k", PredicateOp.NotExists, FactValue.FromString(""), ("k", B)).Should().BeFalse();
        Eval("k", PredicateOp.NotExists, FactValue.FromString("")).Should().BeTrue();
    }

    [Theory]
    [InlineData("eq")]
    [InlineData("ne")]
    [InlineData("gt")]
    [InlineData("gte")]
    [InlineData("lt")]
    [InlineData("lte")]
    [InlineData("in")]
    [InlineData("not_in")]
    [InlineData("is_empty")]
    [InlineData("not_empty")]
    [InlineData("exists")]
    [InlineData("not_exists")]
    public void AllTwelveOps_AreRecognized(string raw) {
        DToTPredicateEvaluator.TryParseOp(raw, out _).Should().BeTrue();
    }

    [Fact]
    public void UnknownOp_IsRejected() => DToTPredicateEvaluator.TryParseOp("contains", out _).Should().BeFalse();
}
