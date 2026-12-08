namespace McpToolDispatch.Generator;

public sealed partial class McpToolDispatchGenerator {
    private sealed class HandlerInfo {
        public string FullyQualifiedName { get; }
        public string TypeName { get; }
        /// <summary>handler 所在程序集名 — 惰性激活时拼 <c>Type.GetType("Ns.Type, Asm")</c>。</summary>
        public string AssemblyName { get; }
        public string DisplayName { get; }
        public bool Optional { get; }
        /// <summary>是否必须保留在 DI 容器中（被别处直接 GetService 注入）。</summary>
        public bool DiVisible { get; }
        public string Kind { get; }
        public string? GroupName { get; }
        public string TimeoutPolicy { get; }
        public List<ToolMethodInfo> Tools { get; }
        /// <summary>绑定索引 — 与 <c>BuildHandler{index}</c> 对应。</summary>
        public int BindingIndex { get; set; }

        public HandlerInfo(string fullyQualifiedName, string typeName, string assemblyName, string displayName, bool optional, bool diVisible, string kind, string? groupName, string timeoutPolicy, List<ToolMethodInfo> tools) {
            FullyQualifiedName = fullyQualifiedName;
            TypeName = typeName;
            AssemblyName = assemblyName;
            DisplayName = displayName;
            Optional = optional;
            DiVisible = diVisible;
            Kind = kind;
            GroupName = groupName;
            TimeoutPolicy = timeoutPolicy;
            Tools = tools;
        }

        /// <summary>去掉 global:: 前缀后的类型全名 — Type.GetType 需要该形式。</summary>
        public string MetadataName => FullyQualifiedName.StartsWith("global::", StringComparison.Ordinal)
            ? FullyQualifiedName.Substring("global::".Length)
            : FullyQualifiedName;

        /// <summary>程序集限定类型名 — 用于 ToolActivator.Activate。</summary>
        public string AssemblyQualifiedName => MetadataName + ", " + AssemblyName;
    }

    private sealed class ToolMethodInfo {
        public string Name { get; }
        public string Description { get; }
        public string? Category { get; }
        public string MethodName { get; }
        public List<ParamInfo> Parameters { get; }
        public string ReturnTypeName { get; }
        /// <summary>
        /// [McpToolOptions] 参数名 → 完全限定类型名的映射
        /// </summary>
        public Dictionary<string, string> OptionsTypeNames { get; }
        /// <summary>
        /// 方法签名是否包含 ToolProgressCallback? 参数 — 对齐 TS onProgress
        /// </summary>
        public bool HasProgressCallback { get; }
        /// <summary>
        /// 工具是否并发安全 — 对齐 TS isConcurrencySafe()
        /// </summary>
        public bool ConcurrencySafe { get; }
        /// <summary>
        /// 工具类型 — 方法级覆盖类级 Kind，null 时继承类级
        /// </summary>
        public string? Kind { get; }
        /// <summary>
        /// 二级分组名 — 方法级覆盖类级 GroupName，null 时继承类级
        /// </summary>
        public string? GroupName { get; }

        public ToolMethodInfo(string name, string description, string? category, string methodName, List<ParamInfo> parameters, string returnTypeName, Dictionary<string, string> optionsTypeNames, bool hasProgressCallback, bool concurrencySafe, string? kind, string? groupName) {
            Name = name;
            Description = description;
            Category = category;
            MethodName = methodName;
            Parameters = parameters;
            ReturnTypeName = returnTypeName;
            OptionsTypeNames = optionsTypeNames;
            HasProgressCallback = hasProgressCallback;
            ConcurrencySafe = concurrencySafe;
            Kind = kind;
            GroupName = groupName;
        }
    }

    private sealed class ParamInfo {
        public string Name { get; }
        public string TypeName { get; }
        public string JsonType { get; }
        public string Description { get; }
        public bool Required { get; }
        public bool IsNullable { get; }
        public bool HasDefaultValue { get; }
        public string? DefaultValue { get; }
        public string[]? EnumValues { get; }
        /// <summary>显式参数别名（TASK071 — [McpToolParameter(Aliases=...)]：如 Grep 短旗标 "-B"）。</summary>
        public string[]? Aliases { get; }
        /// <summary>
        /// 如果该参数从 [McpToolOptions] 参数的属性展开而来，记录原始方法参数名；否则为 null
        /// </summary>
        public string? OptionsParamName { get; }

        public ParamInfo(string name, string typeName, string jsonType, string description, bool required, bool isNullable, bool hasDefaultValue, string? defaultValue, string[]? enumValues, string? optionsParamName = null, string[]? aliases = null) {
            Name = name;
            TypeName = typeName;
            JsonType = jsonType;
            Description = description;
            Required = required;
            Aliases = aliases;
            IsNullable = isNullable;
            HasDefaultValue = hasDefaultValue;
            DefaultValue = defaultValue;
            EnumValues = enumValues;
            OptionsParamName = optionsParamName;
        }
    }

    private static string? TryResolveEnumValue(Compilation compilation, int enumValue) {
        var enumType = compilation.GetTypeByMetadataName("JoinCode.Abstractions.Utils.ToolCategory");
        if (enumType is null || enumType.TypeKind != TypeKind.Enum)
            return null;

        foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>()) {
            if (member.HasConstantValue && member.ConstantValue is int intValue && intValue == enumValue) {
                var enumValueAttr = member.GetAttributes()
                    .FirstOrDefault(a => a.AttributeClass?.Name == "EnumValueAttribute");
                if (enumValueAttr is not null) {
                    return enumValueAttr.ConstructorArguments.FirstOrDefault().Value as string;
                }
                return member.Name;
            }
        }
        return null;
    }

    private static string? TryResolveToolKindValue(Compilation compilation, int enumValue) {
        var enumType = compilation.GetTypeByMetadataName("JoinCode.Abstractions.Utils.ToolKind");
        if (enumType is null || enumType.TypeKind != TypeKind.Enum)
            return null;

        foreach (var member in enumType.GetMembers().OfType<IFieldSymbol>()) {
            if (member.HasConstantValue && member.ConstantValue is int intValue && intValue == enumValue) {
                var enumValueAttr = member.GetAttributes()
                    .FirstOrDefault(a => a.AttributeClass?.Name == "EnumValueAttribute");
                if (enumValueAttr is not null) {
                    return enumValueAttr.ConstructorArguments.FirstOrDefault().Value as string;
                }
                return member.Name;
            }
        }
        return null;
    }
}
