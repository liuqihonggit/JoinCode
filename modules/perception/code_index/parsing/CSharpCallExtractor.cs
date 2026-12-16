namespace JoinCode.CodeIndex.Ast;

/// <summary>
/// CollectCalls 方法的参数封装
/// </summary>
internal sealed record CollectCallsOptions(
    Node Node,
    string FilePath,
    HashSet<string> ClassNameSet,
    HashSet<string> InterfaceNameSet,
    Dictionary<string, string> VariableTypeMap,
    List<MethodLookupEntry> MethodLookup,
    SymbolIndex Symbols,
    Dictionary<string, string> ExtensionMethodMap,
    List<CallEdge> Calls);

/// <summary>
/// ResolveCalleeFqn 方法的参数封装
/// </summary>
internal sealed record ResolveCalleeOptions(
    Node InvocationNode,
    string CalleeName,
    string CallerFqn,
    CallKind CallKind,
    HashSet<string> ClassNameSet,
    HashSet<string> InterfaceNameSet,
    Dictionary<string, string> VariableTypeMap,
    SymbolIndex Symbols,
    Dictionary<string, string> ExtensionMethodMap);

/// <summary>
/// 方法查找条目
/// </summary>
internal sealed class MethodLookupEntry(string fqn, int startLine, int endLine) {
    /// <summary>方法全限定名</summary>
    public string Fqn { get; } = fqn;
    /// <summary>起始行号</summary>
    public int StartLine { get; } = startLine;
    /// <summary>结束行号</summary>
    public int EndLine { get; } = endLine;
}

/// <summary>
/// 符号索引 — 单一数据源，封装按全限定名和按名称查找，避免消费方线性扫描符号列表
/// </summary>
internal sealed class SymbolIndex {
    private readonly Dictionary<string, SymbolInfo> _byFqn;
    private readonly Dictionary<string, List<SymbolInfo>> _byName;

    /// <summary>从符号列表构建索引，保留同 FQN 首个（与 FirstOrDefault 语义一致）</summary>
    public SymbolIndex(IReadOnlyList<SymbolInfo> symbols) {
        _byFqn = new Dictionary<string, SymbolInfo>(symbols.Count, StringComparer.Ordinal);
        _byName = new Dictionary<string, List<SymbolInfo>>(symbols.Count, StringComparer.Ordinal);
        foreach (var s in symbols) {
            if (!_byFqn.ContainsKey(s.FullyQualifiedName)) {
                _byFqn[s.FullyQualifiedName] = s;
            }
            if (!_byName.TryGetValue(s.Name, out var list)) {
                list = new List<SymbolInfo>(1);
                _byName[s.Name] = list;
            }
            list.Add(s);
        }
    }

    /// <summary>从预构建字典构造（供单遍历联合构建使用，避免重复遍历）</summary>
    internal SymbolIndex(Dictionary<string, SymbolInfo> byFqn, Dictionary<string, List<SymbolInfo>> byName) {
        _byFqn = byFqn;
        _byName = byName;
    }

    /// <summary>按全限定名 O(1) 查找</summary>
    public bool TryGetByFqn(string fqn, [MaybeNullWhen(false)] out SymbolInfo symbol) => _byFqn.TryGetValue(fqn, out symbol);

    /// <summary>按名称查找，返回同名符号集合（通常 ≤3 个），消费方按 Kind 二次过滤</summary>
    public IEnumerable<SymbolInfo> GetByName(string name) =>
        _byName.TryGetValue(name, out var list) ? list : [];
}

/// <summary>
/// C# 调用关系提取器 — 基于 TreeSitter AST 解析调用表达式、对象创建、构造初始化器和事件处理器赋值
/// </summary>
public sealed class CSharpCallExtractor {
    /// <summary>
    /// 从源码提取调用关系
    /// </summary>
    /// <param name="sourceCode">C# 源代码</param>
    /// <param name="filePath">文件路径</param>
    /// <param name="symbols">已索引的符号列表</param>
    /// <returns>调用边列表</returns>
    public IReadOnlyList<CallEdge> ExtractCalls(string sourceCode, string filePath, IReadOnlyList<SymbolInfo> symbols) {
        ArgumentNullException.ThrowIfNull(sourceCode);
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(symbols);

        using var parser = TreeSitterParserPool.CreateDisposable();
        using var tree = parser.Parse(sourceCode);

        return ExtractCallsFromTree(tree.RootNode, filePath, symbols);
    }

    /// <summary>
    /// 从 AST 根节点提取调用关系
    /// </summary>
    /// <param name="rootNode">AST 根节点</param>
    /// <param name="filePath">文件路径</param>
    /// <param name="symbols">已索引的符号列表</param>
    /// <returns>调用边列表</returns>
    public IReadOnlyList<CallEdge> ExtractCallsFromTree(Node rootNode, string filePath, IReadOnlyList<SymbolInfo> symbols) {
        var classNameSet = BuildClassNameSet(symbols);
        var interfaceNameSet = BuildInterfaceNameSet(symbols);
        var variableTypeMap = BuildVariableTypeMap(rootNode, classNameSet);
        var methodLookup = BuildMethodLookup(symbols);
        var extensionMethodMap = BuildExtensionMethodMap(symbols);
        var symbolIndex = new SymbolIndex(symbols);
        var calls = new List<CallEdge>();

        CollectCalls(rootNode, filePath, classNameSet, interfaceNameSet, variableTypeMap, methodLookup, symbolIndex, extensionMethodMap, calls);

        return calls;
    }

    /// <summary>提取调用关系 — 接受预计算的 variableTypeMap，跳过 CollectVariableTypes 遍历（供联合遍历使用）</summary>
    public IReadOnlyList<CallEdge> ExtractCallsFromTreePrepared(
        Node rootNode, string filePath, IReadOnlyList<SymbolInfo> symbols,
        Dictionary<string, string> variableTypeMap) {
        var classNameSet = BuildClassNameSet(symbols);
        var interfaceNameSet = BuildInterfaceNameSet(symbols);
        var methodLookup = BuildMethodLookup(symbols);
        var extensionMethodMap = BuildExtensionMethodMap(symbols);
        var symbolIndex = new SymbolIndex(symbols);
        var calls = new List<CallEdge>();

        CollectCalls(rootNode, filePath, classNameSet, interfaceNameSet, variableTypeMap, methodLookup, symbolIndex, extensionMethodMap, calls);

        return calls;
    }

    internal static HashSet<string> BuildClassNameSet(IReadOnlyList<SymbolInfo> symbols) =>
        new(symbols
            .Where(s => s.Kind is SymbolKind.Class or SymbolKind.Struct)
            .Select(s => s.Name), StringComparer.Ordinal);

    internal static HashSet<string> BuildInterfaceNameSet(IReadOnlyList<SymbolInfo> symbols) =>
        new(symbols
            .Where(s => s.Kind == SymbolKind.Interface)
            .Select(s => s.Name), StringComparer.Ordinal);

    internal static List<MethodLookupEntry> BuildMethodLookup(IReadOnlyList<SymbolInfo> symbols) {
        var list = new List<MethodLookupEntry>(symbols.Count);
        foreach (var s in symbols) {
            if (s.Kind is SymbolKind.Method or SymbolKind.Constructor or SymbolKind.Property or SymbolKind.LocalFunction) {
                list.Add(new MethodLookupEntry(s.FullyQualifiedName, s.StartLine, s.EndLine));
            }
        }
        list.Sort(static (a, b) => a.StartLine.CompareTo(b.StartLine));
        return list;
    }

    private static Dictionary<string, string> BuildVariableTypeMap(Node rootNode, HashSet<string> classNameSet) {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        CollectVariableTypes(rootNode, classNameSet, map);
        return map;
    }

    internal static void CollectVariableTypes(Node node, HashSet<string> classNameSet, Dictionary<string, string> map) {
        var pending = new Stack<Node>();
        pending.Push(node);
        while (pending.Count > 0) {
            var current = pending.Pop();
            ProcessVariableTypeNode(current, current.Type, classNameSet, map);

            var children = current.NamedChildren;
            for (var i = children.Count - 1; i >= 0; i--) {
                pending.Push(children[i]);
            }
        }
    }

    /// <summary>处理单个节点的变量类型收集（不递归），供联合遍历调用</summary>
    internal static void ProcessVariableTypeNode(Node node, string nodeType, HashSet<string> classNameSet, Dictionary<string, string> map) {
        if (nodeType == "parameter") {
            CollectParameterVariableType(node, classNameSet, map);
        } else if (nodeType == "variable_declaration") {
            CollectVariableDeclarationTypes(node, map);
        }
    }

    /// <summary>收集所有参数/变量类型（不过滤 classNameSet），供 CollectSymbols 联合遍历使用</summary>
    internal static void ProcessVariableTypeNodeUnfiltered(Node node, string nodeType, Dictionary<string, string> map) {
        if (nodeType == "parameter") {
            var nameNode = node.GetChildForField(TreeSitterFieldIds.Name);
            var typeNode = node.GetChildForField(TreeSitterFieldIds.Type);
            if (nameNode is not null && typeNode is not null) {
                map[nameNode.Text] = typeNode.Text;
            }
        } else if (nodeType == "variable_declaration") {
            CollectVariableDeclarationTypes(node, map);
        } else if (nodeType == "field_declaration") {
            foreach (var child in node.NamedChildren) {
                if (child.Type == "variable_declaration") {
                    CollectVariableDeclarationTypes(child, map);
                }
            }
        }
    }

    /// <summary>
    /// 收集 parameter 变量类型（提取以扁平化嵌套）
    /// </summary>
    private static void CollectParameterVariableType(Node node, HashSet<string> classNameSet, Dictionary<string, string> map) {
        var nameNode = node.GetChildForField(TreeSitterFieldIds.Name);
        var typeNode = node.GetChildForField(TreeSitterFieldIds.Type);
        if (nameNode is null || typeNode is null) return;
        var typeName = typeNode.Text;
        if ((typeName.Length > 0 && char.IsUpper(typeName[0])) || classNameSet.Contains(typeName)) {
            map[nameNode.Text] = typeName;
        }
    }

    /// <summary>
    /// 收集 variable_declaration 变量类型（提取以扁平化嵌套）
    /// </summary>
    private static void CollectVariableDeclarationTypes(Node node, Dictionary<string, string> map) {
        var typeNode = node.GetChildForField(TreeSitterFieldIds.Type);
        if (typeNode is null) return;
        var typeName = typeNode.Text;
        foreach (var child in node.NamedChildren) {
            if (child.Type != "variable_declarator") continue;
            var nameNode = child.GetChildForField(TreeSitterFieldIds.Name);
            if (nameNode is not null) {
                map[nameNode.Text] = typeName;
            }
        }
    }

    internal static Dictionary<string, string> BuildExtensionMethodMap(IReadOnlyList<SymbolInfo> symbols) {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var symbol in symbols) {
            if (symbol.Kind is SymbolKind.Method && symbol.ParentSymbol is not null) {
                map[symbol.Name] = symbol.ParentSymbol;
            }
        }

        return map;
    }

    internal static void CollectCalls(
        Node node, string filePath,
        HashSet<string> classNameSet, HashSet<string> interfaceNameSet,
        Dictionary<string, string> variableTypeMap, List<MethodLookupEntry> methodLookup,
        SymbolIndex symbols, Dictionary<string, string> extensionMethodMap,
        List<CallEdge> calls) {

        var pending = new Stack<Node>();
        pending.Push(node);
        while (pending.Count > 0) {
            var current = pending.Pop();
            if (current.IsError) continue;

            ProcessCallNode(current, current.Type, filePath, classNameSet, interfaceNameSet, variableTypeMap, methodLookup, symbols, extensionMethodMap, calls);

            var children = current.NamedChildren;
            for (var i = children.Count - 1; i >= 0; i--) {
                pending.Push(children[i]);
            }
        }
    }

    /// <summary>处理单个节点的调用提取（不递归），供联合遍历调用</summary>
    internal static void ProcessCallNode(
        Node node, string nodeType, string filePath,
        HashSet<string> classNameSet, HashSet<string> interfaceNameSet,
        Dictionary<string, string> variableTypeMap, List<MethodLookupEntry> methodLookup,
        SymbolIndex symbols, Dictionary<string, string> extensionMethodMap,
        List<CallEdge> calls) {

        if (node.IsError) return;

        if (nodeType == "invocation_expression") {
            if (IsNameofExpression(node)) return;

            var edge = TryExtractInvocationEdge(node, filePath, classNameSet, interfaceNameSet, variableTypeMap, methodLookup, symbols, extensionMethodMap);
            if (edge is not null) {
                calls.Add(edge);
            }
        } else if (nodeType == "object_creation_expression") {
            var edge = TryExtractConstructorEdge(node, filePath, methodLookup);
            if (edge is not null) {
                calls.Add(edge);
            }
        } else if (nodeType == "constructor_initializer") {
            var edge = TryExtractConstructorInitializerEdge(node, filePath, methodLookup, symbols);
            if (edge is not null) {
                calls.Add(edge);
            }
        } else if (nodeType == "assignment_expression") {
            var edge = TryExtractEventHandlerEdge(node, filePath, methodLookup, symbols);
            if (edge is not null) {
                calls.Add(edge);
            }
        }
    }

    private static CallEdge? TryExtractEventHandlerEdge(Node assignmentNode, string filePath, List<MethodLookupEntry> methodLookup, SymbolIndex symbols) {
        var isEventAssignment = false;
        foreach (var child in assignmentNode.Children) {
            if (child.Type is "+=" or "-=") {
                isEventAssignment = true;
                break;
            }
        }

        if (!isEventAssignment) {
            return null;
        }

        var rightNode = assignmentNode.GetChildForField(TreeSitterFieldIds.Right);
        if (rightNode is null) {
            return null;
        }

        var handlerName = rightNode.Type == "identifier"
            ? rightNode.Text
            : rightNode.Type == "member_access_expression"
                ? rightNode.GetChildForField(TreeSitterFieldIds.Name)?.Text
                : null;

        if (handlerName is null) {
            return null;
        }

        var callerFqn = FindCallerFqn(assignmentNode, methodLookup);

        var parentClassFqn = ExtractParentClassFqn(callerFqn);
        if (parentClassFqn is not null) {
            var candidateFqn = $"{parentClassFqn}.{handlerName}";
            if (symbols.TryGetByFqn(candidateFqn, out var match)) {
                return new CallEdge {
                    CallerSymbol = callerFqn,
                    CalleeSymbol = candidateFqn,
                    CallSiteFilePath = filePath,
                    CallSiteLine = assignmentNode.StartPosition.Row + 1,
                    CallKind = CallKind.EventHandler
                };
            }
        }

        var globalMatch = symbols.GetByName(handlerName).FirstOrDefault(s => s.Kind is SymbolKind.Method);
        if (globalMatch is not null) {
            return new CallEdge {
                CallerSymbol = callerFqn,
                CalleeSymbol = globalMatch.FullyQualifiedName,
                CallSiteFilePath = filePath,
                CallSiteLine = assignmentNode.StartPosition.Row + 1,
                CallKind = CallKind.EventHandler
            };
        }

        return new CallEdge {
            CallerSymbol = callerFqn,
            CalleeSymbol = handlerName,
            CallSiteFilePath = filePath,
            CallSiteLine = assignmentNode.StartPosition.Row + 1,
            CallKind = CallKind.EventHandler
        };
    }

    private static bool IsNameofExpression(Node invocationNode) {
        var funcNode = invocationNode.GetChildForField(TreeSitterFieldIds.Function);
        return funcNode?.Type == "identifier" && funcNode.Text == "nameof";
    }

    private static CallEdge? TryExtractConstructorInitializerEdge(Node initializerNode, string filePath, List<MethodLookupEntry> methodLookup, SymbolIndex symbols) {
        var callerFqn = FindCallerFqn(initializerNode, methodLookup);
        var parentClassFqn = ExtractParentClassFqn(callerFqn);

        var isBaseInitializer = false;
        foreach (var child in initializerNode.Children) {
            if (child.Type == "base") {
                isBaseInitializer = true;
                break;
            }
        }

        if (isBaseInitializer) {
            var baseClassName = FindBaseClassNameFromAst(initializerNode);
            if (baseClassName is not null) {
                var baseClassFqn = FindSymbolFqn(baseClassName, symbols);
                return new CallEdge {
                    CallerSymbol = callerFqn,
                    CalleeSymbol = $"{baseClassFqn}.ctor",
                    CallSiteFilePath = filePath,
                    CallSiteLine = initializerNode.StartPosition.Row + 1,
                    CallKind = CallKind.Constructor
                };
            }
        } else {
            if (parentClassFqn is not null) {
                return new CallEdge {
                    CallerSymbol = callerFqn,
                    CalleeSymbol = $"{parentClassFqn}.ctor",
                    CallSiteFilePath = filePath,
                    CallSiteLine = initializerNode.StartPosition.Row + 1,
                    CallKind = CallKind.Constructor
                };
            }
        }

        return null;
    }

    private static CallEdge? TryExtractInvocationEdge(Node invocationNode, string filePath, HashSet<string> classNameSet, HashSet<string> interfaceNameSet, Dictionary<string, string> variableTypeMap, List<MethodLookupEntry> methodLookup, SymbolIndex symbols, Dictionary<string, string> extensionMethodMap) {
        var calleeName = ExtractCalleeName(invocationNode);
        if (calleeName is null) {
            return null;
        }

        var callerFqn = FindCallerFqn(invocationNode, methodLookup);
        var callKind = DetermineCallKind(invocationNode, calleeName, classNameSet, interfaceNameSet, variableTypeMap);
        var calleeFqn = ResolveCalleeFqn(new ResolveCalleeOptions(invocationNode, calleeName, callerFqn, callKind, classNameSet, interfaceNameSet, variableTypeMap, symbols, extensionMethodMap));

        return new CallEdge {
            CallerSymbol = callerFqn,
            CalleeSymbol = calleeFqn,
            CallSiteFilePath = filePath,
            CallSiteLine = invocationNode.StartPosition.Row + 1,
            CallKind = callKind
        };
    }

    private static CallEdge? TryExtractConstructorEdge(Node objectCreationNode, string filePath, List<MethodLookupEntry> methodLookup) {
        var typeNode = objectCreationNode.GetChildForField(TreeSitterFieldIds.Type);
        if (typeNode is null) {
            return null;
        }

        var typeName = typeNode.Text;
        var callerFqn = FindCallerFqn(objectCreationNode, methodLookup);

        return new CallEdge {
            CallerSymbol = callerFqn,
            CalleeSymbol = typeName,
            CallSiteFilePath = filePath,
            CallSiteLine = objectCreationNode.StartPosition.Row + 1,
            CallKind = CallKind.Constructor
        };
    }

    private static string? ExtractCalleeName(Node invocationNode) {
        var funcNode = invocationNode.GetChildForField(TreeSitterFieldIds.Function);
        if (funcNode is null) {
            return null;
        }

        if (funcNode.Type == "identifier") {
            return funcNode.Text;
        }

        if (funcNode.Type == "member_access_expression") {
            var nameNode = funcNode.GetChildForField(TreeSitterFieldIds.Name);
            return nameNode?.Text;
        }

        return funcNode.Text;
    }

    private static string ResolveCalleeFqn(ResolveCalleeOptions options) {
        var invocationNode = options.InvocationNode;
        var calleeName = options.CalleeName;
        var callerFqn = options.CallerFqn;
        var classNameSet = options.ClassNameSet;
        var interfaceNameSet = options.InterfaceNameSet;
        var variableTypeMap = options.VariableTypeMap;
        var symbols = options.Symbols;
        var extensionMethodMap = options.ExtensionMethodMap;

        var funcNode = invocationNode.GetChildForField(TreeSitterFieldIds.Function);

        if (funcNode?.Type == "member_access_expression") {
            var resolved = ResolveMemberAccessCallee(funcNode, calleeName, callerFqn, classNameSet, interfaceNameSet, variableTypeMap, symbols, invocationNode);
            if (resolved is not null) return resolved;
        }

        if (funcNode?.Type == "identifier") {
            var resolved = ResolveIdentifierCallee(calleeName, callerFqn, symbols);
            if (resolved is not null) return resolved;
        }

        if (extensionMethodMap.TryGetValue(calleeName, out var parentClass)) {
            var classFqn = FindSymbolFqn(parentClass, symbols);
            return $"{classFqn}.{calleeName}";
        }

        return calleeName;
    }

    /// <summary>
    /// 解析 member_access_expression 的被调用方 FQN（提取以扁平化嵌套）
    /// </summary>
    private static string? ResolveMemberAccessCallee(
        Node funcNode, string calleeName, string callerFqn,
        HashSet<string> classNameSet, HashSet<string> interfaceNameSet,
        Dictionary<string, string> variableTypeMap, SymbolIndex symbols, Node invocationNode) {
        var expressionNode = funcNode.GetChildForField(TreeSitterFieldIds.Expression);
        if (expressionNode is null) return null;
        var expressionText = expressionNode.Text;

        if (expressionText is "base" or "this") {
            return ResolveBaseOrThisCallee(expressionText, calleeName, callerFqn, symbols, invocationNode);
        }

        if (expressionNode.Type != "identifier") return null;

        if (variableTypeMap.TryGetValue(expressionText, out var typeName)) {
            var typeFqn = FindSymbolFqn(typeName, symbols);
            return $"{typeFqn}.{calleeName}";
        }

        if (classNameSet.Contains(expressionText)) {
            var classFqn = FindSymbolFqn(expressionText, symbols);
            return $"{classFqn}.{calleeName}";
        }

        if (interfaceNameSet.Contains(expressionText)) {
            var interfaceFqn = FindSymbolFqn(expressionText, symbols);
            return $"{interfaceFqn}.{calleeName}";
        }

        return null;
    }

    /// <summary>
    /// 解析 base/this 的被调用方 FQN（提取以扁平化嵌套）
    /// </summary>
    private static string? ResolveBaseOrThisCallee(string expressionText, string calleeName, string callerFqn, SymbolIndex symbols, Node invocationNode) {
        var parentClassFqn = ExtractParentClassFqn(callerFqn);
        if (parentClassFqn is null) return null;

        if (expressionText == "base") {
            var baseClassName = FindBaseClassNameFromAst(invocationNode);
            if (baseClassName is not null) {
                var baseClassFqn = FindSymbolFqn(baseClassName, symbols);
                return $"{baseClassFqn}.{calleeName}";
            }
        }

        return $"{parentClassFqn}.{calleeName}";
    }

    /// <summary>
    /// 解析 identifier 的被调用方 FQN（提取以扁平化嵌套）
    /// </summary>
    private static string? ResolveIdentifierCallee(string calleeName, string callerFqn, SymbolIndex symbols) {
        var parentClassFqn = ExtractParentClassFqn(callerFqn);
        if (parentClassFqn is not null) {
            var candidateFqn = $"{parentClassFqn}.{calleeName}";
            if (symbols.TryGetByFqn(candidateFqn, out var match)) {
                return candidateFqn;
            }
        }

        var callerAsParentFqn = $"{callerFqn}.{calleeName}";
        if (symbols.TryGetByFqn(callerAsParentFqn, out var callerMatch)) {
            return callerAsParentFqn;
        }

        var globalMatch = symbols.GetByName(calleeName).FirstOrDefault(s => s.Kind is SymbolKind.Method or SymbolKind.LocalFunction);
        if (globalMatch is not null) {
            return globalMatch.FullyQualifiedName;
        }

        return null;
    }

    internal static string? ExtractParentClassFqn(string methodFqn) {
        var lastDot = methodFqn.LastIndexOf('.');
        if (lastDot <= 0) {
            return null;
        }

        return methodFqn[..lastDot];
    }

    internal static string FindSymbolFqn(string name, SymbolIndex symbols) {
        var symbol = symbols.GetByName(name).FirstOrDefault(s => s.Kind is SymbolKind.Class or SymbolKind.Struct or SymbolKind.Interface);
        return symbol?.FullyQualifiedName ?? name;
    }

    private static string? FindBaseClassNameFromAst(Node node) {
        var current = node.Parent;
        var spin = new SpinWait();
        while (current is not null) {
            // 变异防御(#105 三阶): `current = current.Parent` 赋值被删除后指针永不前进 → testhost 挂死。
            // SpinWait.Count 为框架内部计数器, 单点变异无法破坏; AST 深度远小于 1024, 正常路径永不触发。
            if (spin.Count >= 1024) throw new InvalidOperationException(
                "FindBaseClassNameFromAst 向上遍历超过 AST 深度上限 1024, 判定指针前进被破坏(变异防御)");
            spin.SpinOnce();
            if (current.Type == "class_declaration") {
                var baseList = FindChildByType(current, "base_list");
                if (baseList is not null) {
                    foreach (var child in baseList.NamedChildren) {
                        return child.Text;
                    }
                }

                return null;
            }

            current = current.Parent;
        }

        return null;
    }

    private static Node? FindChildByType(Node node, string type) {
        foreach (var child in node.NamedChildren) {
            if (child.Type == type) {
                return child;
            }
        }

        return null;
    }

    internal static string FindCallerFqn(Node node, List<MethodLookupEntry> methodLookup) {
        var line = node.StartPosition.Row + 1;
        // 从二分命中位置向前回扫,处理区间重叠(嵌套方法)场景,语义与拆分前一致
        for (var i = FindLastIndexByStartLine(methodLookup, line); i >= 0; i--) {
            if (methodLookup[i].EndLine >= line) {
                return methodLookup[i].Fqn;
            }
        }
        return "<global>";
    }

    /// <summary>
    /// 二分查找最后一个 StartLine &lt;= line 的条目索引 — 从 FindCallerFqn 拆出的纯函数(可直测)
    /// <para>变异防御(#102 CodeIndex 超时根因二阶): 二分边界更新 `lo = mid + 1` 被变异
    /// (+变-/删更新)后 mid==lo 时死循环。SpinWait.Count 守卫是框架内部计数器,
    /// Stryker 单点变异无法破坏, 挂死变异被转换为异常 → 测试失败 → 变异体快速 Killed。</para>
    /// <para>守卫上限 64: log2(10 亿)≈30, 正常二分永不触发。</para>
    /// </summary>
    /// <returns>命中条目索引; line 小于全部 StartLine 或列表为空返回 -1</returns>
    internal static int FindLastIndexByStartLine(List<MethodLookupEntry> methodLookup, int line) {
        var lo = 0;
        var hi = methodLookup.Count;
        var spin = new SpinWait();
        while (lo < hi) {
            if (spin.Count >= 64) throw new InvalidOperationException(
                $"FindLastIndexByStartLine 二分查找超过对数迭代上限(spin={spin.Count}, count={methodLookup.Count}), 判定边界更新被破坏(变异防御)");
            spin.SpinOnce();
            var mid = (lo + hi) >>> 1;
            if (methodLookup[mid].StartLine <= line) {
                lo = mid + 1;
            } else {
                hi = mid;
            }
        }
        return lo - 1;
    }

    internal static CallKind DetermineCallKind(Node invocationNode, string calleeName, HashSet<string> classNameSet, HashSet<string> interfaceNameSet, Dictionary<string, string> variableTypeMap) {
        var funcNode = invocationNode.GetChildForField(TreeSitterFieldIds.Function);

        if (funcNode?.Type == "identifier") {
            return CallKind.Direct;
        }

        if (funcNode?.Type == "member_access_expression") {
            return DetermineMemberAccessCallKind(funcNode, classNameSet, interfaceNameSet, variableTypeMap);
        }

        return CallKind.Direct;
    }

    /// <summary>
    /// 判断 member_access_expression 的调用类型（提取以扁平化嵌套）
    /// </summary>
    private static CallKind DetermineMemberAccessCallKind(Node funcNode, HashSet<string> classNameSet, HashSet<string> interfaceNameSet, Dictionary<string, string> variableTypeMap) {
        var expressionNode = funcNode.GetChildForField(TreeSitterFieldIds.Expression);
        if (expressionNode is null) return CallKind.Direct;
        var expressionText = expressionNode.Text;

        if (expressionText is "base" or "this") {
            return CallKind.Virtual;
        }

        if (expressionNode.Type == "identifier") {
            if (interfaceNameSet.Contains(expressionText)) return CallKind.Virtual;
            if (variableTypeMap.ContainsKey(expressionText)) return CallKind.Virtual;
            if ((expressionText.Length > 0 && char.IsUpper(expressionText[0])) || classNameSet.Contains(expressionText)) return CallKind.Static;
        }

        if (expressionNode.Type is "member_access_expression" or "invocation_expression" or "object_creation_expression") {
            return CallKind.Static;
        }

        return CallKind.Direct;
    }
}