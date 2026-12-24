namespace JccAuditCli;

/// <summary>
/// 单项目事实抽取器：把 Compilation 降为紧凑方法/边/分派/实例化/根事实，随后可释放 Compilation。
/// </summary>
internal sealed class DeadCodeFactExtractor {
    private readonly LoadedProjectCompilation _loaded;
    private readonly DeadCodeRootsConfig _roots;
    private readonly DeadCodeProjectFacts _facts;
    private readonly Dictionary<string, IMethodSymbol> _symbols = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DeadCodeMethodFact> _methodFacts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dispatchTargetIds = new(StringComparer.Ordinal);
    private readonly Dictionary<SyntaxTree, SemanticModel> _models = new();

    private DeadCodeFactExtractor(LoadedProjectCompilation loaded, DeadCodeRootsConfig roots) {
        _loaded = loaded;
        _roots = roots;
        _facts = new DeadCodeProjectFacts { ProjectName = loaded.Name, ProjectPath = loaded.FilePath };
        _facts.IsTestProject = loaded.ProjectType.Contains("test", StringComparison.OrdinalIgnoreCase)
            || roots.TestProjects.Contains(loaded.Name, StringComparer.Ordinal);
        _facts.IsContractProject = roots.ContractProjects.Contains(loaded.Name, StringComparer.Ordinal)
            || (roots.UseProjectProperty && loaded.JccApiVisibility.Equals("public", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>抽取项目事实。</summary>
    /// <param name="loaded">已加载项目编译。</param>
    /// <param name="roots">根清单配置。</param>
    /// <returns>项目事实。</returns>
    public static DeadCodeProjectFacts Extract(LoadedProjectCompilation loaded, DeadCodeRootsConfig roots) {
        var extractor = new DeadCodeFactExtractor(loaded, roots);
        extractor.Run();
        return extractor._facts;
    }

    private void Run() {
        CollectTypes();
        CollectSyntaxFacts();
        CollectEdges();
        AddProjectRoots();
        foreach (var id in _dispatchTargetIds) {
            if (_methodFacts.TryGetValue(id, out var fact)) fact.IsDispatchTarget = true;
        }
        _facts.Methods.AddRange(_methodFacts.Values);
    }

    private void CollectTypes() {
        var namespaceStack = new Stack<INamespaceSymbol>();
        namespaceStack.Push(_loaded.Compilation.Assembly.GlobalNamespace);
        while (namespaceStack.Count > 0) {
            var ns = namespaceStack.Pop();
            foreach (var nested in ns.GetNamespaceMembers()) namespaceStack.Push(nested);
            foreach (var type in ns.GetTypeMembers()) CollectTypeTree(type);
        }
    }

    private void CollectTypeTree(INamedTypeSymbol rootType) {
        var stack = new Stack<INamedTypeSymbol>();
        stack.Push(rootType);
        while (stack.Count > 0) {
            var type = stack.Pop();
            RegisterTypeMembers(type);
            RegisterInterfaceDispatches(type);
            foreach (var member in type.GetMembers()) {
                if (member is INamedTypeSymbol nested) stack.Push(nested);
            }
        }
    }

    private void RegisterTypeMembers(INamedTypeSymbol type) {
        foreach (var member in type.GetMembers()) {
            switch (member) {
                case IMethodSymbol method:
                    RegisterMethod(method, type);
                    break;
                case IPropertySymbol property:
                    RegisterMethod(property.GetMethod, type);
                    RegisterMethod(property.SetMethod, type);
                    break;
                case IEventSymbol evt:
                    RegisterMethod(evt.AddMethod, type);
                    RegisterMethod(evt.RemoveMethod, type);
                    break;
            }
        }
    }

    private void RegisterMethod(IMethodSymbol? method, INamedTypeSymbol containingType) {
        if (method is null || method.IsImplicitlyDeclared) return;
        var normalized = DeadCodeSymbolId.Normalize(method);
        var id = DeadCodeSymbolId.ForMethod(normalized);
        if (id is null || _methodFacts.ContainsKey(id)) return;
        if (!normalized.Locations.Any(l => l.IsInSource)) return;
        var location = normalized.Locations.FirstOrDefault(l => l.IsInSource);
        var lineSpan = location?.GetLineSpan();
        var typeKey = DeadCodeSymbolId.ForTypeKey(containingType) ?? string.Empty;
        var isCandidate = !_facts.IsTestProject && IsCandidate(normalized) && !IsGeneratedPath(lineSpan?.Path);
        var fact = new DeadCodeMethodFact {
            Id = id,
            DisplayName = normalized.ToDisplayString(),
            Kind = normalized.MethodKind.ToString(),
            Project = _facts.ProjectName,
            FilePath = lineSpan?.Path ?? string.Empty,
            Line = lineSpan.HasValue ? lineSpan.Value.StartLinePosition.Line + 1 : 0,
            ContainingTypeId = typeKey,
            ContainingTypeDisplay = DeadCodeSymbolId.ForTypeDisplay(containingType) ?? string.Empty,
            IsCandidate = isCandidate,
            IsExternallyVisible = IsExternallyVisible(normalized),
            IsStaticConstructor = normalized.MethodKind == MethodKind.StaticConstructor,
            HasUserAttributes = HasUserAttributes(normalized),
            IsEntryPoint = normalized.IsStatic && normalized.Name == "Main" && normalized.MethodKind == MethodKind.Ordinary,
        };
        _methodFacts[id] = fact;
        _symbols[id] = normalized;
        if (HasGeneratorAttribute(normalized)) _facts.InstantiatedTypes.Add(typeKey);
        if (normalized.IsVirtual || normalized.IsAbstract || normalized.MethodKind == MethodKind.ExplicitInterfaceImplementation) {
            _dispatchTargetIds.Add(id);
        }
        RegisterOverrides(normalized, typeKey);
    }

    private void RegisterOverrides(IMethodSymbol method, string typeKey) {
        if (!method.IsOverride) return;
        var implId = DeadCodeSymbolId.ForMethod(method);
        if (implId is null) return;
        _dispatchTargetIds.Add(implId);
        var current = method.OverriddenMethod;
        var guard = 0;
        while (current is not null && guard < 32) {
            guard++;
            var slotId = DeadCodeSymbolId.ForMethod(current);
            if (slotId is not null) _facts.Dispatches.Add(new DeadCodeDispatchFact(slotId, implId, typeKey));
            current = current.OverriddenMethod;
        }
    }

    private void RegisterInterfaceDispatches(INamedTypeSymbol type) {
        var typeKey = DeadCodeSymbolId.ForTypeKey(type);
        if (typeKey is null) return;
        var typeVisible = IsExternallyVisibleType(type);
        foreach (var iface in type.AllInterfaces) {
            var markContract = typeVisible && IsExternallyVisibleType(iface);
            foreach (var member in iface.GetMembers()) RegisterInterfaceMember(type, typeKey, member, markContract);
        }
    }

    private void RegisterInterfaceMember(INamedTypeSymbol type, string typeKey, ISymbol member, bool markContract) {
        switch (member) {
            case IMethodSymbol ifaceMethod:
                AddDispatch(ifaceMethod, type.FindImplementationForInterfaceMember(ifaceMethod) as IMethodSymbol, typeKey, markContract);
                break;
            case IPropertySymbol ifaceProperty:
                RegisterPropertyDispatch(type, typeKey, ifaceProperty, markContract);
                break;
            case IEventSymbol ifaceEvent:
                RegisterEventDispatch(type, typeKey, ifaceEvent, markContract);
                break;
        }
    }

    private void RegisterPropertyDispatch(INamedTypeSymbol type, string typeKey, IPropertySymbol ifaceProperty, bool markContract) {
        var implProperty = type.FindImplementationForInterfaceMember(ifaceProperty) as IPropertySymbol;
        if (implProperty is null) return;
        AddDispatch(ifaceProperty.GetMethod, implProperty.GetMethod, typeKey, markContract);
        AddDispatch(ifaceProperty.SetMethod, implProperty.SetMethod, typeKey, markContract);
    }

    private void RegisterEventDispatch(INamedTypeSymbol type, string typeKey, IEventSymbol ifaceEvent, bool markContract) {
        var implEvent = type.FindImplementationForInterfaceMember(ifaceEvent) as IEventSymbol;
        if (implEvent is null) return;
        AddDispatch(ifaceEvent.AddMethod, implEvent.AddMethod, typeKey, markContract);
        AddDispatch(ifaceEvent.RemoveMethod, implEvent.RemoveMethod, typeKey, markContract);
    }

    private void AddDispatch(IMethodSymbol? slot, IMethodSymbol? impl, string typeKey, bool markContract) {
        if (slot is null || impl is null) return;
        var slotId = DeadCodeSymbolId.ForMethod(slot);
        var implId = DeadCodeSymbolId.ForMethod(impl);
        if (slotId is null || implId is null) return;
        _facts.Dispatches.Add(new DeadCodeDispatchFact(slotId, implId, typeKey));
        _dispatchTargetIds.Add(implId);
        if (markContract && _methodFacts.TryGetValue(implId, out var fact)) fact.IsExternallyVisible = true;
    }

    private void CollectSyntaxFacts() {
        foreach (var tree in _loaded.Compilation.SyntaxTrees) {
            var model = GetModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes()) {
                if (node is ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax) {
                    RecordInstantiation(model, node);
                } else if (node is AttributeSyntax attribute) {
                    CollectAttributeFacts(model, attribute);
                } else if (node is EqualsValueClauseSyntax equals && IsFieldOrPropertyInitializer(equals)) {
                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    CollectReferencedIds(model, equals, ids);
                    AddRoots(ids, RootKind("initializer"), _facts.ProjectName);
                }
            }
        }
    }

    private void CollectAttributeFacts(SemanticModel model, AttributeSyntax attribute) {
        var ctorIds = new HashSet<string>(StringComparer.Ordinal);
        AddSymbolIds(model.GetSymbolInfo(attribute).Symbol, ctorIds);
        AddRoots(ctorIds, RootKind("attribute"), attribute.Name.ToString());
        CollectAttributeStringMethodRoots(model, attribute);
        var argumentList = attribute.ArgumentList;
        if (argumentList is null) return;
        foreach (var argument in argumentList.Arguments) {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            CollectReferencedIds(model, argument.Expression, ids);
            AddRoots(ids, RootKind("attribute-arg"), attribute.Name.ToString());
        }
    }

    private void CollectAttributeStringMethodRoots(SemanticModel model, AttributeSyntax attribute) {
        var arguments = attribute.ArgumentList?.Arguments;
        var targetNode = attribute.Parent?.Parent;
        if (arguments is null || targetNode is null) return;
        var containingType = ResolveAttributeContainingType(model, targetNode);
        if (containingType is null) return;
        foreach (var argument in arguments) {
            if (model.GetConstantValue(argument.Expression) is not { HasValue: true, Value: string text }) continue;
            if (!IsSimpleIdentifier(text)) continue;
            foreach (var method in containingType.GetMembers(text).OfType<IMethodSymbol>()) {
                AddRoot(DeadCodeSymbolId.ForMethod(method) ?? string.Empty, RootKind("attribute-arg"), text);
            }
        }
    }

    private static INamedTypeSymbol? ResolveAttributeContainingType(SemanticModel model, SyntaxNode targetNode) {
        var symbol = model.GetDeclaredSymbol(targetNode);
        if (symbol is INamedTypeSymbol type) return type;
        if (symbol?.ContainingType is not null) return symbol.ContainingType;
        if (targetNode is not FieldDeclarationSyntax field) return null;
        var variable = field.Declaration.Variables.FirstOrDefault();
        return variable is null ? null : model.GetDeclaredSymbol(variable)?.ContainingType;
    }

    private static bool IsGeneratedPath(string? path) =>
        !string.IsNullOrEmpty(path)
        && (path.Contains("\\generated\\", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/generated/", StringComparison.OrdinalIgnoreCase));

    private static bool IsSimpleIdentifier(string text) {
        if (text.Length == 0 || (!char.IsLetter(text[0]) && text[0] != '_')) return false;
        foreach (var ch in text) {
            if (!char.IsLetterOrDigit(ch) && ch != '_') return false;
        }
        return true;
    }

    private void RecordInstantiation(SemanticModel model, SyntaxNode node) {
        var symbol = model.GetSymbolInfo(node).Symbol;
        var type = symbol is IMethodSymbol method
            ? method.ContainingType
            : model.GetTypeInfo(node).Type as INamedTypeSymbol;
        if (type is null) return;
        var current = type;
        var guard = 0;
        while (current is not null && guard < 64) {
            guard++;
            var key = DeadCodeSymbolId.ForTypeKey(current);
            if (key is not null) _facts.InstantiatedTypes.Add(key);
            current = current.BaseType;
        }
    }

    private void CollectEdges() {
        foreach (var pair in _symbols) {
            var targets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var syntaxRef in pair.Value.DeclaringSyntaxReferences) {
                var node = syntaxRef.GetSyntax();
                CollectReferencedIds(GetModel(node.SyntaxTree), node, targets);
            }
            foreach (var target in targets) {
                if (target != pair.Key) _facts.Edges.Add(new DeadCodeEdgeFact(pair.Key, target));
            }
        }
    }

    private static void CollectReferencedIds(SemanticModel model, SyntaxNode node, ISet<string> ids) {
        foreach (var descendant in node.DescendantNodesAndSelf()) AddNodeIds(model, descendant, ids);
    }

    private static void AddNodeIds(SemanticModel model, SyntaxNode node, ISet<string> ids) {
        if (node is not (SimpleNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax
            or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax
            or ElementAccessExpressionSyntax or ConstructorInitializerSyntax or AttributeSyntax)) return;
        if (IsCoveredByParent(node)) return;
        var info = model.GetSymbolInfo(node);
        if (info.Symbol is not null) {
            AddSymbolIds(info.Symbol, ids);
            return;
        }
        foreach (var candidate in info.CandidateSymbols) AddSymbolIds(candidate, ids);
    }

    private static bool IsCoveredByParent(SyntaxNode node) {
        if (node is SimpleNameSyntax && node.Parent is MemberAccessExpressionSyntax or InvocationExpressionSyntax
            or ObjectCreationExpressionSyntax or AttributeSyntax or ElementAccessExpressionSyntax) return true;
        return node is MemberAccessExpressionSyntax && node.Parent is InvocationExpressionSyntax invocation
            && invocation.Expression == node;
    }

    private static void AddSymbolIds(ISymbol? symbol, ISet<string> ids) {
        switch (symbol) {
            case IMethodSymbol method:
                AddMethodId(method, ids);
                break;
            case IPropertySymbol property:
                AddMethodId(property.GetMethod, ids);
                AddMethodId(property.SetMethod, ids);
                break;
            case IEventSymbol evt:
                AddMethodId(evt.AddMethod, ids);
                AddMethodId(evt.RemoveMethod, ids);
                break;
        }
    }

    private static void AddMethodId(IMethodSymbol? method, ISet<string> ids) {
        var id = DeadCodeSymbolId.ForMethod(method);
        if (id is not null) ids.Add(id);
    }

    private void AddProjectRoots() {
        if (_facts.IsTestProject) {
            foreach (var fact in _methodFacts.Values) AddRoot(fact.Id, "test", _facts.ProjectName);
            return;
        }
        foreach (var fact in _methodFacts.Values) AddProductRoots(fact);
    }

    private void AddProductRoots(DeadCodeMethodFact fact) {
        if (fact.IsStaticConstructor) AddRoot(fact.Id, "static-ctor", fact.ContainingTypeDisplay);
        if (fact.IsEntryPoint) AddRoot(fact.Id, "entry", fact.DisplayName);
        if (fact.HasUserAttributes) AddRoot(fact.Id, "attribute", fact.DisplayName);
        if (IsGeneratorEntry(_symbols[fact.Id])) AddRoot(fact.Id, "entry", fact.ContainingTypeDisplay);
        if (IsModuleInitializer(_symbols[fact.Id])) AddRoot(fact.Id, "entry", "ModuleInitializer");
        if (_facts.IsContractProject && fact.IsExternallyVisible) AddRoot(fact.Id, "contract", _facts.ProjectName);
        if (fact.IsExternallyVisible && _roots.ContractTypes.Any(entry => MatchesType(fact, entry))) {
            AddRoot(fact.Id, "contract", fact.ContainingTypeDisplay);
        }
        if (MatchesEntry(fact)) AddRoot(fact.Id, "entry", "roots.yaml");
        if (_roots.Assemblies.Any(entry => MatchesType(fact, entry))) AddAssemblyRoot(fact);
    }

    private void AddAssemblyRoot(DeadCodeMethodFact fact) {
        AddRoot(fact.Id, "assembly", fact.ContainingTypeDisplay);
        if (fact.ContainingTypeId.Length > 0) _facts.InstantiatedTypes.Add(fact.ContainingTypeId);
    }

    private bool MatchesEntry(DeadCodeMethodFact fact) {
        foreach (var entry in _roots.Entries) {
            if (string.IsNullOrWhiteSpace(entry)) continue;
            var normalized = entry.StartsWith("M:", StringComparison.Ordinal) ? entry[2..] : entry;
            if (fact.Id == entry || fact.Id == "M:" + normalized) return true;
            if (fact.Id.StartsWith("M:" + normalized + "(", StringComparison.Ordinal)) return true;
            if (fact.DisplayName == entry || fact.DisplayName.StartsWith(entry + "(", StringComparison.Ordinal)) return true;
            if (fact.ContainingTypeDisplay == normalized || fact.ContainingTypeId == normalized) return true;
        }
        return false;
    }

    private static bool MatchesType(DeadCodeMethodFact fact, string entry) {
        if (string.IsNullOrWhiteSpace(entry)) return false;
        var normalized = entry.StartsWith("T:", StringComparison.Ordinal) ? entry[2..] : entry;
        return fact.ContainingTypeId == normalized
            || fact.ContainingTypeDisplay == entry
            || fact.ContainingTypeDisplay == normalized;
    }

    private void AddRoot(string methodId, string kind, string detail) {
        if (methodId.Length == 0) return;
        _facts.Roots.Add(new DeadCodeRootFact(methodId, kind, detail));
    }

    private void AddRoots(IEnumerable<string> ids, string kind, string detail) {
        foreach (var id in ids) AddRoot(id, kind, detail);
    }

    private string RootKind(string productKind) => _facts.IsTestProject ? "test-" + productKind : productKind;

    private SemanticModel GetModel(SyntaxTree tree) {
        if (_models.TryGetValue(tree, out var model)) return model;
        var created = _loaded.Compilation.GetSemanticModel(tree);
        _models[tree] = created;
        return created;
    }

    private static bool IsFieldOrPropertyInitializer(EqualsValueClauseSyntax equals) =>
        equals.Parent is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax } }
        || equals.Parent is PropertyDeclarationSyntax;

    private static bool IsCandidate(IMethodSymbol method) {
        if (method.MethodKind != MethodKind.Ordinary) return false;
        if (method.IsImplicitlyDeclared || method.IsAbstract || method.IsExtern) return false;
        if (method.PartialDefinitionPart is not null || method.PartialImplementationPart is not null) return false;
        return method.DeclaringSyntaxReferences.Length > 0;
    }

    private static bool HasUserAttributes(IMethodSymbol method) =>
        method.GetAttributes().Any(a => !IsCompilerGeneratedAttribute(a));

    private static bool IsCompilerGeneratedAttribute(AttributeData attribute) {
        var ns = attribute.AttributeClass?.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        return ns.StartsWith("System.Runtime.CompilerServices", StringComparison.Ordinal);
    }

    private static bool IsExternallyVisible(IMethodSymbol method) {
        if (method.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)) return false;
        for (var type = method.ContainingType; type is not null; type = type.ContainingType) {
            if (type.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)) return false;
        }
        return true;
    }

    private static bool IsModuleInitializer(IMethodSymbol method) =>
        method.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.ModuleInitializerAttribute");

    private static bool HasGeneratorAttribute(IMethodSymbol method) {
        for (var type = method.ContainingType; type is not null; type = type.ContainingType) {
            if (type.GetAttributes().Any(a => a.AttributeClass?.Name == "GeneratorAttribute")) return true;
        }
        return false;
    }

    private static bool IsGeneratorEntry(IMethodSymbol method) {
        if (method.IsStatic || method.DeclaredAccessibility != Accessibility.Public) return false;
        if (method.Name is not ("Initialize" or "Execute")) return false;
        foreach (var iface in method.ContainingType.AllInterfaces) {
            var name = iface.ToDisplayString();
            if (name == "Microsoft.CodeAnalysis.IIncrementalGenerator" || name == "Microsoft.CodeAnalysis.ISourceGenerator") return true;
        }
        return false;
    }

    private static bool IsExternallyVisibleType(INamedTypeSymbol? type) {
        if (type is null) return false;
        for (var current = type; current is not null; current = current.ContainingType) {
            if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)) return false;
        }
        return true;
    }
}