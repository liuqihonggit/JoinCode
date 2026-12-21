namespace JoinCode.Abstractions.Attributes;

/// <summary>
/// 标记 string 属性：null 与空串 "" 语义同义（均表示「无内容」）。
/// <para>分析器 JCC12014 消费：对此类属性使用 <c>is null</c> / <c>== null</c> 守卫会报 error，
/// 必须改用 <c>string.IsNullOrEmpty</c>。语义判断由类型作者在此声明，不由分析器猜测（ADR 0236）。</para>
/// <para>若字段需要区分「未提供」与「提供空值」，不要打此标记。</para>
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class NullAndEmptyEquivalentAttribute : Attribute;
