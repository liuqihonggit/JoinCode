namespace JoinCode.CodeIndex.Ast;

/// <summary>
/// C# 依赖关系提取器 — 基于 Tree-sitter AST 提取类型声明、基类、泛型参数、特性、using 等依赖边
/// </summary>
public sealed class CSharpDependencyExtractor {
    private static readonly FrozenSet<string> BclTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "var", "void", "object", "string", "int", "bool", "long", "double",
        "float", "byte", "char", "decimal", "short", "uint", "ulong", "ushort", "sbyte",
        "nint", "nuint",
        "Action", "Func", "Predicate", "Tuple", "ValueTuple",
        "List", "Dictionary", "HashSet", "Queue", "Stack", "LinkedList", "SortedDictionary", "SortedList", "SortedSet",
        "IEnumerable", "IEnumerator", "ICollection", "IList", "IDictionary", "IReadOnlyList", "IReadOnlyCollection", "IReadOnlyDictionary", "ISet",
        "Task", "TaskCompletionSource", "CancellationToken", "ValueTask",
        "Exception", "ArgumentException", "ArgumentNullException", "InvalidOperationException", "NotSupportedException", "NotImplementedException", "NullReferenceException", "IndexOutOfRangeException", "OverflowException", "TimeoutException", "OperationCanceledException", "AggregateException",
        "Attribute", "ObsoleteAttribute", "SerializableAttribute", "NonSerializedAttribute", "AttributeUsageAttribute", "ConditionalAttribute",
        "EventArgs", "EventHandler", "PropertyChangedEventHandler",
        "Stream", "FileStream", "MemoryStream", "BufferedStream", "StreamReader", "StreamWriter", "BinaryReader", "BinaryWriter", "TextReader", "TextWriter",
        "FileInfo", "DirectoryInfo", "Path", "File", "Directory",
        "StringBuilder", "StringReader", "StringWriter", "StringComparison", "StringSplitOptions",
        "Convert", "Math", "DateTime", "DateTimeOffset", "TimeSpan", "DateOnly", "TimeOnly",
        "Guid", "Uri", "Version", "Environment", "Console",
        "Array", "ReadOnlySpan", "Span", "ReadOnlyMemory", "Memory",
        "Nullable", "Lazy", "WeakReference",
        "Type", "Assembly", "MethodInfo", "PropertyInfo", "FieldInfo", "ConstructorInfo", "ParameterInfo",
        "CancellationTokenSource", "IProgress", "Progress",
        "ConcurrentDictionary", "ConcurrentQueue", "ConcurrentStack", "ConcurrentBag", "BlockingCollection",
        "ImmutableArray", "ImmutableList", "ImmutableDictionary", "ImmutableHashSet",
        "JsonSerializer", "JsonDocument", "JsonElement", "JsonObject", "JsonArray", "JsonValue",
        "HttpClient", "HttpRequestMessage", "HttpResponseMessage",
        "Regex", "Match", "Group", "Capture",
        "BitConverter", "Buffer", "Marshal",
        "INotifyPropertyChanged", "INotifyCollectionChanged", "IComparable", "IEquatable", "IFormattable", "ICloneable", "IDisposable", "IAsyncDisposable", "IConvertible",
        "KeyNotFoundException", "FileNotFoundException", "DirectoryNotFoundException", "DriveNotFoundException", "EndOfStreamException", "PathTooLongException",
        "InvalidOperationException", "ObjectDisposedException",
        "CultureInfo", "NumberFormatInfo", "DateTimeFormatInfo",
        "Stopwatch", "Timer", "TimerCallback",
        "Interlocked", "Volatile", "Monitor", "SemaphoreSlim", "ManualResetEventSlim", "AutoResetEvent", "ManualResetEvent",
        "TaskFactory", "TaskScheduler",
        "IAsyncEnumerable", "IAsyncEnumerator",
        "ObservableCollection", "ReadOnlyObservableCollection", "ReadOnlyCollection", "ReadOnlyDictionary",
        "BindingList",
        "SortedSet",
        "ConcurrentBag", "Partitioner", "OrderablePartitioner",
        "Channel", "ChannelReader", "ChannelWriter",
        "ArrayPool", "MemoryPool",
        "SequenceReader", "SequencePosition", "ReadOnlySequence",
        "DbContext", "DbSet", "DbConnection", "DbCommand", "DbDataReader",
        "IServiceProvider", "IServiceCollection", "IServiceScope",
        "ILogger", "ILoggerFactory", "ILoggerProvider", "LogLevel",
        "IConfiguration", "IConfigurationSection", "IOptions", "IOptionsMonitor", "IOptionsSnapshot",
        "IHostBuilder", "IHost", "IHostedService", "IApplicationBuilder", "IWebHostEnvironment"
    }.ToFrozenSet();

    internal static readonly FrozenSet<string> TypeDeclNodeTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "class_declaration", "struct_declaration", "interface_declaration",
        "enum_declaration", "record_declaration", "record_struct_declaration"
    }.ToFrozenSet();

    private static readonly FrozenSet<string> SkipParentTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "class_declaration", "struct_declaration", "interface_declaration",
        "enum_declaration", "record_declaration", "namespace_declaration",
        "using_directive", "base_list"
    }.ToFrozenSet();

    /// <summary>
    /// 从源代码提取依赖关系 — 解析源码为 AST 后委托至 ExtractDependenciesFromTree
    /// </summary>
    /// <param name="sourceCode">C# 源代码文本</param>
    /// <param name="filePath">文件路径</param>
    /// <param name="symbols">已知符号列表</param>
    /// <returns>依赖边列表</returns>
    public IReadOnlyList<DependencyEdge> ExtractDependencies(string sourceCode, string filePath, IReadOnlyList<SymbolInfo> symbols) {
        ArgumentNullException.ThrowIfNull(sourceCode);
        ArgumentNullException.ThrowIfNull(filePath);
        ArgumentNullException.ThrowIfNull(symbols);

        using var parser = TreeSitterParserPool.CreateDisposable();
        using var tree = parser.Parse(sourceCode);
        TreeSitterFieldIds.Initialize(tree.Language);

        return ExtractDependenciesFromTree(tree.RootNode, filePath, symbols);
    }

    /// <summary>
    /// 从 AST 根节点提取依赖关系 — 遍历类型声明、using 指令收集依赖边
    /// </summary>
    /// <param name="rootNode">AST 根节点</param>
    /// <param name="filePath">文件路径</param>
    /// <param name="symbols">已知符号列表</param>
    /// <returns>依赖边列表</returns>
    public IReadOnlyList<DependencyEdge> ExtractDependenciesFromTree(Node rootNode, string filePath, IReadOnlyList<SymbolInfo> symbols) {
        var deps = new List<DependencyEdge>();
        var interfaceNames = CollectInterfaceNames(rootNode);
        var (typeFqnMap, fileFqn) = BuildFileSymbolIndex(filePath, symbols);
        var typeUsageMap = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        CollectDependencies(rootNode, fileFqn, filePath, deps, interfaceNames, typeFqnMap, null, typeUsageMap);

        foreach (var (sourceFqn, usedTypes) in typeUsageMap) {
            BuildTypeUsageEdges(sourceFqn, filePath, usedTypes, deps, typeFqnMap);
        }

        return deps;
    }

    /// <summary>提取依赖关系 — 接受预计算的 interfaceNames，跳过 CollectInterfaceNames 遍历（供联合遍历使用）</summary>
    public IReadOnlyList<DependencyEdge> ExtractDependenciesFromTreePrepared(
        Node rootNode, string filePath, IReadOnlyList<SymbolInfo> symbols,
        HashSet<string> interfaceNames) {
        var deps = new List<DependencyEdge>();
        var (typeFqnMap, fileFqn) = BuildFileSymbolIndex(filePath, symbols);
        var typeUsageMap = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        CollectDependencies(rootNode, fileFqn, filePath, deps, interfaceNames, typeFqnMap, null, typeUsageMap);

        foreach (var (sourceFqn, usedTypes) in typeUsageMap) {
            BuildTypeUsageEdges(sourceFqn, filePath, usedTypes, deps, typeFqnMap);
        }

        return deps;
    }

    internal static Dictionary<string, string> BuildTypeFqnMap(IReadOnlyList<SymbolInfo> symbols) {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var symbol in symbols) {
            if (symbol.Kind is SymbolKind.Class or SymbolKind.Struct or SymbolKind.Interface or SymbolKind.Enum or SymbolKind.Delegate or SymbolKind.Record or SymbolKind.RecordStruct) {
                if (!map.ContainsKey(symbol.Name)) {
                    map[symbol.Name] = symbol.FullyQualifiedName;
                }
            }
        }
        return map;
    }

    internal static string BuildFileFqn(string filePath, IReadOnlyList<SymbolInfo> symbols) {
        var ns = symbols.FirstOrDefault(s => s.Kind == SymbolKind.Namespace);
        return ns is not null ? $"<{ns.Name}>.{Path.GetFileName(filePath)}" : $"<global>.{Path.GetFileName(filePath)}";
    }

    /// <summary>单次遍历 symbols 同时产出类型 FQN 映射与文件 FQN（避免为找首个命名空间再扫一遍）。</summary>
    internal static (Dictionary<string, string> TypeFqnMap, string FileFqn) BuildFileSymbolIndex(
        string sourceFile, IReadOnlyList<SymbolInfo> symbols) {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        SymbolInfo? namespaceSymbol = null;
        foreach (var symbol in symbols) {
            if (namespaceSymbol is null && symbol.Kind == SymbolKind.Namespace) namespaceSymbol = symbol;
            if (symbol.Kind is SymbolKind.Class or SymbolKind.Struct or SymbolKind.Interface or SymbolKind.Enum or SymbolKind.Delegate or SymbolKind.Record or SymbolKind.RecordStruct) {
                if (!map.ContainsKey(symbol.Name)) map[symbol.Name] = symbol.FullyQualifiedName;
            }
        }
        var fileName = Path.GetFileName(sourceFile);
        var fileFqn = namespaceSymbol is not null ? $"<{namespaceSymbol.Name}>.{fileName}" : $"<global>.{fileName}";
        return (map, fileFqn);
    }

    private static HashSet<string> CollectInterfaceNames(Node node) {
        var names = new HashSet<string>(StringComparer.Ordinal);
        CollectInterfaceNamesRecursive(node, names);
        return names;
    }

    internal static void CollectInterfaceNamesRecursive(Node node, HashSet<string> names) {
        var pending = new Stack<Node>();
        pending.Push(node);
        while (pending.Count > 0) {
            var current = pending.Pop();
            ProcessInterfaceNameNode(current, current.Type, names);

            var children = current.NamedChildren;
            for (var i = children.Count - 1; i >= 0; i--) {
                pending.Push(children[i]);
            }
        }
    }

    /// <summary>处理单个节点的接口名收集（不递归），供联合遍历调用</summary>
    internal static void ProcessInterfaceNameNode(Node node, string nodeType, HashSet<string> names) {
        if (nodeType == "interface_declaration") {
            var nameNode = node.GetChildForField(TreeSitterFieldIds.Name);
            if (nameNode is not null) {
                names.Add(nameNode.Text);
            }
        }
    }

    internal static void CollectDependencies(Node node, string fileFqn, string filePath, List<DependencyEdge> deps, HashSet<string> interfaceNames, Dictionary<string, string> typeFqnMap, string? currentTypeFqn, Dictionary<string, HashSet<string>> typeUsageMap) {
        var pending = new Stack<(Node Node, string? TypeFqn)>();
        pending.Push((node, currentTypeFqn));
        while (pending.Count > 0) {
            var (current, currentType) = pending.Pop();
            if (current.IsError) continue;

            var nodeType = current.Type;
            ProcessDepNode(current, nodeType, fileFqn, filePath, deps, interfaceNames, typeFqnMap);
            CollectTypeReferenceIfNeeded(currentType, nodeType, current, typeUsageMap);

            var newTypeFqn = TypeDeclNodeTypes.Contains(nodeType)
                ? TryGetTypeDeclSourceFqn(current, typeFqnMap)
                : currentType;

            var children = current.NamedChildren;
            for (var i = children.Count - 1; i >= 0; i--) {
                pending.Push((children[i], newTypeFqn));
            }
        }
    }

    /// <summary>在类型声明内部时,收集类型引用(field/param/return type)到 typeUsageMap,遍历后由 BuildTypeUsageEdges 创建 Uses 边</summary>
    private static void CollectTypeReferenceIfNeeded(string? currentTypeFqn, string nodeType, Node node, Dictionary<string, HashSet<string>> typeUsageMap) {
        if (currentTypeFqn is null) return;
        if (!typeUsageMap.TryGetValue(currentTypeFqn, out var usedTypes)) {
            usedTypes = new HashSet<string>(StringComparer.Ordinal);
            typeUsageMap[currentTypeFqn] = usedTypes;
        }
        ProcessTypeReferenceNode(node, nodeType, usedTypes);
    }

    /// <summary>处理单个节点的依赖提取（不递归），供联合遍历调用</summary>
    internal static void ProcessDepNode(Node node, string nodeType, string fileFqn, string filePath, List<DependencyEdge> deps, HashSet<string> interfaceNames, Dictionary<string, string> typeFqnMap) {
        if (node.IsError) return;

        switch (nodeType) {
            case "class_declaration":
            case "struct_declaration":
            case "record_declaration":
            case "record_struct_declaration":
            case "interface_declaration":
            ExtractTypeDeclarationDependencies(node, filePath, deps, interfaceNames, typeFqnMap);
            break;
            case "using_directive":
            ExtractUsingDependency(node, fileFqn, filePath, deps);
            break;
        }
    }

    private static void ExtractTypeDeclarationDependencies(Node typeDeclNode, string filePath, List<DependencyEdge> deps, HashSet<string> interfaceNames, Dictionary<string, string> typeFqnMap) {
        var nameNode = typeDeclNode.GetChildForField(TreeSitterFieldIds.Name);
        if (nameNode is null) {
            return;
        }

        var sourceName = nameNode.Text;
        var sourceFqn = typeFqnMap.TryGetValue(sourceName, out var fqn) ? fqn : sourceName;

        var baseList = FindChildByType(typeDeclNode, "base_list");
        if (baseList is not null) {
            foreach (var child in baseList.NamedChildren) {
                ExtractBaseListEntry(child, sourceFqn, filePath, deps, interfaceNames, typeFqnMap);
            }
        }

        ExtractGenericConstraintDependencies(typeDeclNode, sourceFqn, filePath, deps, typeFqnMap);
        ExtractAttributeDependencies(typeDeclNode, sourceFqn, filePath, deps, typeFqnMap);
        ExtractContainsDependencies(typeDeclNode, sourceFqn, filePath, deps, typeFqnMap);
    }

    /// <summary>计算类型声明的 source FQN（供外层遍历跟踪类型上下文）</summary>
    internal static string? TryGetTypeDeclSourceFqn(Node typeDeclNode, Dictionary<string, string> typeFqnMap) {
        var nameNode = typeDeclNode.GetChildForField(TreeSitterFieldIds.Name);
        if (nameNode is null) return null;
        var sourceName = nameNode.Text;
        return typeFqnMap.TryGetValue(sourceName, out var fqn) ? fqn : sourceName;
    }

    /// <summary>处理单个节点的类型引用收集（不递归），供外层联合遍历调用</summary>
    internal static void ProcessTypeReferenceNode(Node node, string nodeType, HashSet<string> usedTypes) {
        switch (nodeType) {
            case "type_identifier":
            AddIfUserDefinedType(node, node.Text, usedTypes);
            break;
            case "generic_name":
            ExtractGenericNameTypeReferences(node, usedTypes);
            break;
            case "variable_declaration":
            ExtractTypeFromVariableDeclaration(node, usedTypes);
            break;
            case "parameter":
            ExtractTypeFromParameter(node, usedTypes);
            break;
            case "method_declaration":
            ExtractTypeFromMethodReturn(node, usedTypes);
            break;
            case "property_declaration":
            ExtractTypeFromProperty(node, usedTypes);
            break;
        }
    }

    /// <summary>从累积的 usedTypes 集合创建 DependencyEdge（遍历后调用）</summary>
    internal static void BuildTypeUsageEdges(string sourceFqn, string filePath, HashSet<string> usedTypes, List<DependencyEdge> deps, Dictionary<string, string> typeFqnMap) {
        foreach (var usedType in usedTypes) {
            var targetFqn = typeFqnMap.TryGetValue(usedType, out var fqnVal) ? fqnVal : usedType;
            deps.Add(new DependencyEdge {
                SourceSymbol = sourceFqn,
                TargetSymbol = targetFqn,
                DependencyKind = DependencyKind.Uses,
                SourceFilePath = filePath
            });
        }
    }

    private static void ExtractBaseListEntry(Node baseEntry, string sourceFqn, string filePath, List<DependencyEdge> deps, HashSet<string> interfaceNames, Dictionary<string, string> typeFqnMap) {
        if (baseEntry.Type == "generic_name") {
            var genericName = GetGenericNameIdentifier(baseEntry);
            if (genericName is not null) {
                var targetFqn = typeFqnMap.TryGetValue(genericName, out var fqnVal) ? fqnVal : genericName;
                var kind = interfaceNames.Contains(genericName) ? DependencyKind.Implements : DependencyKind.Inherits;
                deps.Add(new DependencyEdge {
                    SourceSymbol = sourceFqn,
                    TargetSymbol = targetFqn,
                    DependencyKind = kind,
                    SourceFilePath = filePath
                });
            }

            ExtractGenericTypeArguments(baseEntry, sourceFqn, filePath, deps, typeFqnMap);
        } else {
            var targetName = baseEntry.Text;
            var targetFqn = typeFqnMap.TryGetValue(targetName, out var targetFqnVal) ? targetFqnVal : targetName;
            var kind = interfaceNames.Contains(targetName) ? DependencyKind.Implements : DependencyKind.Inherits;
            deps.Add(new DependencyEdge {
                SourceSymbol = sourceFqn,
                TargetSymbol = targetFqn,
                DependencyKind = kind,
                SourceFilePath = filePath
            });
        }
    }

    private static void ExtractGenericTypeArguments(Node genericNameNode, string sourceFqn, string filePath, List<DependencyEdge> deps, Dictionary<string, string> typeFqnMap) {
        var pending = new Stack<(Node Node, bool IsGenericArg)>();
        pending.Push((genericNameNode, false));
        while (pending.Count > 0) {
            var (current, isGenericArg) = pending.Pop();
            if (current.Type != "generic_name") {
                AddTypeDependency(current.Text, sourceFqn, filePath, deps, typeFqnMap);
                continue;
            }
            if (isGenericArg) {
                var innerName = GetGenericNameIdentifier(current);
                if (innerName is not null) {
                    AddTypeDependency(innerName, sourceFqn, filePath, deps, typeFqnMap);
                }
            }
            var typeArgList = FindChildByType(current, "type_argument_list");
            if (typeArgList is null) continue;
            var args = typeArgList.NamedChildren;
            for (var i = args.Count - 1; i >= 0; i--) {
                var arg = args[i];
                if (arg.Type is "identifier" or "type_identifier") {
                    pending.Push((arg, false));
                } else if (arg.Type == "generic_name") {
                    pending.Push((arg, true));
                }
            }
        }
    }

    private static void ExtractGenericConstraintDependencies(Node typeDeclNode, string sourceFqn, string filePath, List<DependencyEdge> deps, Dictionary<string, string> typeFqnMap) {
        foreach (var child in typeDeclNode.Children) {
            if (child.Type != "type_parameter_constraints_clause") continue;
            foreach (var constraint in child.NamedChildren) {
                if (constraint.Type != "type_parameter_constraint") continue;
                ExtractConstraintTypeDependencies(constraint, sourceFqn, filePath, deps, typeFqnMap);
            }
        }
    }

    /// <summary>
    /// 提取约束类型依赖（提取以扁平化嵌套）
    /// </summary>
    private static void ExtractConstraintTypeDependencies(Node constraint, string sourceFqn, string filePath, List<DependencyEdge> deps, Dictionary<string, string> typeFqnMap) {
        foreach (var typeNode in constraint.NamedChildren) {
            if (typeNode.Type == "identifier" || typeNode.Type == "type_identifier") {
                AddTypeDependency(typeNode.Text, sourceFqn, filePath, deps, typeFqnMap);
                continue;
            }
            if (typeNode.Type != "generic_name") continue;
            var genericName = GetGenericNameIdentifier(typeNode);
            if (genericName is not null) {
                AddTypeDependency(genericName, sourceFqn, filePath, deps, typeFqnMap);
            }
            ExtractGenericTypeArguments(typeNode, sourceFqn, filePath, deps, typeFqnMap);
        }
    }

    private static void ExtractAttributeDependencies(Node typeDeclNode, string sourceFqn, string filePath, List<DependencyEdge> deps, Dictionary<string, string> typeFqnMap) {
        CollectAttributeDependencies(typeDeclNode, sourceFqn, filePath, deps, typeFqnMap);
    }

    private static void CollectAttributeDependencies(Node node, string sourceFqn, string filePath, List<DependencyEdge> deps, Dictionary<string, string> typeFqnMap) {
        var pending = new Stack<Node>();
        pending.Push(node);
        while (pending.Count > 0) {
            var current = pending.Pop();
            if (current.Type == "attribute_list") {
                foreach (var attr in current.NamedChildren) {
                    if (attr.Type != "attribute") continue;
                    ExtractAttributeDependency(attr, sourceFqn, filePath, deps, typeFqnMap);
                }
                continue;
            }
            var children = current.Children;
            for (var i = children.Count - 1; i >= 0; i--) {
                var child = children[i];
                if (child.Type == "attribute_list" || !TypeDeclNodeTypes.Contains(child.Type)) {
                    pending.Push(child);
                }
            }
        }
    }

    /// <summary>
    /// 提取单个特性的类型依赖（提取以扁平化嵌套）
    /// </summary>
    private static void ExtractAttributeDependency(Node attr, string sourceFqn, string filePath, List<DependencyEdge> deps, Dictionary<string, string> typeFqnMap) {
        var attrNameNode = attr.NamedChildren.FirstOrDefault();
        if (attrNameNode is null) return;
        var attrName = attrNameNode.Text;
        if (attrName.EndsWith("Attribute", StringComparison.Ordinal)) {
            attrName = attrName[..^"Attribute".Length];
        }
        AddTypeDependency(attrName, sourceFqn, filePath, deps, typeFqnMap);
    }

    private static void ExtractContainsDependencies(Node typeDeclNode, string sourceFqn, string filePath, List<DependencyEdge> deps, Dictionary<string, string> typeFqnMap) {
        var declList = FindChildByType(typeDeclNode, "declaration_list");
        if (declList is null) {
            return;
        }

        foreach (var child in declList.NamedChildren) {
            if (TypeDeclNodeTypes.Contains(child.Type)) {
                var childNameNode = child.GetChildForField(TreeSitterFieldIds.Name);
                if (childNameNode is not null) {
                    var childName = childNameNode.Text;
                    var childFqn = typeFqnMap.TryGetValue(childName, out var fqnVal) ? fqnVal : $"{sourceFqn}.{childName}";
                    deps.Add(new DependencyEdge {
                        SourceSymbol = sourceFqn,
                        TargetSymbol = childFqn,
                        DependencyKind = DependencyKind.Contains,
                        SourceFilePath = filePath
                    });
                }
            }
        }
    }

    internal static void ExtractGenericNameTypeReferences(Node genericNameNode, HashSet<string> usedTypes) {
        var pending = new Stack<Node>();
        pending.Push(genericNameNode);
        while (pending.Count > 0) {
            var current = pending.Pop();
            if (current.Type != "generic_name") {
                AddIfUserDefinedType(current, current.Text, usedTypes);
                continue;
            }
            var nameIdentifier = GetGenericNameIdentifier(current);
            if (nameIdentifier is not null) {
                AddIfUserDefinedType(current, nameIdentifier, usedTypes);
            }

            var typeArgList = FindChildByType(current, "type_argument_list");
            if (typeArgList is null) continue;
            var args = typeArgList.NamedChildren;
            for (var i = args.Count - 1; i >= 0; i--) {
                if (args[i].Type is "identifier" or "type_identifier" or "generic_name") {
                    pending.Push(args[i]);
                }
            }
        }
    }

    internal static void ExtractTypeFromVariableDeclaration(Node varDecl, HashSet<string> usedTypes) {
        var typeNode = varDecl.GetChildForField(TreeSitterFieldIds.Type);
        if (typeNode is not null) {
            AddTypeFromNode(typeNode, usedTypes);
        }
    }

    internal static void ExtractTypeFromParameter(Node param, HashSet<string> usedTypes) {
        var typeNode = param.GetChildForField(TreeSitterFieldIds.Type);
        if (typeNode is not null) {
            AddTypeFromNode(typeNode, usedTypes);
        }
    }

    internal static void ExtractTypeFromMethodReturn(Node methodDecl, HashSet<string> usedTypes) {
        var returnTypeNode = methodDecl.GetChildForField(TreeSitterFieldIds.Returns);
        if (returnTypeNode is not null) {
            AddTypeFromNode(returnTypeNode, usedTypes);
        }
    }

    internal static void ExtractTypeFromProperty(Node propDecl, HashSet<string> usedTypes) {
        var typeNode = propDecl.GetChildForField(TreeSitterFieldIds.Type);
        if (typeNode is not null) {
            AddTypeFromNode(typeNode, usedTypes);
        }
    }

    internal static void AddTypeFromNode(Node typeNode, HashSet<string> usedTypes) {
        if (typeNode.Type == "generic_name") {
            ExtractGenericNameTypeReferences(typeNode, usedTypes);
        } else {
            AddIfUserDefinedType(typeNode, typeNode.Text, usedTypes);
        }
    }

    internal static void AddIfUserDefinedType(Node typeNode, string typeName, HashSet<string> usedTypes) {
        if (typeName.Length == 0 || BclTypes.Contains(typeName)) {
            return;
        }

        if (typeNode.Parent is not null && SkipParentTypes.Contains(typeNode.Parent.Type)) {
            return;
        }

        usedTypes.Add(typeName);
    }

    private static void AddTypeDependency(string typeName, string sourceFqn, string filePath, List<DependencyEdge> deps, Dictionary<string, string> typeFqnMap) {
        if (string.IsNullOrEmpty(typeName) || BclTypes.Contains(typeName)) {
            return;
        }

        var targetFqn = typeFqnMap.TryGetValue(typeName, out var fqnVal) ? fqnVal : typeName;
        deps.Add(new DependencyEdge {
            SourceSymbol = sourceFqn,
            TargetSymbol = targetFqn,
            DependencyKind = DependencyKind.Uses,
            SourceFilePath = filePath
        });
    }

    private static string? GetGenericNameIdentifier(Node genericNameNode) {
        foreach (var child in genericNameNode.NamedChildren) {
            if (child.Type == "identifier") {
                return child.Text;
            }
        }
        return null;
    }

    private static void ExtractUsingDependency(Node usingNode, string fileFqn, string filePath, List<DependencyEdge> deps) {
        var nameChild = usingNode.NamedChildren.FirstOrDefault();
        if (nameChild is null) {
            return;
        }

        deps.Add(new DependencyEdge {
            SourceSymbol = fileFqn,
            TargetSymbol = nameChild.Text,
            DependencyKind = DependencyKind.Imports,
            SourceFilePath = filePath
        });
    }

    private static Node? FindChildByType(Node node, string type) {
        foreach (var child in node.Children) {
            if (child.Type == type) {
                return child;
            }
        }
        return null;
    }
}