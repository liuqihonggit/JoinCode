namespace AotSafety.Generator.Rules;

/// <summary>
/// 所有权流（OwnershipFlow 功能组）的公共事实判定 —— 把 Rust 的所有权语义映射到 C# 可判定的子集。
/// <para>
/// <b>为什么只借 Rust 的一半</b>：Rust 的所有权模型依赖「可线性类型 + 生命周期标注」，C# 两者都没有，
/// 无法移植全程借用检查。但 Rust 保障里真正消灭资源泄露的那一半是「资源实例必须恰好被消费一次」，
/// 这是纯基数（cardinality）问题 —— 只依赖「谁持有引用」和「引用是否唯一」，编译期完全可判定。
/// 本类只服务这个子集：<b>不做生命周期推演，只做所有权计数与转移点定位</b>。
/// </para>
/// <para>
/// <b>三层成本纪律</b>（ADR 0205 L1/L2、ADR 0186 启动预算）：
/// L0 <see cref="TryGetTransferOwner"/> 完全不碰 SemanticModel，纯语法树 parent 链判定；
/// L1 只有文本粗筛命中、且符号确认为同一 ILocalSymbol 后才认为是一次真实引用；
/// L2 方法体内不存在「new 出来的可释放局部变量」时整体返回，绝大多数方法零语义开销。
/// </para>
/// </summary>
internal static class OwnershipFacts {
    /// <summary>类型是否携带释放责任（实现 IDisposable 或 IAsyncDisposable）。</summary>
    public static bool CarriesDropResponsibility(
        ITypeSymbol? type,
        INamedTypeSymbol? idisposable,
        INamedTypeSymbol? asyncDisposable) {
        if (type == null || type.TypeKind == TypeKind.Error) return false;

        foreach (var iface in type.AllInterfaces) {
            if (idisposable != null && SymbolEqualityComparer.Default.Equals(iface, idisposable)) return true;
            if (asyncDisposable != null && SymbolEqualityComparer.Default.Equals(iface, asyncDisposable)) return true;
        }
        return false;
    }

    /// <summary>
    /// 初始化表达式是否为「获取所有权」。
    /// <para>
    /// 只认 new 表达式：new X() / new()。工厂方法（如 File.OpenRead）刻意不算 —— 工厂可能返回共享实例或缓存实例，
    /// 视为「不拥有」是零误报的保守选择，代价是漏报，已在规则 HelpLinkUri 中声明。
    /// </para>
    /// </summary>
    public static bool IsOwnershipAcquiringInit(ExpressionSyntax? initializer) {
        if (initializer == null) return false;
        return initializer is ObjectCreationExpressionSyntax
            || initializer is ImplicitObjectCreationExpressionSyntax;
    }

    /// <summary>
    /// 判定一次标识符引用是否构成「所有权转移」，是则给出拥有者键。
    /// <para>拥有者键形如 <c>field:_owner</c> / <c>element:_cache</c> / <c>collection:_items</c> / <c>return</c>。</para>
    /// <para>
    /// 除「赋值左值是裸标识符」一种情况外全部是纯语法判定。裸标识符必须查一次符号才能区分
    /// <c>_field = x</c>（转移给字段，构成新拥有者）与 <c>local = x</c>（局部别名，不构成新拥有者）——
    /// 这一处语义查询是必要的，且只发生在赋值左值上，稀疏且不可省略。
    /// </para>
    /// </summary>
    public static bool TryGetTransferOwner(
        ExpressionSyntax reference,
        SemanticModel semanticModel,
        CancellationToken cancellationToken,
        out string ownerKey) {
        ownerKey = string.Empty;

        var root = GetExpressionRoot(reference);
        var parent = root.Parent;

        if (parent is AssignmentExpressionSyntax assignment && assignment.Right == root) {
            if (assignment.Left is MemberAccessExpressionSyntax member) {
                ownerKey = "field:" + Normalize(member.ToString());
                return true;
            }
            if (assignment.Left is IdentifierNameSyntax plain && IsFieldOrProperty(plain, semanticModel, cancellationToken)) {
                ownerKey = "field:" + Normalize(plain.Identifier.ValueText);
                return true;
            }
            if (assignment.Left is ElementAccessExpressionSyntax element) {
                ownerKey = "element:" + Normalize(element.Expression.ToString());
                return true;
            }
            return false;
        }

        if (parent is ReturnStatementSyntax || parent is ArrowExpressionClauseSyntax) {
            ownerKey = "return";
            return true;
        }

        if (parent is ArgumentSyntax argument
            && argument.Parent != null
            && argument.Parent.Parent is InvocationExpressionSyntax invocation
            && IsCollectionCapture(invocation)) {
            ownerKey = "collection:" + Normalize(GetReceiverText(invocation));
            return true;
        }

        return false;
    }

    /// <summary>`x = null` 的左侧 —— 主动放弃所有权的正当写法，不算「转移后使用」。</summary>
    public static bool IsOwnershipRelinquish(IdentifierNameSyntax identifier) {
        if (identifier.Parent is AssignmentExpressionSyntax assignment && assignment.Left == identifier) {
            return assignment.Right.IsKind(SyntaxKind.NullLiteralExpression);
        }
        return false;
    }

    /// <summary>赋裸标识符时确认它是不是字段/属性 —— 是则写入即产生新拥有者，否则只是局部别名。</summary>
    private static bool IsFieldOrProperty(
        IdentifierNameSyntax identifier,
        SemanticModel semanticModel,
        CancellationToken cancellationToken) {
        var symbol = semanticModel.GetSymbolInfo(identifier, cancellationToken).Symbol;
        return symbol is IFieldSymbol || symbol is IPropertySymbol;
    }

    /// <summary>去掉 this. 前缀与空白，让 `_f = x` 与 `this._f = x` 归一为同一拥有者。</summary>
    public static string Normalize(string text) {
        var compact = text.Replace(" ", string.Empty);
        if (compact.StartsWith("this.", StringComparison.Ordinal)) return compact.Substring(5);
        return compact;
    }

    /// <summary>向外穿过强制转换 / 括号 / 空宽容 ! ，定位「表达式在本语句中的真实角色」。</summary>
    private static SyntaxNode GetExpressionRoot(ExpressionSyntax expression) {
        SyntaxNode current = expression;
        while (true) {
            var parent = current.Parent;
            if (parent is CastExpressionSyntax cast && cast.Expression == current) { current = cast; continue; }
            if (parent is ParenthesizedExpressionSyntax paren && paren.Expression == current) { current = paren; continue; }
            if (parent is PostfixUnaryExpressionSyntax postfix
                && postfix.Operand == current
                && postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression)) { current = postfix; continue; }
            return current;
        }
    }

    /// <summary>容器捕获：Add/Enqueue/Push/TryAdd/AddLast/AddFirst/Insert —— 集合从此持有该实例。</summary>
    private static bool IsCollectionCapture(InvocationExpressionSyntax invocation) {
        if (invocation.Expression is not MemberAccessExpressionSyntax member) return false;
        var name = member.Name.Identifier.ValueText;
        return name == "Add"
            || name == "Enqueue"
            || name == "Push"
            || name == "TryAdd"
            || name == "AddLast"
            || name == "AddFirst"
            || name == "Insert";
    }

    private static string GetReceiverText(InvocationExpressionSyntax invocation) {
        return invocation.Expression is MemberAccessExpressionSyntax member
            ? member.Expression.ToString()
            : invocation.Expression.ToString();
    }
}
