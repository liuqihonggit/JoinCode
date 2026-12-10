namespace McpToolDispatch.Generator;

public sealed partial class McpToolDispatchGenerator {
    private static bool IsCancellationToken(string typeName)
        => typeName == "System.Threading.CancellationToken"
        || typeName == "global::System.Threading.CancellationToken";

    /// <summary>
    /// 从 [McpToolParameter] 特性实例中检测 WellKnownParam 枚举值，
    /// 查找对应的 [ParamMeta] 描述/必填/默认值。
    /// </summary>
    private static (string Description, bool Required, string? DefaultValue)? TryGetWellKnownParamMeta(
        INamedTypeSymbol? wellKnownParamEnum,
        INamedTypeSymbol? paramMetaAttr,
        AttributeData paramAttrInstance) {
        if (wellKnownParamEnum is null || paramMetaAttr is null)
            return null;

        int? enumValue = null;

        if (paramAttrInstance.ConstructorArguments.Length > 0) {
            var arg = paramAttrInstance.ConstructorArguments[0];
            if (arg.Type is not null && SymbolEqualityComparer.Default.Equals(arg.Type, wellKnownParamEnum) && arg.Value is int ev)
                enumValue = ev;
        }

        if (enumValue is null) {
            foreach (var named in paramAttrInstance.NamedArguments) {
                if (named.Key == "WellKnown" && named.Value.Type is not null && SymbolEqualityComparer.Default.Equals(named.Value.Type, wellKnownParamEnum) && named.Value.Value is int ev2) {
                    enumValue = ev2;
                    break;
                }
            }
        }

        if (enumValue is not int targetValue)
            return null;

        foreach (var member in wellKnownParamEnum.GetMembers()) {
            if (member is not IFieldSymbol field || !field.HasConstantValue)
                continue;
            if ((int)field.ConstantValue != targetValue)
                continue;

            var metaAttr = field.GetAttributes()
                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, paramMetaAttr));
            if (metaAttr is null || metaAttr.ConstructorArguments.Length == 0)
                return null;

            var desc = metaAttr.ConstructorArguments[0].Value as string;
            if (desc is null)
                return null;

            var required = true;
            string? defaultValue = null;
            foreach (var named in metaAttr.NamedArguments) {
                if (named.Key == "Required" && named.Value.Value is bool r)
                    required = r;
                else if (named.Key == "DefaultValue" && named.Value.Value is string dv)
                    defaultValue = dv;
            }
            return (desc, required, defaultValue);
        }
        return null;
    }

    /// <summary>
    /// 检测工具处理组的超时策略 — 遍历基类链查找 OneShotCommandGroup / LongRunningGroup
    /// 用 SymbolEqualityComparer 做类型符号比较，避免字符串名称误匹配
    /// 返回值须与 ToolTimeoutPolicy 静态字段名一致（生成代码中引用 ToolTimeoutPolicy.XXX）
    /// </summary>
    private static string DetectTimeoutPolicy(INamedTypeSymbol typeSymbol, Compilation compilation) {
        var oneShotSymbol = compilation.GetTypeByMetadataName("JoinCode.Abstractions.Tools.OneShotCommandGroup");
        var longRunningSymbol = compilation.GetTypeByMetadataName("JoinCode.Abstractions.Tools.LongRunningGroup");

        var baseType = typeSymbol.BaseType;
        while (baseType is not null) {
            if (SymbolEqualityComparer.Default.Equals(baseType, oneShotSymbol))
                return "AbsoluteThreeMinutes";
            if (SymbolEqualityComparer.Default.Equals(baseType, longRunningSymbol))
                return "None";
            baseType = baseType.BaseType;
        }
        return "None";
    }

    /// <summary>
    /// 检测是否为 ToolProgressCallback? 类型 — 对齐 TS onProgress 参数
    /// </summary>
    private static bool IsToolProgressCallback(string typeName)
        => typeName == "JoinCode.Abstractions.Tools.ToolProgressCallback"
        || typeName == "global::JoinCode.Abstractions.Tools.ToolProgressCallback"
        || typeName == "JoinCode.Abstractions.Tools.ToolProgressCallback?"
        || typeName == "global::JoinCode.Abstractions.Tools.ToolProgressCallback?";

    private static bool IsArrayType(string typeName, out string elementType) {
        // 匹配 string[], string[]?, global::System.String[], global::System.String[]?
        if (typeName.EndsWith("[]") || typeName.EndsWith("[]?")) {
            var baseName = typeName.EndsWith("[]?")
                ? typeName.Substring(0, typeName.Length - 3)
                : typeName.Substring(0, typeName.Length - 2);
            elementType = baseName;
            return true;
        }
        // 匹配 List<T>, List<T>?, IList<T>, IEnumerable<T>, IReadOnlyList<T> 等泛型集合
        var listElement = ExtractListElementType(typeName);
        if (listElement != null) {
            elementType = listElement;
            return true;
        }
        elementType = "";
        return false;
    }

    /// <summary>
    /// 从 List&lt;T&gt;/IList&lt;T&gt;/IEnumerable&lt;T&gt; 等类型名中提取元素类型 T。
    /// 返回 null 表示不是泛型集合类型。
    /// </summary>
    private static string? ExtractListElementType(string typeName) {
        // 去除 nullable 后缀
        var baseName = typeName.EndsWith("?") ? typeName.Substring(0, typeName.Length - 1) : typeName;

        // 检查是否是 List<T>/IList<T>/IEnumerable<T>/IReadOnlyList<T>/ICollection<T> 等
        var listTypePrefixes = new[]
        {
            "System.Collections.Generic.List<",
            "global::System.Collections.Generic.List<",
            "System.Collections.Generic.IList<",
            "global::System.Collections.Generic.IList<",
            "System.Collections.Generic.IEnumerable<",
            "global::System.Collections.Generic.IEnumerable<",
            "System.Collections.Generic.IReadOnlyList<",
            "global::System.Collections.Generic.IReadOnlyList<",
            "System.Collections.Generic.ICollection<",
            "global::System.Collections.Generic.ICollection<",
            "System.Collections.Generic.IReadOnlyCollection<",
            "global::System.Collections.Generic.IReadOnlyCollection<",
        };

        foreach (var prefix in listTypePrefixes) {
            if (baseName.StartsWith(prefix, StringComparison.Ordinal)) {
                // 提取 <T> 中的 T
                var innerStart = prefix.Length;
                if (innerStart < baseName.Length && baseName.EndsWith(">")) {
                    return baseName.Substring(innerStart, baseName.Length - innerStart - 1);
                }
            }
        }
        return null;
    }

    private static string GetSimpleTypeName(string typeName) {
        // 将 global::System.String → string, global::System.Int32 → int 等
        return typeName switch {
            "global::System.String" or "global::System.String?" => typeName.EndsWith("?") ? "string?" : "string",
            "global::System.Int32" or "global::System.Int32?" => typeName.EndsWith("?") ? "int?" : "int",
            "global::System.Int64" or "global::System.Int64?" => typeName.EndsWith("?") ? "long?" : "long",
            "global::System.Int16" or "global::System.Int16?" => typeName.EndsWith("?") ? "short?" : "short",
            "global::System.Byte" or "global::System.Byte?" => typeName.EndsWith("?") ? "byte?" : "byte",
            "global::System.Double" or "global::System.Double?" => typeName.EndsWith("?") ? "double?" : "double",
            "global::System.Single" or "global::System.Single?" => typeName.EndsWith("?") ? "float?" : "float",
            "global::System.Decimal" or "global::System.Decimal?" => typeName.EndsWith("?") ? "decimal?" : "decimal",
            "global::System.Boolean" or "global::System.Boolean?" => typeName.EndsWith("?") ? "bool?" : "bool",
            _ => typeName
        };
    }

    private static string MapTypeToJsonType(ITypeSymbol type) {
        var typeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var simplified = GetSimpleTypeName(typeName);

        if (simplified == "string" || simplified == "string?")
            return "string";
        if (simplified == "int" || simplified == "long" || simplified == "short" || simplified == "byte"
            || simplified == "int?" || simplified == "long?" || simplified == "short?" || simplified == "byte?")
            return "integer";
        if (simplified == "double" || simplified == "float" || simplified == "decimal"
            || simplified == "double?" || simplified == "float?" || simplified == "decimal?")
            return "number";
        if (simplified == "bool" || simplified == "bool?")
            return "boolean";
        if (IsArrayType(typeName, out var elementType)) {
            var simplifiedElement = GetSimpleTypeName(elementType);
            if (simplifiedElement == "string" || simplifiedElement == "string?")
                return "array:string";
            if (simplifiedElement == "int" || simplifiedElement == "long")
                return "array:integer";
            if (simplifiedElement == "double" || simplifiedElement == "float")
                return "array:number";
            if (simplifiedElement == "bool")
                return "array:boolean";
            if (IsDictionaryOfJsonElement(elementType))
                return "array:object";
            return "array:object";
        }

        return "string";
    }

    /// <summary>参数查找键链：显式别名（如 Grep 短旗标 "-B"）→ snake_case（规范名）→ camelCase（TS 基准模型习惯）。
    /// TASK071 工具参数兼容 — 单点消除"模型按 ClaudeCode 习惯传参被静默丢弃"。</summary>
    private static string BuildLookupExpr(ParamInfo param, string tempVar) {
        var keys = new List<string>();
        if (param.Aliases is { Length: > 0 } aliases) {
            keys.AddRange(aliases);
        }

        var snake = ToSnakeCase(param.Name);
        keys.Add(snake);
        var camel = ToCamelCase(param.Name);
        if (camel != snake) {
            keys.Add(camel);
        }

        var parts = new List<string>();
        for (var i = 0; i < keys.Count; i++) {
            parts.Add(i == 0
                ? "args.TryGetValue(\"" + GeneratorStringEscaper.EscapeString(keys[i]) + "\", out var " + tempVar + ")"
                : "args.TryGetValue(\"" + GeneratorStringEscaper.EscapeString(keys[i]) + "\", out " + tempVar + ")");
        }

        return string.Join(" || ", parts);
    }

    private static string ToCamelCase(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);

    private static string GenerateArgExtractor(ParamInfo param) {
        var name = param.Name;
        var typeName = param.TypeName;
        var snakeName = ToSnakeCase(name);
        var simplified = GetSimpleTypeName(typeName);

        // 处理数组/集合类型
        if (IsArrayType(typeName, out var elementType)) {
            var simplifiedElement = GetSimpleTypeName(elementType);
            var isDictElement = IsDictionaryOfJsonElement(elementType);
            var isListType = typeName.Contains("List<") || typeName.Contains("IList<") || typeName.Contains("IEnumerable<") || typeName.Contains("IReadOnlyList<") || typeName.Contains("ICollection<") || typeName.Contains("IReadOnlyCollection<");
            var isSimpleElement = simplifiedElement is "string" or "string?" or "int" or "int?" or "long" or "long?" or "double" or "double?" or "float" or "float?" or "bool" or "bool?";
            var elementExtractor = simplifiedElement switch {
                "string" or "string?" => $"{JsonElementToStringExpr("e")} ?? \"\"",
                "int" or "int?" => "e.GetInt32()",
                "long" or "long?" => "e.GetInt64()",
                "double" or "double?" => "e.GetDouble()",
                "float" or "float?" => "e.GetSingle()",
                "bool" or "bool?" => "e.GetBoolean()",
                _ => isDictElement
                    ? "e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value)"
                    : isSimpleElement
                        ? $"{JsonElementToStringExpr("e")} ?? \"\""
                        : $"({elementType.TrimEnd('?')})System.Text.Json.JsonSerializer.Deserialize(e.GetRawText(), typeof({elementType.TrimEnd('?')}), JoinCode.Abstractions.Models.McpToolJsonContext.Default)!"
            };
            var collectionMethod = isListType ? "ToList()" : "ToArray()";
            var emptyDefault = isListType
                ? $"new System.Collections.Generic.List<{GetSimpleTypeName(elementType).TrimEnd('?')}>()"
                : $"Array.Empty<{GetSimpleTypeName(elementType).TrimEnd('?')}>()";
            var nullableSuffix = param.IsNullable ? "null" : emptyDefault;
            return $"{BuildLookupExpr(param, "__" + name + "El")} && __{name}El.ValueKind == System.Text.Json.JsonValueKind.Array ? __{name}El.EnumerateArray().Select(e => {elementExtractor}).{collectionMethod} : {nullableSuffix}";
        }

        // 处理 Dictionary<string, JsonElement> 类型（非数组元素）
        if (IsDictionaryOfJsonElement(typeName)) {
            if (param.IsNullable || !param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} && __{name}El.ValueKind == System.Text.Json.JsonValueKind.Object ? __{name}El.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()) : null";
            return $"{BuildLookupExpr(param, "__" + name + "El")} && __{name}El.ValueKind == System.Text.Json.JsonValueKind.Object ? __{name}El.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()) : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }

        // 使用简化类型名匹配，结合 IsNullable 判断
        var isNullableType = simplified.EndsWith("?") || param.IsNullable;
        var baseType = simplified.EndsWith("?") ? simplified.Substring(0, simplified.Length - 1) : simplified;

        if (baseType == "string") {
            var elExpr = JsonElementToStringExpr($"__{name}El");
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? {elExpr} : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? {elExpr} ?? \"{GeneratorStringEscaper.EscapeString(param.DefaultValue)}\" : \"{GeneratorStringEscaper.EscapeString(param.DefaultValue)}\"";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? {elExpr} ?? \"\" : \"\"";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? {elExpr} ?? \"\" : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "int") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (int?)__{name}El.GetInt32() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt32() : {param.DefaultValue}";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt32() : 0";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt32() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "long") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (long?)__{name}El.GetInt64() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt64() : {param.DefaultValue}L";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt64() : 0L";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetInt64() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "double") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (double?)__{name}El.GetDouble() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetDouble() : {param.DefaultValue}";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetDouble() : 0.0";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetDouble() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "float") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (float?)__{name}El.GetSingle() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetSingle() : {param.DefaultValue}f";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetSingle() : 0.0f";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetSingle() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }
        if (baseType == "bool") {
            if (isNullableType)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? (bool?)__{name}El.GetBoolean() : null";
            if (param.HasDefaultValue && param.DefaultValue is not null)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetBoolean() : {param.DefaultValue.ToLowerInvariant()}";
            if (!param.Required)
                return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetBoolean() : false";
            return $"{BuildLookupExpr(param, "__" + name + "El")} ? __{name}El.GetBoolean() : throw new System.ArgumentException(\"Missing required parameter: {snakeName}\")";
        }

        // 可选参数有默认值时，不传则用默认值
        if (param.HasDefaultValue)
            return $"default({typeName})";

        // 非必需参数不传时返回默认值而非抛异常
        if (!param.Required)
            return $"default({typeName})";

        return $"{BuildLookupExpr(param, "__" + name + "El")} ? {JsonElementToStringExpr($"__{name}El")} ?? \"\" : \"\"";
    }

    /// <summary>
    /// 生成 JsonElement → string? 转换表达式，处理所有 ValueKind（String/True/False/Number/Null/Object/Array）。
    /// 对齐 McpCommand.ParseValueToJsonElement — "true" 传入时 JsonElement.ValueKind==True，GetString() 会抛异常。
    /// </summary>
    private static string JsonElementToStringExpr(string varName)
        => $"({varName}.ValueKind == System.Text.Json.JsonValueKind.String ? {varName}.GetString() : {varName}.ValueKind == System.Text.Json.JsonValueKind.Null ? null : {varName}.GetRawText())";

    /// <summary>
    /// 判断类型名是否为 Dictionary&lt;string, JsonElement&gt;
    /// </summary>
    private static bool IsDictionaryOfJsonElement(string typeName)
        => typeName.Contains("Dictionary") && typeName.Contains("JsonElement");

    private static string ToSnakeCase(string name) {
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++) {
            var c = name[i];
            if (char.IsUpper(c) && i > 0)
                sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
