namespace AotSafety.Generator.Rules;

/// <summary>
/// 单编译符号级可达性图：收集声明/引用边 → 从保护根 BFS fixpoint → 提供候选是否可达。
/// 无名字集合判活、无整类免检；跨项目语义由 jcc-audit deadcode 承载。
/// </summary>
internal sealed class DeadCodeCompilationGraph {
    private readonly Compilation _compilation;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<ISymbol, HashSet<ISymbol>> _edges = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol> _declaredMethods = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol> _reachable = new(SymbolEqualityComparer.Default);
    private readonly List<MethodCandidate> _methodCandidates = new();
    private readonly List<TypeCandidate> _typeCandidates = new();
    private readonly List<EnumCandidate> _enumCandidates = new();

    /// <summary>初始化图构建器。</summary>
    /// <param name="compilation">当前编译。</param>
    /// <param name="cancellationToken">取消标记。</param>
    public DeadCodeCompilationGraph(Compilation compilation, CancellationToken cancellationToken) {
        _compilation = compilation;
        _cancellationToken = cancellationToken;
    }

    /// <summary>获取候选方法列表。</summary>
    public IReadOnlyList<MethodCandidate> MethodCandidates => _methodCandidates;

    /// <summary>获取候选类型列表。</summary>
    public IReadOnlyList<TypeCandidate> TypeCandidates => _typeCandidates;

    /// <summary>获取候选枚举列表。</summary>
    public IReadOnlyList<EnumCandidate> EnumCandidates => _enumCandidates;

    /// <summary>构建声明与引用边并计算可达 fixpoint。</summary>
    public void Build() {
        CollectAllTrees();
        SeedProtectionRoots();
        PropagateReachable();
    }

    /// <summary>判断符号是否从保护根可达。</summary>
    /// <param name="symbol">符号。</param>
    /// <returns>是否可达。</returns>
    public bool IsReachable(ISymbol symbol) => _reachable.Contains(symbol);

    private void CollectAllTrees() {
        foreach (var tree in _compilation.SyntaxTrees) {
            if (_cancellationToken.IsCancellationRequested) return;
            var model = _compilation.GetSemanticModel(tree);
            TraverseTree(tree.GetRoot(), model);
        }
    }

    private void TraverseTree(SyntaxNode root, SemanticModel model) {
        var stack = new Stack<TraversalFrame>();
        stack.Push(new TraversalFrame(root, null, null));
        while (stack.Count > 0) {
            if (_cancellationToken.IsCancellationRequested) return;
            var frame = stack.Pop();
            var next = ProcessFrame(frame, model);
            PushChildren(stack, frame.Node, next.Method, next.Type);
        }
    }

    private TraversalFrame ProcessFrame(TraversalFrame frame, SemanticModel model) {
        var currentMethod = frame.Method;
        var currentType = frame.Type;
        if (frame.Node is BaseTypeDeclarationSyntax typeDecl) {
            var declaredType = model.GetDeclaredSymbol(typeDecl, _cancellationToken) as INamedTypeSymbol;
            if (declaredType is not null) {
                currentType = declaredType;
                RegisterTypeDeclaration(typeDecl, declaredType);
            }
        }
        if (TryGetDeclaredMethod(frame.Node, model, out var methodSymbol) && methodSymbol is not null) {
            currentMethod = methodSymbol;
            _declaredMethods.Add(methodSymbol);
            RegisterMethodCandidate(frame.Node, methodSymbol);
        }
        if (currentMethod is null && frame.Node is PropertyDeclarationSyntax propertyDecl) {
            currentMethod = ResolvePropertySource(model, propertyDecl);
        }
        var source = (ISymbol?)currentMethod ?? currentType;
        if (source is not null) RecordReference(frame.Node, model, source);
        return new TraversalFrame(frame.Node, currentMethod, currentType);
    }

    private IMethodSymbol? ResolvePropertySource(SemanticModel model, PropertyDeclarationSyntax propertyDecl) {
        var symbol = model.GetDeclaredSymbol(propertyDecl, _cancellationToken) as IPropertySymbol;
        var accessor = symbol?.GetMethod ?? symbol?.SetMethod;
        if (accessor is null) return null;
        _declaredMethods.Add(accessor);
        return accessor;
    }

    private void PushChildren(Stack<TraversalFrame> stack, SyntaxNode node, IMethodSymbol? method, INamedTypeSymbol? type) {
        foreach (var child in node.ChildNodes()) stack.Push(new TraversalFrame(child, method, type));
    }

    private void RegisterTypeDeclaration(BaseTypeDeclarationSyntax syntax, INamedTypeSymbol symbol) {
        if (syntax is EnumDeclarationSyntax enumSyntax) {
            if (IsEnumCandidate(symbol)) _enumCandidates.Add(new EnumCandidate(symbol, enumSyntax));
            return;
        }
        if (symbol.DeclaredAccessibility != Accessibility.Internal) return;
        if (HasAttribute(symbol, "global::System.CodeDom.Compiler.GeneratedCodeAttribute")) return;
        if (syntax is TypeDeclarationSyntax typeSyntax) _typeCandidates.Add(new TypeCandidate(symbol, typeSyntax));
    }

    private static bool IsEnumCandidate(INamedTypeSymbol symbol) {
        if (symbol.DeclaredAccessibility is not (Accessibility.Internal or Accessibility.Private or Accessibility.ProtectedAndInternal))
            return false;
        if (HasAttribute(symbol, "global::System.FlagsAttribute")) return false;
        return !HasAttribute(symbol, "global::System.CodeDom.Compiler.GeneratedCodeAttribute");
    }

    private static bool HasAttribute(INamedTypeSymbol symbol, string fullName) =>
        symbol.GetAttributes().Any(attr => attr.AttributeClass is not null
            && attr.AttributeClass.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == fullName);

    private void RegisterMethodCandidate(SyntaxNode node, IMethodSymbol symbol) {
        if (node is not MethodDeclarationSyntax methodSyntax) return;
        if (symbol.MethodKind != MethodKind.Ordinary) return;
        if (symbol.DeclaredAccessibility is not (Accessibility.Private or Accessibility.Internal or Accessibility.ProtectedAndInternal))
            return;
        _methodCandidates.Add(new MethodCandidate(symbol, methodSyntax));
    }

    private bool TryGetDeclaredMethod(SyntaxNode node, SemanticModel model, out IMethodSymbol? method) {
        method = null;
        if (node is not (MethodDeclarationSyntax or ConstructorDeclarationSyntax or DestructorDeclarationSyntax
            or OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax or AccessorDeclarationSyntax
            or LocalFunctionStatementSyntax)) return false;
        method = model.GetDeclaredSymbol(node, _cancellationToken) as IMethodSymbol;
        return method is not null;
    }

    private void RecordReference(SyntaxNode node, SemanticModel model, ISymbol source) {
        switch (node) {
            case InvocationExpressionSyntax invocation:
                AddSymbolInfo(model, invocation, source);
                break;
            case ObjectCreationExpressionSyntax creation:
                AddSymbolInfo(model, creation, source);
                AddTypeInfo(model.GetTypeInfo(creation, _cancellationToken).Type, source);
                break;
            case ImplicitObjectCreationExpressionSyntax implicitCreation:
                AddSymbolInfo(model, implicitCreation, source);
                AddTypeInfo(model.GetTypeInfo(implicitCreation, _cancellationToken).Type, source);
                break;
            case MemberAccessExpressionSyntax memberAccess:
                AddSymbolInfo(model, memberAccess, source);
                break;
            case IdentifierNameSyntax identifier:
                if (!IsCoveredByParent(identifier)) AddSymbolInfo(model, identifier, source);
                break;
            case GenericNameSyntax genericName:
                if (!IsCoveredByParent(genericName)) AddSymbolInfo(model, genericName, source);
                break;
            case AttributeSyntax attribute:
                AddSymbolInfo(model, attribute, source);
                AddTypeInfo(model.GetTypeInfo(attribute, _cancellationToken).Type, source);
                break;
            case ConstructorInitializerSyntax initializer:
                AddSymbolInfo(model, initializer, source);
                break;
            case ElementAccessExpressionSyntax elementAccess:
                AddSymbolInfo(model, elementAccess, source);
                break;
            case TypeOfExpressionSyntax typeOf:
                AddTypeInfo(model.GetTypeInfo(typeOf.Type, _cancellationToken).Type, source);
                break;
        }
    }

    private static bool IsCoveredByParent(SyntaxNode node) {
        if (node.Parent is InvocationExpressionSyntax invocation && invocation.Expression == node) return true;
        if (node.Parent is MemberAccessExpressionSyntax memberAccess && memberAccess.Name == node) return true;
        if (node.Parent is ObjectCreationExpressionSyntax creation && creation.Type == node) return true;
        if (node.Parent is AttributeSyntax attribute && attribute.Name == node) return true;
        return false;
    }

    private void AddSymbolInfo(SemanticModel model, SyntaxNode node, ISymbol source) {
        var info = model.GetSymbolInfo(node, _cancellationToken);
        if (info.Symbol is not null) {
            AddSymbolTarget(info.Symbol, source);
            return;
        }
        foreach (var candidate in info.CandidateSymbols) AddSymbolTarget(candidate, source);
    }

    private void AddSymbolTarget(ISymbol symbol, ISymbol source) {
        switch (symbol) {
            case IMethodSymbol method:
                AddMethodTarget(method, source);
                break;
            case IPropertySymbol property:
                AddMethodTarget(property.GetMethod, source);
                AddMethodTarget(property.SetMethod, source);
                break;
            case IEventSymbol evt:
                AddMethodTarget(evt.AddMethod, source);
                AddMethodTarget(evt.RemoveMethod, source);
                break;
            case IFieldSymbol field when field.ContainingType?.TypeKind == TypeKind.Enum:
                AddEdge(source, field.ContainingType);
                break;
            case INamedTypeSymbol type:
                AddTypeTarget(type, source);
                break;
        }
    }

    private void AddMethodTarget(IMethodSymbol? method, ISymbol source) {
        if (method is null) return;
        var declared = FindDeclaredMethod(method);
        if (declared is not null) AddEdge(source, declared);
    }

    private ISymbol? FindDeclaredMethod(IMethodSymbol method) {
        if (_declaredMethods.Contains(method)) return method;
        if (_declaredMethods.Contains(method.OriginalDefinition)) return method.OriginalDefinition;
        if (_declaredMethods.Contains(method.ConstructedFrom)) return method.ConstructedFrom;
        if (method.ReducedFrom is not null && _declaredMethods.Contains(method.ReducedFrom)) return method.ReducedFrom;
        return null;
    }

    private void AddTypeInfo(ITypeSymbol? type, ISymbol source) {
        if (type is INamedTypeSymbol namedType) AddTypeTarget(namedType, source);
    }

    private void AddTypeTarget(INamedTypeSymbol type, ISymbol source) {
        var normalized = type.OriginalDefinition ?? type;
        AddEdge(source, normalized);
    }

    private void AddEdge(ISymbol source, ISymbol target) {
        if (!_edges.TryGetValue(source, out var targets)) {
            targets = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            _edges[source] = targets;
        }
        targets.Add(target);
    }

    private void SeedProtectionRoots() {
        foreach (var symbol in _declaredMethods) {
            if (symbol is IMethodSymbol method && DeadCodeRootSemantics.IsProtectionRoot(method))
                EnqueueReachable(symbol);
        }
    }

    private void PropagateReachable() {
        var queue = new Queue<ISymbol>(_reachable);
        while (queue.Count > 0) {
            if (_cancellationToken.IsCancellationRequested) return;
            var current = queue.Dequeue();
            EnqueueContainingTypes(current, queue);
            if (!_edges.TryGetValue(current, out var targets)) continue;
            foreach (var target in targets) EnqueueReachable(target, queue);
        }
    }

    private void EnqueueContainingTypes(ISymbol symbol, Queue<ISymbol> queue) {
        var containingType = symbol is IMethodSymbol method ? method.ContainingType : symbol as INamedTypeSymbol;
        for (var current = containingType; current is not null; current = current.ContainingType) {
            EnqueueReachable(current, queue);
        }
    }

    private void EnqueueReachable(ISymbol symbol) {
        var queue = new Queue<ISymbol>();
        EnqueueReachable(symbol, queue);
    }

    private void EnqueueReachable(ISymbol symbol, Queue<ISymbol> queue) {
        if (_reachable.Add(symbol)) queue.Enqueue(symbol);
    }
}

/// <summary>候选方法（符号 + 声明语法）。</summary>
internal sealed class MethodCandidate {
    /// <summary>初始化候选方法。</summary>
    /// <param name="symbol">方法符号。</param>
    /// <param name="syntax">方法声明语法。</param>
    public MethodCandidate(IMethodSymbol symbol, MethodDeclarationSyntax syntax) {
        Symbol = symbol;
        Syntax = syntax;
    }

    /// <summary>获取方法符号。</summary>
    public IMethodSymbol Symbol { get; }
    /// <summary>获取方法声明语法。</summary>
    public MethodDeclarationSyntax Syntax { get; }
}

/// <summary>候选类型（符号 + 声明语法）。</summary>
internal sealed class TypeCandidate {
    /// <summary>初始化候选类型。</summary>
    /// <param name="symbol">类型符号。</param>
    /// <param name="syntax">类型声明语法。</param>
    public TypeCandidate(INamedTypeSymbol symbol, TypeDeclarationSyntax syntax) {
        Symbol = symbol;
        Syntax = syntax;
    }

    /// <summary>获取类型符号。</summary>
    public INamedTypeSymbol Symbol { get; }
    /// <summary>获取类型声明语法。</summary>
    public TypeDeclarationSyntax Syntax { get; }
}

/// <summary>候选枚举（符号 + 声明语法）。</summary>
internal sealed class EnumCandidate {
    /// <summary>初始化候选枚举。</summary>
    /// <param name="symbol">枚举符号。</param>
    /// <param name="syntax">枚举声明语法。</param>
    public EnumCandidate(INamedTypeSymbol symbol, EnumDeclarationSyntax syntax) {
        Symbol = symbol;
        Syntax = syntax;
    }

    /// <summary>获取枚举符号。</summary>
    public INamedTypeSymbol Symbol { get; }
    /// <summary>获取枚举声明语法。</summary>
    public EnumDeclarationSyntax Syntax { get; }
}

/// <summary>语法遍历栈帧（节点 + 当前方法/类型上下文）。</summary>
internal sealed class TraversalFrame {
    /// <summary>初始化遍历帧。</summary>
    /// <param name="node">语法节点。</param>
    /// <param name="method">当前方法上下文。</param>
    /// <param name="type">当前类型上下文。</param>
    public TraversalFrame(SyntaxNode node, IMethodSymbol? method, INamedTypeSymbol? type) {
        Node = node;
        Method = method;
        Type = type;
    }

    /// <summary>获取语法节点。</summary>
    public SyntaxNode Node { get; }
    /// <summary>获取当前方法上下文。</summary>
    public IMethodSymbol? Method { get; }
    /// <summary>获取当前类型上下文。</summary>
    public INamedTypeSymbol? Type { get; }
}