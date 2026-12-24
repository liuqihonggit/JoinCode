namespace JccAuditCli;

/// <summary>
/// 单编译内符号级死代码分析结果。
/// </summary>
/// <param name="Findings">死代码发现列表。</param>
/// <param name="ProtectedCount">受保护（根/可达）方法数。</param>
internal sealed record DeadCodeSingleCompilationResult(List<DeadCodeFinding> Findings, int ProtectedCount);

/// <summary>
/// 单编译内符号级死代码分析器：构造方法可达性图并从编译内根做 BFS。
/// </summary>
internal sealed class DeadCodeSingleCompilationAnalyzer {
    private readonly Compilation _compilation;
    private readonly string _projectName;
    private readonly bool _hasInternalsVisibleTo;
    private readonly Dictionary<IMethodSymbol, HashSet<IMethodSymbol>> _edges = new(SymbolEqualityComparer.Default);
    private readonly HashSet<IMethodSymbol> _methods = new(SymbolEqualityComparer.Default);
    private readonly HashSet<IMethodSymbol> _roots = new(SymbolEqualityComparer.Default);

    /// <summary>构造分析器。</summary>
    /// <param name="compilation">目标编译。</param>
    /// <param name="projectName">项目名。</param>
    public DeadCodeSingleCompilationAnalyzer(Compilation compilation, string projectName) {
        _compilation = compilation;
        _projectName = projectName;
        _hasInternalsVisibleTo = compilation.Assembly.GetAttributes()
            .Any(a => a.AttributeClass?.Name == "InternalsVisibleToAttribute");
    }

    /// <summary>
    /// 执行分析。
    /// </summary>
    /// <returns>发现列表与受保护计数。</returns>
    public DeadCodeSingleCompilationResult Analyze() {
        CollectAssemblyTypes();
        CollectDeclarationRoots();
        BuildEdges();
        var reachable = ComputeReachable();
        var findings = BuildFindings(reachable);
        var protectedCount = _roots.Count(m => _methods.Contains(m));
        return new DeadCodeSingleCompilationResult(findings, protectedCount);
    }

    private void CollectAssemblyTypes() {
        var namespaceStack = new Stack<INamespaceSymbol>();
        namespaceStack.Push(_compilation.Assembly.GlobalNamespace);
        while (namespaceStack.Count > 0) {
            var ns = namespaceStack.Pop();
            foreach (var nestedNs in ns.GetNamespaceMembers()) namespaceStack.Push(nestedNs);
            foreach (var type in ns.GetTypeMembers()) CollectTypeTree(type);
        }
    }

    private void CollectTypeTree(INamedTypeSymbol rootType) {
        var stack = new Stack<INamedTypeSymbol>();
        stack.Push(rootType);
        while (stack.Count > 0) {
            var type = stack.Pop();
            foreach (var member in type.GetMembers()) {
                if (member is INamedTypeSymbol nestedType) {
                    stack.Push(nestedType);
                    continue;
                }
                if (member is IMethodSymbol method) RegisterMethod(method);
            }
            RegisterInterfaceImplementations(type);
        }
    }

    private void RegisterMethod(IMethodSymbol method) {
        var normalized = Normalize(method);
        if (!normalized.Locations.Any(l => l.IsInSource)) return;
        _methods.Add(normalized);
        if (IsRoot(normalized)) _roots.Add(normalized);
    }

    private void RegisterInterfaceImplementations(INamedTypeSymbol type) {
        foreach (var iface in type.AllInterfaces) {
            foreach (var member in iface.GetMembers().OfType<IMethodSymbol>()) {
                var impl = type.FindImplementationForInterfaceMember(member) as IMethodSymbol;
                if (impl is null) continue;
                var normalized = Normalize(impl);
                if (_methods.Contains(normalized)) _roots.Add(normalized);
            }
        }
    }

    private bool IsRoot(IMethodSymbol method) {
        if (method.IsAbstract || method.IsVirtual || method.IsOverride) return true;
        if (method.MethodKind == MethodKind.ExplicitInterfaceImplementation) return true;
        if (method.MethodKind == MethodKind.StaticConstructor) return true;
        if (HasUserAttributes(method)) return true;
        if (IsEntryPoint(method)) return true;
        if (IsExternallyVisible(method)) return true;
        return IsInternalVisibleToFriend(method);
    }

    private static bool HasUserAttributes(IMethodSymbol method) =>
        method.GetAttributes().Any(a => !IsCompilerGeneratedAttribute(a));

    private static bool IsCompilerGeneratedAttribute(AttributeData attribute) {
        var ns = attribute.AttributeClass?.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        return ns.StartsWith("System.Runtime.CompilerServices", StringComparison.Ordinal);
    }

    private static bool IsEntryPoint(IMethodSymbol method) =>
        method.IsStatic && method.Name == "Main" && method.MethodKind == MethodKind.Ordinary;

    private static bool IsExternallyVisible(IMethodSymbol method) {
        if (method.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)) return false;
        for (var type = method.ContainingType; type is not null; type = type.ContainingType) {
            if (type.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)) return false;
        }
        return true;
    }

    private bool IsInternalVisibleToFriend(IMethodSymbol method) {
        if (!_hasInternalsVisibleTo) return false;
        return method.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedAndInternal;
    }

    private void CollectDeclarationRoots() {
        foreach (var tree in _compilation.SyntaxTrees) {
            var model = _compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes()) {
                if (node is AttributeSyntax attribute) AddAttributeArgumentRoots(model, attribute);
                else if (node is EqualsValueClauseSyntax equals && IsFieldOrPropertyInitializer(equals)) AddReferencedRoots(model, equals);
            }
        }
    }

    private static bool IsFieldOrPropertyInitializer(EqualsValueClauseSyntax equals) =>
        equals.Parent is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax } }
        || equals.Parent is PropertyDeclarationSyntax;

    private void AddAttributeArgumentRoots(SemanticModel model, AttributeSyntax attribute) {
        var argumentList = attribute.ArgumentList;
        if (argumentList is null) return;
        foreach (var argument in argumentList.Arguments) AddReferencedRoots(model, argument.Expression);
    }

    private void AddReferencedRoots(SemanticModel model, SyntaxNode node) {
        foreach (var descendant in node.DescendantNodesAndSelf()) {
            var targets = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            AddResolvedTargets(model, descendant, targets);
            foreach (var target in targets) {
                if (_methods.Contains(target)) _roots.Add(target);
            }
        }
    }

    private void BuildEdges() {
        foreach (var method in _methods) {
            var targets = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            foreach (var syntaxRef in method.DeclaringSyntaxReferences) {
                var node = syntaxRef.GetSyntax();
                var model = _compilation.GetSemanticModel(node.SyntaxTree);
                CollectTargets(model, node, targets);
            }
            if (targets.Count > 0) _edges[method] = targets;
        }
    }

    private void CollectTargets(SemanticModel model, SyntaxNode node, HashSet<IMethodSymbol> targets) {
        foreach (var descendant in node.DescendantNodes()) {
            var resolved = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            AddResolvedTargets(model, descendant, resolved);
            foreach (var target in resolved) {
                if (_methods.Contains(target)) targets.Add(target);
            }
        }
    }

    private static void AddResolvedTargets(SemanticModel model, SyntaxNode node, ISet<IMethodSymbol> targets) {
        if (node is not (SimpleNameSyntax or InvocationExpressionSyntax or ObjectCreationExpressionSyntax
            or ImplicitObjectCreationExpressionSyntax or ElementAccessExpressionSyntax
            or ConstructorInitializerSyntax or AttributeSyntax)) return;
        var symbol = model.GetSymbolInfo(node).Symbol;
        AddSymbolTargets(symbol, targets);
    }

    private static void AddSymbolTargets(ISymbol? symbol, ISet<IMethodSymbol> targets) {
        switch (symbol) {
            case IMethodSymbol method:
                targets.Add(Normalize(method));
                break;
            case IPropertySymbol property:
                AddAccessor(property.GetMethod, targets);
                AddAccessor(property.SetMethod, targets);
                break;
            case IEventSymbol evt:
                AddAccessor(evt.AddMethod, targets);
                AddAccessor(evt.RemoveMethod, targets);
                break;
        }
    }

    private static void AddAccessor(IMethodSymbol? accessor, ISet<IMethodSymbol> targets) {
        if (accessor is not null) targets.Add(Normalize(accessor));
    }

    private static IMethodSymbol Normalize(IMethodSymbol method) {
        var reduced = method.ReducedFrom ?? method;
        return reduced.OriginalDefinition;
    }

    private HashSet<IMethodSymbol> ComputeReachable() {
        var reachable = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var queue = new Queue<IMethodSymbol>();
        foreach (var root in _roots) {
            if (reachable.Add(root)) queue.Enqueue(root);
        }
        while (queue.Count > 0) {
            var current = queue.Dequeue();
            if (!_edges.TryGetValue(current, out var next)) continue;
            foreach (var target in next) {
                if (reachable.Add(target)) queue.Enqueue(target);
            }
        }
        return reachable;
    }

    private List<DeadCodeFinding> BuildFindings(HashSet<IMethodSymbol> reachable) {
        var findings = new List<DeadCodeFinding>();
        foreach (var method in _methods) {
            if (!IsCandidate(method) || reachable.Contains(method)) continue;
            findings.Add(CreateFinding(method));
        }
        findings.Sort((a, b) => string.CompareOrdinal(a.Symbol, b.Symbol));
        return findings;
    }

    private static bool IsCandidate(IMethodSymbol method) {
        if (method.MethodKind != MethodKind.Ordinary) return false;
        if (method.IsImplicitlyDeclared || method.IsAbstract || method.IsExtern) return false;
        if (method.PartialDefinitionPart is not null || method.PartialImplementationPart is not null) return false;
        return method.DeclaringSyntaxReferences.Length > 0;
    }

    private DeadCodeFinding CreateFinding(IMethodSymbol method) {
        var location = method.Locations.FirstOrDefault(l => l.IsInSource);
        var lineSpan = location?.GetLineSpan();
        return new DeadCodeFinding {
            Symbol = method.GetDocumentationCommentId() ?? method.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            DisplayName = method.ToDisplayString(),
            Kind = "method",
            Verdict = DeadCodeVerdicts.Dead,
            Reason = "编译内从根不可达：private/internal 方法未被任何可达方法、字段初始化器、特性参数或入口引用",
            Root = null,
            Project = _projectName,
            FilePath = lineSpan?.Path ?? string.Empty,
            Line = lineSpan.HasValue ? lineSpan.Value.StartLinePosition.Line + 1 : 0,
        };
    }
}