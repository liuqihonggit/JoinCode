namespace Core.Query.DToT;

/// <summary>结构化转移谓词 <c>{ fact, op, value }</c>。</summary>
/// <param name="Fact">被求值的事实名。</param>
/// <param name="Op">运算符。</param>
/// <param name="Value">比较值（is_empty/exists 类运算符忽略）。</param>
internal sealed record DToTPredicate(string Fact, PredicateOp Op, FactValue Value);
