namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC6020~JCC6023: LINQ 冗余链 —— AI 生成代码的高频坏味道，全部纯语法可判定。
/// <para>
/// <b>为什么单独成组</b>：这四种写法的语义完全等价于更短的写法，改造是**机械可替换**的，
/// 不存在「看情况」的判断。对 AI 而言这是最容易自我纠正的一类问题 —— 只要诊断里把替换后的
/// 完整表达式写出来，模型下一轮就能改对。
/// </para>
/// <para>
/// <b>成本等级：纯语法，零 SemanticModel 调用</b>。只注册 <c>InvocationExpression</c>，
/// 先做方法名文本比对，命中后才展开链式结构判定。
/// </para>
/// <para>
/// <b>一条遍历产出四条诊断</b>：四种模式互斥，命中即返回，不做重复分析。
/// </para>
/// </summary>
[AnalyzerRule(
    AnalyzerId = "LinqIdioms",
    Id = "JCC6020",
    Title = "LINQ 冗余: Where(pred) 后接终结方法，应把谓词直接传给终结方法",
    Description = "`Where(pred).{0}()` 会先构造一个中间迭代器、再多一层委托调用，语义与 `{1}` 完全等价。修复：直接写成 `{1}`，删掉 Where。",
    Category = "Performance",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "等价替换表: Where(p).Any() → Any(p); Where(p).Count() → Count(p); Where(p).First() → First(p); Where(p).SingleOrDefault() → SingleOrDefault(p); Where(p).All() → All(p)。例外: Where 后接 Select/OrderBy 等非终结操作不适用。")]
[AnalyzerRule(
    AnalyzerId = "LinqIdioms",
    Id = "JCC6021",
    Title = "LINQ 冗余: Count() 与 0 比较，应用 Any()",
    Description = "`{0}` 会遍历整个序列统计数量，而判断非空只需找到一个元素。修复：改用 `{1}` —— 语义相同，且在第一个元素处即可短路返回。",
    Category = "Performance",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "等价替换: Count() > 0 → Any(); Count() != 0 → Any(); Count() == 0 → !Any(); Count() >= 1 → Any(); Count() <= 0 → !Any()。注意: 若后续还需要具体数量, 应先取 count 变量再比较, 不要重复调用 Count()。")]
[AnalyzerRule(
    AnalyzerId = "LinqIdioms",
    Id = "JCC6022",
    Title = "LINQ 冗余: Select(x => x) 恒等投影，应直接删除",
    Description = "`Select({0} => {0})` 是恒等投影，不改变任何元素，只多一层迭代器与委托分配。修复：直接删除 `.Select(...)`，改用 `{1}`。",
    Category = "Performance",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "恒等投影无任何语义作用, 仅增加一层 MoveNext 与委托调用。修复: 删除 Select 整段。若原意是做类型转换为基类/接口, 那也应改在消费侧用协变或显式转换表达, 而非 Select(x => x)。")]
[AnalyzerRule(
    AnalyzerId = "LinqIdioms",
    Id = "JCC6023",
    Title = "LINQ 冗余: ToList()/ToArray() 只为取数量，应直接 Count()",
    Description = "`{0}` 先把整个序列物化成一个集合，随后只读 `{1}`。物化的唯一作用是分配一块内存，没有被复用。修复：改用 `{2}`，避免整份拷贝。",
    Category = "Performance",
    Severity = DiagnosticSeverity.Warning,
    IsEnabledByDefault = true,
    HelpLinkUri = "仅当物化结果只用于取数量时才适用。若同一物化结果还被后续多处复用, 保留 ToList() 是正确的 —— 那属于避免多重枚举, 不要改。多重枚举检测见 CA1851。")]
public sealed class LinqRedundancyRule : IAnalyzerRule {
    private static readonly IReadOnlyDictionary<string, DiagnosticDescriptor> Map =
        RuleDescriptorFactory.CreateAll<LinqRedundancyRule>();

    public IReadOnlyList<DiagnosticDescriptor> Descriptors { get; } = Map.Values.ToList();

    /// <summary>带谓词重载的终结方法 —— Where(p).Xxx() 可折叠为 Xxx(p)。</summary>
    private static readonly HashSet<string> PredicateTerminals = new(StringComparer.Ordinal) {
        "Any", "Count", "LongCount", "First", "FirstOrDefault",
        "Single", "SingleOrDefault", "Last", "LastOrDefault", "All",
    };

    public void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.InvocationExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx) {
        if (ctx.CancellationToken.IsCancellationRequested) return;

        var invocation = (InvocationExpressionSyntax)ctx.Node;
        if (invocation.Expression is not MemberAccessExpressionSyntax member) return;

        var methodName = member.Name.Identifier.ValueText;

        if (TryReportWhereFolding(ctx, invocation, member, methodName)) return;
        if (TryReportCountComparison(ctx, invocation, member, methodName)) return;
        if (TryReportIdentitySelect(ctx, invocation, member, methodName)) return;
        TryReportMaterializeForCount(ctx, invocation, member, methodName);
    }

    /// <summary>JCC6020: `source.Where(pred).Any()` → `source.Any(pred)`。</summary>
    private static bool TryReportWhereFolding(
        SyntaxNodeAnalysisContext ctx,
        InvocationExpressionSyntax invocation,
        MemberAccessExpressionSyntax member,
        string methodName) {
        if (!PredicateTerminals.Contains(methodName)) return false;
        if (invocation.ArgumentList.Arguments.Count != 0) return false;

        if (member.Expression is not InvocationExpressionSyntax whereCall) return false;
        if (whereCall.Expression is not MemberAccessExpressionSyntax whereMember) return false;
        if (whereMember.Name.Identifier.ValueText != "Where") return false;
        if (whereCall.ArgumentList.Arguments.Count != 1) return false;

        var source = whereMember.Expression.ToString().Trim();
        var predicate = whereCall.ArgumentList.Arguments[0].ToString().Trim();
        var replacement = source + "." + methodName + "(" + predicate + ")";

        ctx.ReportDiagnostic(Diagnostic.Create(
            Map["JCC6020"],
            invocation.GetLocation(),
            methodName,
            replacement));
        return true;
    }

    /// <summary>JCC6021: `seq.Count() > 0` → `seq.Any()`。</summary>
    private static bool TryReportCountComparison(
        SyntaxNodeAnalysisContext ctx,
        InvocationExpressionSyntax invocation,
        MemberAccessExpressionSyntax member,
        string methodName) {
        if (methodName != "Count") return false;
        if (invocation.ArgumentList.Arguments.Count != 0) return false;
        if (invocation.Parent is not BinaryExpressionSyntax binary) return false;

        var isLeft = binary.Left == invocation;
        var isRight = binary.Right == invocation;
        if (!isLeft && !isRight) return false;

        var other = isLeft ? binary.Right : binary.Left;
        if (other is not LiteralExpressionSyntax literal) return false;
        if (!literal.IsKind(SyntaxKind.NumericLiteralExpression)) return false;
        if (literal.Token.ValueText != "0" && literal.Token.ValueText != "1") return false;

        var isZero = literal.Token.ValueText == "0";
        var kind = binary.Kind();
        var source = member.Expression.ToString().Trim();

        // 把「Count() 与 0/1 比较」归一成「序列是否非空」
        var replacement = kind switch {
            SyntaxKind.GreaterThanExpression => isZero ? source + ".Any()" : null,
            SyntaxKind.NotEqualsExpression => isZero ? source + ".Any()" : null,
            SyntaxKind.EqualsExpression => isZero ? "!" + source + ".Any()" : null,
            SyntaxKind.LessThanOrEqualExpression => isZero ? "!" + source + ".Any()" : null,
            SyntaxKind.LessThanExpression => isZero ? null : "!" + source + ".Any()",
            SyntaxKind.GreaterThanOrEqualExpression => isZero ? null : source + ".Any()",
            _ => null,
        };

        if (replacement == null) return false;

        ctx.ReportDiagnostic(Diagnostic.Create(
            Map["JCC6021"],
            binary.GetLocation(),
            binary.ToString().Trim(),
            replacement));
        return true;
    }

    /// <summary>JCC6022: `Select(x => x)` 恒等投影。</summary>
    private static bool TryReportIdentitySelect(
        SyntaxNodeAnalysisContext ctx,
        InvocationExpressionSyntax invocation,
        MemberAccessExpressionSyntax member,
        string methodName) {
        if (methodName != "Select") return false;
        if (invocation.ArgumentList.Arguments.Count != 1) return false;

        if (invocation.ArgumentList.Arguments[0].Expression is not LambdaExpressionSyntax lambda) return false;

        var parameterName = lambda switch {
            SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier.ValueText,
            ParenthesizedLambdaExpressionSyntax paren when paren.ParameterList.Parameters.Count == 1
                => paren.ParameterList.Parameters[0].Identifier.ValueText,
            _ => null,
        };
        if (parameterName == null) return false;

        var body = lambda.Body as IdentifierNameSyntax;
        if (body == null || body.Identifier.ValueText != parameterName) return false;

        var source = member.Expression.ToString().Trim();
        ctx.ReportDiagnostic(Diagnostic.Create(
            Map["JCC6022"],
            invocation.GetLocation(),
            parameterName,
            source));
        return true;
    }

    /// <summary>JCC6023: `seq.ToList().Count` / `seq.ToArray().Length`。</summary>
    private static bool TryReportMaterializeForCount(
        SyntaxNodeAnalysisContext ctx,
        InvocationExpressionSyntax invocation,
        MemberAccessExpressionSyntax member,
        string methodName) {
        if (methodName != "ToList" && methodName != "ToArray") return false;
        if (invocation.ArgumentList.Arguments.Count != 0) return false;

        if (invocation.Parent is not MemberAccessExpressionSyntax countAccess) return false;
        var countName = countAccess.Name.Identifier.ValueText;
        if (countName != "Count" && countName != "Length") return false;

        // .Count() 是方法调用，不是「只取数量」的模式，跳过
        if (countAccess.Parent is InvocationExpressionSyntax) return false;

        var source = member.Expression.ToString().Trim();
        ctx.ReportDiagnostic(Diagnostic.Create(
            Map["JCC6023"],
            invocation.GetLocation(),
            invocation.ToString().Trim(),
            countName,
            source + ".Count()"));
        return true;
    }
}
