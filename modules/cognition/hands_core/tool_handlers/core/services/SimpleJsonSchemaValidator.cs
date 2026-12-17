namespace Tools;

/// <summary>
/// 简单JSON Schema验证器 - AOT兼容，支持基础Schema验证
/// 支持的Schema关键字: type, required, properties, additionalProperties,
/// minLength, maxLength, minimum, maximum, minItems, maxItems, items, enum
/// </summary>
public sealed partial class SimpleJsonSchemaValidator : ServiceEntity, IJsonSchemaValidator {
    /// <summary>
    /// 验证JSON Schema本身是否合法 — 对齐 TS ajv.validateSchema()
    /// 检查Schema结构是否符合JSON Schema规范的基本要求
    /// </summary>
    /// <param name="schemaJson">待验证的 Schema JSON 字符串</param>
    /// <returns>验证结果，包含是否合法与错误列表</returns>
    public SchemaValidationResult ValidateSchema(string schemaJson) {
        ArgumentNullException.ThrowIfNull(schemaJson);

        JsonNode? schemaNode;
        try {
            schemaNode = JsonNode.Parse(schemaJson);
        } catch (JsonException ex) {
            return new SchemaValidationResult {
                IsValid = false,
                Errors = [new ValidationError { Path = "$", Message = L.T(StringKey.SchemaInvalidJsonSchema, ex.Message) }]
            };
        }

        if (schemaNode is not JsonObject schemaObj) {
            return new SchemaValidationResult {
                IsValid = false,
                Errors = [new ValidationError { Path = "$", Message = "Schema must be a JSON object" }]
            };
        }

        var errors = new List<ValidationError>();
        ValidateSchemaStructure(schemaObj, "$", errors);

        return new SchemaValidationResult {
            IsValid = errors.Count == 0,
            Errors = errors
        };
    }

    /// <summary>
    /// 验证Schema结构合法性 — 迭代遍历所有子 Schema
    /// </summary>
    private void ValidateSchemaStructure(JsonObject schema, string path, List<ValidationError> errors) {
        var pending = new Stack<(JsonObject Schema, string Path)>();
        pending.Push((schema, path));

        while (pending.Count > 0) {
            var (current, currentPath) = pending.Pop();
            var children = ValidateSchemaNode(current, currentPath, errors);
            for (var i = children.Count - 1; i >= 0; i--) {
                pending.Push(children[i]);
            }
        }
    }

    /// <summary>校验单个 Schema 节点的关键字约束，按原递归顺序返回待校验的子节点。</summary>
    private List<(JsonObject Schema, string Path)> ValidateSchemaNode(JsonObject schema, string path, List<ValidationError> errors) {
        // type 必须是合法值
        if (schema.TryGetPropertyValue("type", out var typeNode)) {
            ValidateTypeNode(typeNode, path, errors);
        }

        // properties 必须是对象
        if (schema.TryGetPropertyValue("properties", out var propsNode) && propsNode is not JsonObject) {
            errors.Add(new ValidationError { Path = $"{path}.properties", Message = "Schema 'properties' must be an object" });
        }

        // required 必须是字符串数组
        var hasRequired = schema.TryGetPropertyValue("required", out var requiredNode);
        if (hasRequired && requiredNode is not JsonArray) {
            errors.Add(new ValidationError { Path = $"{path}.required", Message = "Schema 'required' must be an array" });
        }
        if (hasRequired && requiredNode is JsonArray reqArray) {
            for (var i = 0; i < reqArray.Count; i++) {
                if (reqArray[i] is not JsonValue rv || !rv.TryGetValue(out string? _)) {
                    errors.Add(new ValidationError { Path = $"{path}.required[{i}]", Message = "Each 'required' item must be a string" });
                }
            }
        }

        // enum 必须是数组
        if (schema.TryGetPropertyValue("enum", out var enumNode) && enumNode is not JsonArray) {
            errors.Add(new ValidationError { Path = $"{path}.enum", Message = "Schema 'enum' must be an array" });
        }

        // items 必须是对象或数组
        if (schema.TryGetPropertyValue("items", out var itemsNode) && itemsNode is not JsonObject and not JsonArray) {
            errors.Add(new ValidationError { Path = $"{path}.items", Message = "Schema 'items' must be an object or array" });
        }

        // additionalProperties 必须是布尔值或对象
        if (schema.TryGetPropertyValue("additionalProperties", out var addPropsNode)
            && addPropsNode is not JsonValue and not JsonObject) {
            errors.Add(new ValidationError { Path = $"{path}.additionalProperties", Message = "Schema 'additionalProperties' must be a boolean or object" });
        }

        var children = new List<(JsonObject Schema, string Path)>();
        if (propsNode is JsonObject propsObj) {
            foreach (var (propName, propSchema) in propsObj) {
                if (propSchema is JsonObject propSchemaObj) {
                    children.Add((propSchemaObj, $"{path}.properties.{propName}"));
                }
            }
        }
        if (schema.TryGetPropertyValue("items", out var itemsNode2) && itemsNode2 is JsonObject itemsObj) {
            children.Add((itemsObj, $"{path}.items"));
        }
        if (schema.TryGetPropertyValue("additionalProperties", out var addPropsNode2) && addPropsNode2 is JsonObject addPropsObj) {
            children.Add((addPropsObj, $"{path}.additionalProperties"));
        }
        return children;
    }

    /// <summary>
    /// 验证 type 节点合法性 — 字符串或字符串数组
    /// </summary>
    private void ValidateTypeNode(JsonNode? typeNode, string path, List<ValidationError> errors) {
        var validTypes = new HashSet<string> { "object", "array", "string", "number", "integer", "boolean", "null" };
        if (typeNode is JsonValue typeValue && typeValue.TryGetValue(out string? typeStr)) {
            if (!validTypes.Contains(typeStr)) {
                errors.Add(new ValidationError { Path = path, Message = $"Invalid type value: '{typeStr}'" });
            }
        } else if (typeNode is JsonArray typeArray) {
            // type 可以是数组
            foreach (var t in typeArray) {
                if (t is JsonValue tv && tv.TryGetValue(out string? ts) && !validTypes.Contains(ts))
                    errors.Add(new ValidationError { Path = path, Message = $"Invalid type value in array: '{ts}'" });
            }
        } else {
            errors.Add(new ValidationError { Path = path, Message = "Schema 'type' must be a string or array of strings" });
        }
    }

    /// <summary>
    /// 验证JSON实例是否符合Schema
    /// </summary>
    /// <param name="jsonInstance">要验证的JSON字符串</param>
    /// <param name="schemaJson">JSON Schema字符串</param>
    /// <returns>验证结果</returns>
    public SchemaValidationResult Validate(string jsonInstance, string schemaJson) {
        ArgumentNullException.ThrowIfNull(jsonInstance);
        ArgumentNullException.ThrowIfNull(schemaJson);

        JsonNode? instanceNode;
        JsonNode? schemaNode;

        try {
            instanceNode = JsonNode.Parse(jsonInstance);
        } catch (JsonException ex) {
            return new SchemaValidationResult {
                IsValid = false,
                Errors = [new ValidationError { Path = "$", Message = L.T(StringKey.SchemaInvalidJsonInstance, ex.Message) }]
            };
        }

        try {
            schemaNode = JsonNode.Parse(schemaJson);
        } catch (JsonException ex) {
            return new SchemaValidationResult {
                IsValid = false,
                Errors = [new ValidationError { Path = "$", Message = L.T(StringKey.SchemaInvalidJsonSchema, ex.Message) }]
            };
        }

        var errors = new List<ValidationError>();
        ValidateNode(instanceNode, schemaNode, "$", errors);

        return new SchemaValidationResult {
            IsValid = errors.Count == 0,
            Errors = errors
        };
    }

    private void ValidateNode(JsonNode? instance, JsonNode? schema, string path, List<ValidationError> errors) {
        if (schema is not JsonObject schemaObj) return;

        // Type validation
        if (schemaObj.TryGetPropertyValue("type", out var typeNode)) {
            ValidateType(instance, typeNode, path, errors);
        }

        // Enum validation (skip empty enum arrays — they mean "no constraint")
        if (schemaObj.TryGetPropertyValue("enum", out var enumNode) && enumNode is JsonArray enumArray && enumArray.Count > 0) {
            ValidateEnum(instance, enumArray, path, errors);
        }

        // Object-specific validations
        if (instance is JsonObject instanceObj) {
            ValidateObject(instanceObj, schemaObj, path, errors);
        }

        // String-specific validations
        ValidateStringConstraints(instance, schemaObj, path, errors);

        // Number-specific validations
        ValidateNumberConstraints(instance, schemaObj, path, errors);

        // Array-specific validations
        if (instance is JsonArray instanceArray) {
            ValidateArray(instanceArray, schemaObj, path, errors);
        }
    }

    private static void ValidateType(JsonNode? instance, JsonNode? typeNode, string path, List<ValidationError> errors) {
        if (typeNode?.GetValue<string>() is not { } expectedType) return;
        var actualType = GetJsonTypeName(instance);

        var typeMatch = expectedType switch {
            "number" => actualType is "number" or "integer",
            _ => actualType == expectedType
        };

        if (!typeMatch) {
            errors.Add(new ValidationError {
                Path = path,
                Message = L.T(StringKey.SchemaTypeMismatch, expectedType, actualType)
            });
        }
    }

    private static void ValidateEnum(JsonNode? instance, JsonArray enumValues, string path, List<ValidationError> errors) {
        foreach (var enumValue in enumValues) {
            if (JsonNodeDeepEquals(instance, enumValue)) return;
        }

        errors.Add(new ValidationError {
            Path = path,
            Message = L.T(StringKey.SchemaEnumValueNotAllowed)
        });
    }

    private void ValidateObject(JsonObject instance, JsonObject schema, string path, List<ValidationError> errors) {
        // Required properties
        if (schema.TryGetPropertyValue("required", out var requiredNode) && requiredNode is JsonArray requiredArray) {
            foreach (var req in requiredArray) {
                if (req?.GetValue<string>() is not { } propName) continue;
                if (!instance.ContainsKey(propName)) {
                    errors.Add(new ValidationError {
                        Path = $"{path}.{propName}",
                        Message = L.T(StringKey.SchemaRequiredPropertyMissing, propName)
                    });
                }
            }
        }

        // Property schemas
        if (schema.TryGetPropertyValue("properties", out var propsNode) && propsNode is JsonObject propsObj) {
            foreach (var (propName, propSchema) in propsObj) {
                if (instance.TryGetPropertyValue(propName, out var propValue)) {
                    ValidateNode(propValue, propSchema, $"{path}.{propName}", errors);
                }
            }
        }

        // Additional properties (strict mode)
        if (schema.TryGetPropertyValue("additionalProperties", out var additionalPropsNode)
            && additionalPropsNode is JsonValue additionalPropsValue
            && additionalPropsValue.TryGetValue(out bool allowAdditional)
            && !allowAdditional) {
            var definedProps = schema.TryGetPropertyValue("properties", out var dp) && dp is JsonObject dpObj
                ? dpObj.Select(p => p.Key).ToHashSet()
                : new HashSet<string>();

            foreach (var (key, _) in instance) {
                if (!definedProps.Contains(key)) {
                    errors.Add(new ValidationError {
                        Path = $"{path}.{key}",
                        Message = L.T(StringKey.SchemaAdditionalPropertyNotAllowed, key)
                    });
                }
            }
        }
    }

    private static void ValidateStringConstraints(JsonNode? instance, JsonObject schema, string path, List<ValidationError> errors) {
        if (instance is not JsonValue value || !value.TryGetValue(out string? strValue)) return;

        if (schema.TryGetPropertyValue("minLength", out var minLengthNode) && minLengthNode is not null) {
            var minLength = minLengthNode.GetValue<int>();
            if (strValue.Length < minLength) {
                errors.Add(new ValidationError {
                    Path = path,
                    Message = L.T(StringKey.SchemaStringTooShort, strValue.Length, minLength)
                });
            }
        }

        if (schema.TryGetPropertyValue("maxLength", out var maxLengthNode) && maxLengthNode is not null) {
            var maxLength = maxLengthNode.GetValue<int>();
            if (strValue.Length > maxLength) {
                errors.Add(new ValidationError {
                    Path = path,
                    Message = L.T(StringKey.SchemaStringTooLong, strValue.Length, maxLength)
                });
            }
        }
    }

    private static void ValidateNumberConstraints(JsonNode? instance, JsonObject schema, string path, List<ValidationError> errors) {
        if (instance is not JsonValue value) return;

        double? numValue = null;
        if (value.TryGetValue(out int intVal)) numValue = intVal;
        else if (value.TryGetValue(out long longVal)) numValue = longVal;
        else if (value.TryGetValue(out double doubleVal)) numValue = doubleVal;

        if (!numValue.HasValue) return;

        if (schema.TryGetPropertyValue("minimum", out var minimumNode) && minimumNode is not null) {
            var minimum = minimumNode.GetValue<double>();
            if (numValue.Value < minimum) {
                errors.Add(new ValidationError {
                    Path = path,
                    Message = L.T(StringKey.SchemaNumberTooSmall, numValue.Value, minimum)
                });
            }
        }

        if (schema.TryGetPropertyValue("maximum", out var maximumNode) && maximumNode is not null) {
            var maximum = maximumNode.GetValue<double>();
            if (numValue.Value > maximum) {
                errors.Add(new ValidationError {
                    Path = path,
                    Message = L.T(StringKey.SchemaNumberTooLarge, numValue.Value, maximum)
                });
            }
        }
    }

    private void ValidateArray(JsonArray instance, JsonObject schema, string path, List<ValidationError> errors) {
        if (schema.TryGetPropertyValue("minItems", out var minItemsNode) && minItemsNode is not null) {
            var minItems = minItemsNode.GetValue<int>();
            if (instance.Count < minItems) {
                errors.Add(new ValidationError {
                    Path = path,
                    Message = L.T(StringKey.SchemaArrayTooFewItems, instance.Count, minItems)
                });
            }
        }

        if (schema.TryGetPropertyValue("maxItems", out var maxItemsNode) && maxItemsNode is not null) {
            var maxItems = maxItemsNode.GetValue<int>();
            if (instance.Count > maxItems) {
                errors.Add(new ValidationError {
                    Path = path,
                    Message = L.T(StringKey.SchemaArrayTooManyItems, instance.Count, maxItems)
                });
            }
        }

        // Items schema
        if (schema.TryGetPropertyValue("items", out var itemsSchema)) {
            for (var i = 0; i < instance.Count; i++) {
                ValidateNode(instance[i], itemsSchema, $"{path}[{i}]", errors);
            }
        }
    }

    private static string GetJsonTypeName(JsonNode? node) {
        if (node is null) return "null";
        if (node is JsonObject) return "object";
        if (node is JsonArray) return "array";
        if (node is JsonValue value) {
            if (value.TryGetValue(out bool _)) return "boolean";
            if (value.TryGetValue(out string? _)) return "string";
            if (value.TryGetValue(out double d)) {
                // 整数判断: 无小数部分且在long范围内
                return (d == Math.Truncate(d) && !double.IsInfinity(d) && Math.Abs(d) <= long.MaxValue) ? "integer" : "number";
            }
            if (value.TryGetValue(out decimal _)) return "number";
        }
        return "unknown";
    }

    private static bool JsonNodeDeepEquals(JsonNode? a, JsonNode? b) {
        var pending = new Stack<(JsonNode? A, JsonNode? B)>();
        pending.Push((a, b));

        while (pending.Count > 0) {
            var (left, right) = pending.Pop();
            if (left is null && right is null) continue;
            if (left is null || right is null) return false;

            if (left is JsonValue leftValue && right is JsonValue rightValue) {
                if (!JsonValueEquals(leftValue, rightValue)) return false;
                continue;
            }

            if (left is JsonObject leftObj && right is JsonObject rightObj) {
                if (leftObj.Count != rightObj.Count) return false;
                foreach (var (key, propValue) in leftObj) {
                    if (!rightObj.TryGetPropertyValue(key, out var otherValue)) return false;
                    pending.Push((propValue, otherValue));
                }
                continue;
            }

            if (left is JsonArray leftArr && right is JsonArray rightArr) {
                if (leftArr.Count != rightArr.Count) return false;
                for (var i = 0; i < leftArr.Count; i++) {
                    pending.Push((leftArr[i], rightArr[i]));
                }
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool JsonValueEquals(JsonValue aValue, JsonValue bValue) {
        if (aValue.TryGetValue(out string? aStr) && bValue.TryGetValue(out string? bStr))
            return aStr == bStr;
        if (aValue.TryGetValue(out bool aBool) && bValue.TryGetValue(out bool bBool))
            return aBool == bBool;
        if (aValue.TryGetValue(out double aDouble) && bValue.TryGetValue(out double bDouble))
            return Math.Abs(aDouble - bDouble) < 1e-10;
        return false;
    }
}