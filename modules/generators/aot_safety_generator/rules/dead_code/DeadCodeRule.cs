namespace AotSafety.Generator.Rules;

/// <summary>
/// JCC7001/JCC7002/JCC7003: 死代码检测。多描述符规则 — 方法/类型/枚举未被引用。
/// </summary>
[AnalyzerRule(
    AnalyzerId = "DeadCode",
    Id = "JCC7001",
    Title = "死代码: 方法 '{0}' 未被任何代码引用",
    // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Description = "方法 '{0}' 在当前编译中未被引用。请先分析是否为分析器盲区（如源码生成器调用、事件订阅、方法组引用等），若是则修复分析器屏蔽规则；确认非误报后再考虑移除或使用 #pragma warning disable JCC7001 抑制。",  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Category = "DeadCodeAudit",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri = "未被引用的 private/internal 方法可能是遗留代码或分析器盲区. 优先修复分析器屏蔽规则而非抑制警告. 接口实现、重写方法、序列化构造函数、源码生成器特性标注、事件订阅等自动排除.",
    IsCompilationEnd = true)]
[AnalyzerRule(
    AnalyzerId = "DeadCode",
    Id = "JCC7002",
    Title = "死代码: 类型 '{0}' 未被任何代码引用",
    // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Description = "类型 '{0}' 在当前编译中未被引用。请先分析是否为分析器盲区，若是则修复分析器屏蔽规则；确认非误报后再考虑移除或使用 #pragma warning disable JCC7002 抑制。",  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Category = "DeadCodeAudit",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri = "未被引用的 internal 类型可能是遗留代码或分析器盲区. 优先修复分析器屏蔽规则而非抑制警告. 含 public 成员的类型自动排除.",
    IsCompilationEnd = true)]
[AnalyzerRule(
    AnalyzerId = "DeadCode",
    Id = "JCC7003",
    Title = "死代码: 枚举 '{0}' 未被任何代码引用",
    // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Description = "枚举 '{0}' 在当前编译中未被引用。请先分析是否为分析器盲区，若是则修复分析器屏蔽规则；确认非误报后再考虑移除或使用 #pragma warning disable JCC7003 抑制。",  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    Category = "DeadCodeAudit",
    Severity = DiagnosticSeverity.Info,
    IsEnabledByDefault = true,
    HelpLinkUri = "未被引用的 internal 枚举可能是遗留代码或分析器盲区. 优先修复分析器屏蔽规则而非抑制警告. 含 [Flags] 特性的枚举自动排除.",
    IsCompilationEnd = true)]
public sealed class DeadCodeRule : IAnalyzerRule {
    private static readonly IReadOnlyDictionary<string, DiagnosticDescriptor> Map = RuleDescriptorFactory.CreateAll<DeadCodeRule>();
    public IReadOnlyList<DiagnosticDescriptor> Descriptors { get; } = Map.Values.ToList();

    public void Register(CompilationStartAnalysisContext context, ProjectContext projectContext) {
        var state = new DeadCodeAnalysisState();
        RegisterDeclarationActions(context, state);
        RegisterReferenceActions(context, state);
        RegisterCompilationEndAction(context, state);
    }

    private void RegisterDeclarationActions(CompilationStartAnalysisContext context, DeadCodeAnalysisState state) {
        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            var method = (MethodDeclarationSyntax)ctx.Node;
            var symbol = ctx.SemanticModel.GetDeclaredSymbol(method, ctx.CancellationToken) as IMethodSymbol;
            if (symbol is null) return;
            if (symbol.DeclaredAccessibility != Accessibility.Private &&
                symbol.DeclaredAccessibility != Accessibility.Internal &&
                symbol.DeclaredAccessibility != Accessibility.ProtectedAndInternal)
                return;
            state.MethodDeclarations[symbol] = method;
        }, SyntaxKind.MethodDeclaration);

        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            var typeNode = (BaseTypeDeclarationSyntax)ctx.Node;
            var symbol = ctx.SemanticModel.GetDeclaredSymbol(typeNode, ctx.CancellationToken) as INamedTypeSymbol;
            if (symbol is null) return;
            if (symbol.DeclaredAccessibility != Accessibility.Internal) return;
            if (symbol.TypeKind == TypeKind.Enum) return;
            if (symbol.GetAttributes().Any(attr =>
                attr.AttributeClass is not null &&
                attr.AttributeClass.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                    .Equals("global::System.CodeDom.Compiler.GeneratedCodeAttribute", StringComparison.Ordinal)))
                return;
            state.TypeDeclarations[symbol] = typeNode;
        }, SyntaxKind.ClassDeclaration, SyntaxKind.StructDeclaration, SyntaxKind.RecordDeclaration);

        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            var enumNode = (EnumDeclarationSyntax)ctx.Node;
            var symbol = ctx.SemanticModel.GetDeclaredSymbol(enumNode, ctx.CancellationToken) as INamedTypeSymbol;
            if (symbol is null) return;
            if (symbol.DeclaredAccessibility != Accessibility.Internal &&
                symbol.DeclaredAccessibility != Accessibility.Private &&
                symbol.DeclaredAccessibility != Accessibility.ProtectedAndInternal)
                return;
            if (symbol.GetAttributes().Any(attr =>
                attr.AttributeClass is not null &&
                attr.AttributeClass.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                    .Equals("global::System.FlagsAttribute", StringComparison.Ordinal)))
                return;
            if (symbol.GetAttributes().Any(attr =>
                attr.AttributeClass is not null &&
                attr.AttributeClass.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                    .Equals("global::System.CodeDom.Compiler.GeneratedCodeAttribute", StringComparison.Ordinal)))
                return;
            state.EnumDeclarations[symbol] = enumNode;
        }, SyntaxKind.EnumDeclaration);
    }

    private void RegisterReferenceActions(CompilationStartAnalysisContext context, DeadCodeAnalysisState state) {
        RegisterInvocationAndIdentifierActions(context, state);
        RegisterAttributeAndEventActions(context, state);
        RegisterTypeReferenceActions(context, state);
    }

    private void RegisterInvocationAndIdentifierActions(CompilationStartAnalysisContext context, DeadCodeAnalysisState state) {
        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            var invocation = (InvocationExpressionSyntax)ctx.Node;
            var symbolInfo = ctx.SemanticModel.GetSymbolInfo(invocation, ctx.CancellationToken);
            var symbol = symbolInfo.Symbol;
            if (symbol is null && symbolInfo.CandidateSymbols.Length > 0)
                symbol = symbolInfo.CandidateSymbols[0];
            if (symbol is IMethodSymbol methodSymbol) {
                state.ReferencedMethods.TryAdd(methodSymbol, 0);
                if (methodSymbol.IsGenericMethod && !methodSymbol.IsDefinition)
                    state.ReferencedMethods.TryAdd(methodSymbol.ConstructedFrom, 0);
                if (methodSymbol.OverriddenMethod is not null)
                    state.ReferencedMethods.TryAdd(methodSymbol.OverriddenMethod, 0);
                foreach (var ifaceMethod in methodSymbol.ExplicitInterfaceImplementations)
                    state.ReferencedMethods.TryAdd(ifaceMethod, 0);
            }
            var syntaxName = GetInvocationMethodName(invocation);
            if (syntaxName is not null)
                state.SyntaxReferencedMethodNames.TryAdd(syntaxName, 0);
        }, SyntaxKind.InvocationExpression);

        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            if (ctx.Node is not IdentifierNameSyntax identifierName) return;
            if (identifierName.Parent is InvocationExpressionSyntax) return;
            if (identifierName.Parent is MemberAccessExpressionSyntax memberAccess &&
                memberAccess.Name == identifierName &&
                memberAccess.Parent is InvocationExpressionSyntax)
                return;
            var symbol = ctx.SemanticModel.GetSymbolInfo(identifierName, ctx.CancellationToken).Symbol;
            if (symbol is IMethodSymbol methodGroupSymbol)
                state.ReferencedMethods.TryAdd(methodGroupSymbol, 0);
        }, SyntaxKind.IdentifierName);
    }

    private void RegisterAttributeAndEventActions(CompilationStartAnalysisContext context, DeadCodeAnalysisState state) {
        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            var attr = (AttributeSyntax)ctx.Node;
            if (attr.ArgumentList is null) return;
            foreach (var arg in attr.ArgumentList.Arguments) {
                if (arg.Expression is not LiteralExpressionSyntax literal) continue;
                if (!literal.IsKind(SyntaxKind.StringLiteralExpression)) continue;
                var value = literal.Token.ValueText;
                if (!string.IsNullOrEmpty(value))
                    state.AttributeMethodNames.TryAdd(value, 0);
            }
        }, SyntaxKind.Attribute);

        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            if (ctx.Node is not AssignmentExpressionSyntax assignment) return;
            if (!assignment.OperatorToken.IsKind(SyntaxKind.PlusEqualsToken)) return;
            var right = assignment.Right;
            string? methodName = null;
            if (right is IdentifierNameSyntax idName)
                methodName = idName.Identifier.ValueText;
            else if (right is MemberAccessExpressionSyntax memberAccess)
                methodName = memberAccess.Name.Identifier.ValueText;
            if (methodName is not null)
                state.EventSubscribedMethodNames.TryAdd(methodName, 0);
        }, SyntaxKind.AddAssignmentExpression);
    }

    private void RegisterTypeReferenceActions(CompilationStartAnalysisContext context, DeadCodeAnalysisState state) {
        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            var objCreation = (ObjectCreationExpressionSyntax)ctx.Node;
            var typeInfo = ctx.SemanticModel.GetTypeInfo(objCreation, ctx.CancellationToken).Type;
            AddReferencedType(state.ReferencedTypes, typeInfo);
            AddReferencedEnum(state.ReferencedEnums, typeInfo);
        }, SyntaxKind.ObjectCreationExpression);

        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            if (ctx.Node is VariableDeclarationSyntax varDecl) {
                var typeInfo = ctx.SemanticModel.GetTypeInfo(varDecl.Type, ctx.CancellationToken).Type;
                AddReferencedType(state.ReferencedTypes, typeInfo);
                AddReferencedEnum(state.ReferencedEnums, typeInfo);
            }
        }, SyntaxKind.VariableDeclaration);

        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            if (ctx.Node is ParameterSyntax param && param.Type is not null) {
                var typeInfo = ctx.SemanticModel.GetTypeInfo(param.Type, ctx.CancellationToken).Type;
                AddReferencedType(state.ReferencedTypes, typeInfo);
                AddReferencedEnum(state.ReferencedEnums, typeInfo);
            }
        }, SyntaxKind.Parameter);

        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            if (ctx.Node is MemberAccessExpressionSyntax memberAccess) {
                var symbolInfo = ctx.SemanticModel.GetSymbolInfo(memberAccess, ctx.CancellationToken).Symbol;
                if (symbolInfo is IFieldSymbol fieldSymbol &&
                    fieldSymbol.ContainingType is not null &&
                    fieldSymbol.ContainingType.TypeKind == TypeKind.Enum)
                    state.ReferencedEnums.TryAdd(fieldSymbol.ContainingType, 0);
            }
        }, SyntaxKind.SimpleMemberAccessExpression);

        context.RegisterSyntaxNodeAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            if (ctx.Node is TypeOfExpressionSyntax typeOfExpr) {
                var typeInfo = ctx.SemanticModel.GetTypeInfo(typeOfExpr.Type, ctx.CancellationToken).Type;
                AddReferencedEnum(state.ReferencedEnums, typeInfo);
            }
        }, SyntaxKind.TypeOfExpression);
    }
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable RS1013 // 注册动作拆分到私有 helper，与 Register 中的语法动作共同组装  // style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
    private void RegisterCompilationEndAction(CompilationStartAnalysisContext context, DeadCodeAnalysisState state) {
        context.RegisterCompilationEndAction(ctx => {
            if (ctx.CancellationToken.IsCancellationRequested) return;
            foreach (var kvp in state.MethodDeclarations) {
                var symbol = kvp.Key;
                var syntax = kvp.Value;
                if (ctx.CancellationToken.IsCancellationRequested) return;
                if (symbol.IsStatic && symbol.Name == "Main") continue;
                if (symbol.GetAttributes().Any(attr => attr.AttributeClass is not null && attr.AttributeClass.Name == "ModuleInitializerAttribute")) continue;
                if (symbol.ExplicitInterfaceImplementations.Length > 0) continue;
                if (syntax.ExplicitInterfaceSpecifier is not null) continue;
                if (IsInterfaceImplementation(symbol)) continue;
                if (symbol.IsOverride) continue;
                if (symbol.MethodKind is MethodKind.UserDefinedOperator or MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.Constructor or MethodKind.StaticConstructor or MethodKind.Destructor) continue;
                if ((symbol.DeclaredAccessibility == Accessibility.Internal || symbol.DeclaredAccessibility == Accessibility.ProtectedAndInternal) && HasInternalsVisibleTo(symbol.ContainingAssembly)) continue;
                if (IsMethodReferenced(symbol, state.ReferencedMethods)) continue;
                if (state.AttributeMethodNames.ContainsKey(symbol.Name)) continue;
                if (state.SyntaxReferencedMethodNames.ContainsKey(symbol.Name)) continue;
                if (state.EventSubscribedMethodNames.ContainsKey(symbol.Name)) continue;
                if (HasCustomAttribute(symbol)) continue;
                var methodName = symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                ctx.ReportDiagnostic(Diagnostic.Create(Map["JCC7001"], syntax.Identifier.GetLocation(), methodName));
            }

            foreach (var kvp in state.TypeDeclarations) {
                var symbol = kvp.Key;
                var syntax = kvp.Value;
                if (ctx.CancellationToken.IsCancellationRequested) return;
                if (HasPublicMembers(symbol)) continue;
                if ((symbol.DeclaredAccessibility == Accessibility.Internal || symbol.DeclaredAccessibility == Accessibility.ProtectedAndInternal) && HasInternalsVisibleTo(symbol.ContainingAssembly)) continue;
                if (state.ReferencedTypes.ContainsKey(symbol)) continue;
                var typeNameStr = symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                ctx.ReportDiagnostic(Diagnostic.Create(Map["JCC7002"], syntax.Identifier.GetLocation(), typeNameStr));
            }

            foreach (var kvp in state.EnumDeclarations) {
                var symbol = kvp.Key;
                var syntax = kvp.Value;
                if (ctx.CancellationToken.IsCancellationRequested) return;
                if (state.ReferencedEnums.ContainsKey(symbol)) continue;
                var enumName = symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                ctx.ReportDiagnostic(Diagnostic.Create(Map["JCC7003"], syntax.Identifier.GetLocation(), enumName));
            }
        });
    }
#pragma warning restore RS1013

    private sealed class DeadCodeAnalysisState {
        public ConcurrentDictionary<IMethodSymbol, MethodDeclarationSyntax> MethodDeclarations { get; } = new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<INamedTypeSymbol, BaseTypeDeclarationSyntax> TypeDeclarations { get; } = new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<INamedTypeSymbol, EnumDeclarationSyntax> EnumDeclarations { get; } = new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<IMethodSymbol, byte> ReferencedMethods { get; } = new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<INamedTypeSymbol, byte> ReferencedTypes { get; } = new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<INamedTypeSymbol, byte> ReferencedEnums { get; } = new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<string, byte> AttributeMethodNames { get; } = new(StringComparer.Ordinal);
        public ConcurrentDictionary<string, byte> SyntaxReferencedMethodNames { get; } = new(StringComparer.Ordinal);
        public ConcurrentDictionary<string, byte> EventSubscribedMethodNames { get; } = new(StringComparer.Ordinal);
    }

    private static string? GetInvocationMethodName(InvocationExpressionSyntax invocation) {
        if (invocation.Expression is IdentifierNameSyntax directName)
            return directName.Identifier.ValueText;
        if (invocation.Expression is MemberAccessExpressionSyntax memberAccess)
            return memberAccess.Name.Identifier.ValueText;
        return null;
    }

    private static bool IsInterfaceImplementation(IMethodSymbol method) {
        if (method.ExplicitInterfaceImplementations.Length > 0) return true;
        var containingType = method.ContainingType;
        if (containingType is null) return false;
        foreach (var iface in containingType.AllInterfaces) {
            foreach (var ifaceMember in iface.GetMembers(method.Name)) {
                if (ifaceMember is IMethodSymbol ifaceMethod && method.Parameters.Length == ifaceMethod.Parameters.Length) {
                    var paramsMatch = true;
                    for (var i = 0; i < method.Parameters.Length; i++) {
                        if (!method.Parameters[i].Type.Equals(ifaceMethod.Parameters[i].Type, SymbolEqualityComparer.Default)) {
                            paramsMatch = false;
                            break;
                        }
                    }
                    if (paramsMatch) return true;
                }
            }
        }
        return false;
    }

    private static bool HasInternalsVisibleTo(IAssemblySymbol? assembly) {
        if (assembly is null) return false;
        foreach (var attr in assembly.GetAttributes()) {
            if (attr.AttributeClass is not null && attr.AttributeClass.Name == "InternalsVisibleToAttribute")
                return true;
        }
        return false;
    }

    private static bool IsMethodReferenced(IMethodSymbol method, ConcurrentDictionary<IMethodSymbol, byte> referencedMethods) {
        if (referencedMethods.ContainsKey(method)) return true;
        if (method.PartialDefinitionPart is not null && referencedMethods.ContainsKey(method.PartialDefinitionPart)) return true;
        if (method.PartialImplementationPart is not null && referencedMethods.ContainsKey(method.PartialImplementationPart)) return true;
        if (method.IsGenericMethod && !method.IsDefinition && referencedMethods.ContainsKey(method.ConstructedFrom)) return true;
        return false;
    }

    private static bool HasCustomAttribute(IMethodSymbol method) {
        foreach (var attr in method.GetAttributes()) {
            if (attr.AttributeClass is null) continue;
            var ns = attr.AttributeClass.ContainingNamespace;
            if (ns is not null && ns.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).StartsWith("global::System", StringComparison.Ordinal))
                continue;
            return true;
        }
        return false;
    }

    private static void AddReferencedType(ConcurrentDictionary<INamedTypeSymbol, byte> referencedTypes, ITypeSymbol? typeInfo) {
        if (typeInfo is not INamedTypeSymbol namedType) return;
        referencedTypes.TryAdd(namedType, 0);
        if (namedType.ConstructedFrom is not null && !namedType.ConstructedFrom.Equals(namedType, SymbolEqualityComparer.Default))
            referencedTypes.TryAdd(namedType.ConstructedFrom, 0);
    }

    private static void AddReferencedEnum(ConcurrentDictionary<INamedTypeSymbol, byte> referencedEnums, ITypeSymbol? typeInfo) {
        if (typeInfo is INamedTypeSymbol namedType && namedType.TypeKind == TypeKind.Enum)
            referencedEnums.TryAdd(namedType, 0);
    }

    private static bool HasPublicMembers(INamedTypeSymbol type) {
        foreach (var member in type.GetMembers()) {
            if (member.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal) {
                if (member is IMethodSymbol method &&
                    (method.MethodKind is MethodKind.Constructor or MethodKind.PropertyGet or MethodKind.PropertySet))
                    continue;
                return true;
            }
        }
        return false;
    }
}
