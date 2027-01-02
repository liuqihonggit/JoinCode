namespace JccProtocol.Generator;

/// <summary>一条协议构建诊断 — Code 为 JCCP001..JCCP011，Line 为 jcc.yaml 行号（1 起）。</summary>
internal sealed class ProtocolDiagnostic {
    public ProtocolDiagnostic(string code, int line, string message) {
        Code = code;
        Line = line;
        Message = message;
    }

    public string Code { get; }
    public int Line { get; }
    public string Message { get; }
}

/// <summary>一条配置项编译期绑定引用 — 由生成器在 Roslyn 编译期做符号存在性与类型兼容校验。</summary>
internal sealed class BindingTarget {
    public BindingTarget(int line, string key, string binding, string valueShape) {
        Line = line;
        Key = key;
        Binding = binding;
        ValueShape = valueShape;
    }

    public int Line { get; }
    public string Key { get; }
    public string Binding { get; }
    public string ValueShape { get; }
}

/// <summary>一次协议编译的结果 — Wire 为合法的协议 JSON 文本；有诊断时 Wire 为 null。</summary>
internal sealed class ProtocolCompilation {
    public string? Wire { get; set; }
    public List<ProtocolDiagnostic> Diagnostics { get; } = new List<ProtocolDiagnostic>();
    public List<BindingTarget> BindingTargets { get; } = new List<BindingTarget>();
}

/// <summary>
/// 协议校验器 — 按 ADR 0271 D4 在构建期校验 jcc.yaml（JCCP001..JCCP009），全部通过后发射协议 JSON。
/// </summary>
internal sealed class ProtocolCompiler {
    private static readonly string[] ValueKinds = { "String", "Int", "Bool", "Float", "Enum", "ObjectRef" };
    private static readonly string[] TopKeys = { "protocolVersion", "exe", "root", "codingMap", "registry", "completion", "discovery", "exitCodes", "envVars", "capabilities" };
    private static readonly string[] CompletionKeys = { "allowedCommands", "defaultTimeoutMs" };
    private static readonly string[] DiscoveryKeys = { "exes" };
    private static readonly string[] ExeKeys = { "name", "version", "summary", "capabilities" };
    private static readonly string[] CommandKeys = { "id", "name", "summary", "description", "category", "selfHelp", "deprecated", "aliases", "parameters", "subCommands", "constraints", "examples" };
    private static readonly string[] AliasKeys = { "id", "name", "summary" };
    private static readonly string[] ExitCodeKeys = { "id", "value", "summary", "category" };
    private static readonly string[] EnvVarKeys = { "id", "name", "summary", "category" };
    private static readonly string[] ParameterKeys = { "name", "shortName", "type", "required", "repeatable", "defaultValue", "enumValues", "summary", "description", "dynamicSource", "isObjectRef", "objectTypeId", "id", "category", "riskLevel", "envVar", "example", "aliasOf", "aliasValue", "isNegation", "early", "relatedConfigKeys" };
    private static readonly string[] DynamicKeys = { "command", "args", "parser", "timeoutMs", "objectTypeId" };
    private static readonly string[] ConstraintKeys = { "kind", "parameters" };
    private static readonly string[] ExampleKeys = { "description", "commandLine" };
    private static readonly string[] CodingMapKeys = { "layers", "entries" };
    private static readonly string[] LayerKeys = { "name", "priority", "location", "fallbackLocation", "writable" };
    private static readonly string[] ConfigKeys = { "key", "type", "summary", "description", "defaultValue", "enumValues", "isSecret", "deprecatedBy", "relatedCommands", "children", "isObjectRef", "objectTypeId", "binding" };
    private static readonly string[] RegistryKeys = { "types" };
    private static readonly string[] RegistryTypeKeys = { "typeId", "summary", "summaryField", "fields", "operations" };
    private static readonly string[] FieldKeys = { "name", "type", "isRef", "summary" };

    private readonly YamlMapping _doc;
    private readonly List<ProtocolDiagnostic> _diags;
    private readonly List<BindingTarget> _bindingTargets;
    private readonly Dictionary<string, YamlMapping> _types = new Dictionary<string, YamlMapping>(StringComparer.Ordinal);
    private readonly HashSet<string> _configKeys = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> _commandNames = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<KeyValuePair<int, string>> _relatedConfigRefs = new List<KeyValuePair<int, string>>();
    private readonly List<KeyValuePair<int, string>> _relatedCommandRefs = new List<KeyValuePair<int, string>>();

    private ProtocolCompiler(YamlMapping doc, ProtocolCompilation compilation) {
        _doc = doc;
        _diags = compilation.Diagnostics;
        _bindingTargets = compilation.BindingTargets;
    }

    public static ProtocolCompilation Compile(string content) {
        var compilation = new ProtocolCompilation();
        YamlNode node;
        try {
            node = new YamlLiteParser().Parse(content);
        } catch (YamlParseException ex) {
            compilation.Diagnostics.Add(new ProtocolDiagnostic(ex.Code, ex.Line, ex.Message));
            return compilation;
        }
        var map = node as YamlMapping;
        if (map == null) {
            compilation.Diagnostics.Add(new ProtocolDiagnostic("JCCP002", node.Line, "jcc.yaml 顶层必须是映射"));
            return compilation;
        }
        var compiler = new ProtocolCompiler(map, compilation);
        compilation.Wire = compiler.Run();
        return compilation;
    }

    private string? Run() {
        CheckKeys(_doc, "顶层", TopKeys);
        var revision = Text(_doc, "protocolVersion", "顶层", true);
        if (revision != null && !IsVersionText(revision))
            Report("JCCP005", LineOf(_doc, "protocolVersion"), "protocolVersion 必须形如 1.1: '" + revision + "'");
        ValidateRegistry();
        ValidateExe();
        ValidateRoot();
        ValidateCompletion();
        ValidateDiscovery();
        ValidateCapabilities();
        ValidateExitCodes();
        ValidateEnvVars();
        ValidateCodingMap();
        ValidateRelatedRefs();
        if (_diags.Count > 0)
            return null;
        return JsonTextEmitter.Emit(_doc);
    }

    private void ValidateRegistry() {
        var node = Find(_doc, "registry");
        if (node == null) {
            Report("JCCP002", _doc.Line, "顶层缺少必填字段 'registry'");
            return;
        }
        var map = node as YamlMapping;
        if (map == null) {
            Report("JCCP003", node.Line, "registry 必须是映射");
            return;
        }
        CheckKeys(map, "registry", RegistryKeys);
        var items = Items(map, "types", "registry", true);
        if (items == null)
            return;
        var pending = new List<YamlMapping>();
        foreach (var item in items) {
            var typeMap = item as YamlMapping;
            if (typeMap == null) {
                Report("JCCP003", item.Line, "registry.types 元素必须是映射");
                continue;
            }
            var id = Text(typeMap, "typeId", "registry.types[]", true);
            if (id == null)
                continue;
            if (!IsIdentifier(id)) {
                Report("JCCP005", LineOf(typeMap, "typeId"), "typeId 必须为字母开头的标识符: '" + id + "'");
                continue;
            }
            if (_types.ContainsKey(id)) {
                Report("JCCP008", LineOf(typeMap, "typeId"), "registry.typeId 重复: " + id);
                continue;
            }
            _types[id] = typeMap;
            pending.Add(typeMap);
        }
        foreach (var typeMap in pending)
            ValidateRegistryType(typeMap);
    }

    private void ValidateRegistryType(YamlMapping map) {
        CheckKeys(map, "registry.types", RegistryTypeKeys);
        Text(map, "summary", "registry.types", true);
        var summaryField = Text(map, "summaryField", "registry.types", false);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var fields = Items(map, "fields", "registry.types", false);
        if (fields != null) {
            foreach (var item in fields) {
                var fieldMap = item as YamlMapping;
                if (fieldMap == null) {
                    Report("JCCP003", item.Line, "registry.fields 元素必须是映射");
                    continue;
                }
                CheckKeys(fieldMap, "registry.fields[]", FieldKeys);
                var fieldName = Text(fieldMap, "name", "registry.fields[]", true);
                if (fieldName != null && !seen.Add(fieldName))
                    Report("JCCP008", LineOf(fieldMap, "name"), "registry 字段名重复: " + fieldName);
                var fieldType = Text(fieldMap, "type", "registry.fields[]", true);
                var isRef = Flag(fieldMap, "isRef", "registry.fields[]", false, false);
                if (isRef && fieldType != null && !_types.ContainsKey(fieldType))
                    Report("JCCP006", LineOf(fieldMap, "type"), "isRef=true 引用的类型未在 registry 声明: " + fieldType);
                Text(fieldMap, "summary", "registry.fields[]", false);
            }
        }
        if (summaryField != null && !seen.Contains(summaryField))
            Report("JCCP009", LineOf(map, "summaryField"), "summaryField 引用了未声明的字段: " + summaryField);
        var operations = TextItems(map, "operations", "registry.types", false, false);
        if (operations != null) {
            foreach (var op in operations) {
                if (!IsLowerKebab(op))
                    Report("JCCP005", LineOf(map, "operations"), "operations 值必须全小写 kebab: " + op);
            }
        }
    }

    private void ValidateExe() {
        var node = Find(_doc, "exe");
        if (node == null) {
            Report("JCCP002", _doc.Line, "顶层缺少必填字段 'exe'");
            return;
        }
        var map = node as YamlMapping;
        if (map == null) {
            Report("JCCP003", node.Line, "exe 必须是映射");
            return;
        }
        CheckKeys(map, "exe", ExeKeys);
        Text(map, "name", "exe", true);
        var version = Text(map, "version", "exe", true);
        if (version != null && !IsSemanticText(version))
            Report("JCCP005", LineOf(map, "version"), "exe.version 必须是语义化版本: '" + version + "'");
        Text(map, "summary", "exe", true);
        var capabilities = TextItems(map, "capabilities", "exe", false, false);
        if (capabilities != null) {
            foreach (var capability in capabilities) {
                if (!IsLowerKebab(capability))
                    Report("JCCP005", LineOf(map, "capabilities"), "capabilities 值必须全小写 kebab: " + capability);
            }
        }
    }

    private void ValidateRoot() {
        var node = Find(_doc, "root");
        if (node == null) {
            Report("JCCP002", _doc.Line, "顶层缺少必填字段 'root'");
            return;
        }
        var map = node as YamlMapping;
        if (map == null) {
            Report("JCCP003", node.Line, "root 必须是映射");
            return;
        }
        ValidateCommand(map, "root");
    }

    private string? ValidateCommand(YamlMapping map, string where) {
        CheckKeys(map, where, CommandKeys);
        var commandName = Text(map, "name", where, true);
        if (commandName != null)
            _commandNames.Add(commandName);
        Text(map, "summary", where, true);
        Text(map, "description", where, false);
        var commandId = Text(map, "id", where, false);
        if (commandId != null && !IsIdentifier(commandId))
            Report("JCCP005", LineOf(map, "id"), where + ".id 必须为字母开头的标识符: '" + commandId + "'");
        Text(map, "category", where, false);
        Flag(map, "selfHelp", where, false, false);
        Flag(map, "deprecated", where, false, false);

        var parameterNames = new HashSet<string>(StringComparer.Ordinal);
        var parameters = Items(map, "parameters", where, false);
        if (parameters != null) {
            foreach (var item in parameters) {
                var paramMap = item as YamlMapping;
                if (paramMap == null) {
                    Report("JCCP003", item.Line, where + ".parameters 元素必须是映射");
                    continue;
                }
                var paramName = PeekText(paramMap, "name");
                if (paramName != null && !parameterNames.Add(paramName))
                    Report("JCCP008", LineOf(paramMap, "name"), where + " 参数重名: " + paramName);
                ValidateParameter(paramMap, where);
            }
        }

        var subCommands = Items(map, "subCommands", where, false);
        if (subCommands != null) {
            var childNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in subCommands) {
                var childMap = item as YamlMapping;
                if (childMap == null) {
                    Report("JCCP003", item.Line, where + ".subCommands 元素必须是映射");
                    continue;
                }
                var childName = PeekText(childMap, "name");
                if (childName != null && !childNames.Add(childName))
                    Report("JCCP008", LineOf(childMap, "name"), where + " 子命令重名: " + childName);
                var childWhere = childName == null ? where + ".subCommands[]" : where + "." + childName;
                ValidateCommand(childMap, childWhere);
                var aliases = Items(childMap, "aliases", childWhere, false);
                if (aliases != null) {
                    var seenAliasIds = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var aliasItem in aliases) {
                        var aliasMap = aliasItem as YamlMapping;
                        if (aliasMap == null) {
                            Report("JCCP003", aliasItem.Line, childWhere + ".aliases 元素必须是映射");
                            continue;
                        }
                        CheckKeys(aliasMap, childWhere + ".aliases[]", AliasKeys);
                        var aliasId = Text(aliasMap, "id", childWhere + ".aliases[]", true);
                        if (aliasId != null && !IsIdentifier(aliasId))
                            Report("JCCP005", LineOf(aliasMap, "id"), childWhere + ".aliases[].id 必须为字母开头的标识符: '" + aliasId + "'");
                        if (aliasId != null && !seenAliasIds.Add(aliasId))
                            Report("JCCP008", LineOf(aliasMap, "id"), childWhere + " 别名 id 重复: " + aliasId);
                        var aliasName = Text(aliasMap, "name", childWhere + ".aliases[]", true);
                        if (aliasName != null && !childNames.Add(aliasName))
                            Report("JCCP008", LineOf(aliasMap, "name"), where + " 子命令/别名重名: " + aliasName);
                        if (aliasName != null)
                            _commandNames.Add(aliasName);
                        Text(aliasMap, "summary", childWhere + ".aliases[]", true);
                    }
                }
            }
        }

        var constraints = Items(map, "constraints", where, false);
        if (constraints != null) {
            foreach (var item in constraints) {
                var constraintMap = item as YamlMapping;
                if (constraintMap == null) {
                    Report("JCCP003", item.Line, where + ".constraints 元素必须是映射");
                    continue;
                }
                CheckKeys(constraintMap, where + ".constraints[]", ConstraintKeys);
                var kind = Text(constraintMap, "kind", where + ".constraints[]", true);
                if (kind != null && kind != "mutuallyExclusive" && kind != "requires" && kind != "atLeastOne")
                    Report("JCCP005", LineOf(constraintMap, "kind"), "约束 kind 非法: '" + kind + "'");
                var names = TextItems(constraintMap, "parameters", where + ".constraints[]", true, true);
                if (names != null) {
                    foreach (var name in names) {
                        if (!parameterNames.Contains(name))
                            Report("JCCP009", LineOf(constraintMap, "parameters"), where + " 约束引用了未声明参数: " + name);
                    }
                }
            }
        }

        var examples = Items(map, "examples", where, true);
        if (examples != null) {
            if (examples.Count == 0)
                Report("JCCP004", map.Line, where + " 至少需要一个 example");
            foreach (var item in examples) {
                var exampleMap = item as YamlMapping;
                if (exampleMap == null) {
                    Report("JCCP003", item.Line, where + ".examples 元素必须是映射");
                    continue;
                }
                CheckKeys(exampleMap, where + ".examples[]", ExampleKeys);
                Text(exampleMap, "description", where + ".examples[]", true);
                Text(exampleMap, "commandLine", where + ".examples[]", true);
            }
        }
        return commandName;
    }

    private void ValidateParameter(YamlMapping map, string where) {
        var ctx = where + ".parameters[]";
        CheckKeys(map, ctx, ParameterKeys);
        var name = Text(map, "name", ctx, true);
        if (name != null && !IsOptionName(name))
            Report("JCCP005", LineOf(map, "name"), "参数名必须以 - 开头且不含空白: '" + name + "'");
        var shortName = Text(map, "shortName", ctx, false);
        if (shortName != null && !IsShortOptionName(shortName))
            Report("JCCP005", LineOf(map, "shortName"), "shortName 必须形如 -p: '" + shortName + "'");
        var valueKind = Text(map, "type", ctx, true);
        ValidateValueKind(valueKind, map, ctx);
        Flag(map, "required", ctx, false, false);
        Flag(map, "repeatable", ctx, false, false);
        Text(map, "defaultValue", ctx, false);
        Text(map, "summary", ctx, true);
        Text(map, "description", ctx, false);
        var enumValues = TextItems(map, "enumValues", ctx, false, false);
        ValidateEnumValues(valueKind, enumValues, map, ctx);
        var isObjectRef = Flag(map, "isObjectRef", ctx, false, false);
        ValidateObjectRef(valueKind, isObjectRef, map, ctx);
        Text(map, "id", ctx, false);
        Text(map, "category", ctx, false);
        var riskLevel = Text(map, "riskLevel", ctx, false);
        if (riskLevel != null && riskLevel != "read" && riskLevel != "write" && riskLevel != "dangerous")
            Report("JCCP005", LineOf(map, "riskLevel"), ctx + ".riskLevel 非法: '" + riskLevel + "'");
        Text(map, "envVar", ctx, false);
        Text(map, "example", ctx, false);
        Text(map, "aliasOf", ctx, false);
        Text(map, "aliasValue", ctx, false);
        Flag(map, "isNegation", ctx, false, false);
        Flag(map, "early", ctx, false, false);
        var relatedConfigKeys = TextItems(map, "relatedConfigKeys", ctx, false, false);
        if (relatedConfigKeys != null) {
            foreach (var relatedKey in relatedConfigKeys)
                _relatedConfigRefs.Add(new KeyValuePair<int, string>(LineOf(map, "relatedConfigKeys"), relatedKey));
        }
        var dynamicNode = Find(map, "dynamicSource");
        if (dynamicNode != null)
            ValidateDynamicSource(dynamicNode, ctx);
    }

    private void ValidateDynamicSource(YamlNode node, string where) {
        var ctx = where + ".dynamicSource";
        var map = node as YamlMapping;
        if (map == null) {
            Report("JCCP003", node.Line, ctx + " 必须是映射");
            return;
        }
        CheckKeys(map, ctx, DynamicKeys);
        Text(map, "command", ctx, true);
        TextItems(map, "args", ctx, false, false);
        var parser = Text(map, "parser", ctx, true);
        if (parser != null && parser != "lines" && parser != "json" && parser != "csv" && parser != "objectIds")
            Report("JCCP005", LineOf(map, "parser"), ctx + ".parser 非法: '" + parser + "'");
        if (Find(map, "timeoutMs") != null) {
            var cutoff = Integer(map, "timeoutMs", ctx, false, 0);
            if (cutoff <= 0)
                Report("JCCP005", LineOf(map, "timeoutMs"), ctx + ".timeoutMs 必须为正整数");
        }
        var objectTypeId = Text(map, "objectTypeId", ctx, false);
        if (objectTypeId != null && !_types.ContainsKey(objectTypeId))
            Report("JCCP006", LineOf(map, "objectTypeId"), ctx + ".objectTypeId 未在 registry 声明: " + objectTypeId);
        if (parser == "objectIds" && objectTypeId == null)
            Report("JCCP002", map.Line, ctx + " parser=objectIds 必须提供 objectTypeId");
    }

    private void ValidateCompletion() {
        var node = Find(_doc, "completion");
        if (node == null)
            return;
        var map = node as YamlMapping;
        if (map == null) {
            Report("JCCP003", node.Line, "completion 必须是映射");
            return;
        }
        CheckKeys(map, "completion", CompletionKeys);
        var commands = Items(map, "allowedCommands", "completion", false);
        if (commands != null) {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in commands) {
                var scalar = item as YamlScalar;
                if (scalar == null || scalar.IsEmpty) {
                    Report("JCCP003", item.Line, "completion.allowedCommands 元素必须是非空字符串");
                    continue;
                }
                var text = scalar.Text;
                if (text.IndexOf('/') >= 0 || text.IndexOf('\\') >= 0)
                    Report("JCCP005", item.Line, "completion.allowedCommands 只允许可执行名（不含路径）: '" + text + "'");
                if (!seen.Add(text))
                    Report("JCCP008", item.Line, "completion.allowedCommands 重复: " + text);
            }
        }
        var timeout = Integer(map, "defaultTimeoutMs", "completion", false, 2000);
        if (timeout <= 0 || timeout > 60000)
            Report("JCCP005", LineOf(map, "defaultTimeoutMs"), "completion.defaultTimeoutMs 必须在 1-60000 之间");
    }

    private void ValidateExitCodes() {
        var items = Items(_doc, "exitCodes", "顶层", false);
        if (items == null)
            return;
        var seenValues = new HashSet<int>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items) {
            var map = item as YamlMapping;
            if (map == null) {
                Report("JCCP003", item.Line, "exitCodes 元素必须是映射");
                continue;
            }
            CheckKeys(map, "exitCodes[]", ExitCodeKeys);
            var id = Text(map, "id", "exitCodes[]", true);
            if (id != null && !IsIdentifier(id))
                Report("JCCP005", LineOf(map, "id"), "exitCodes[].id 必须为字母开头的标识符: '" + id + "'");
            if (id != null && !seenIds.Add(id))
                Report("JCCP008", LineOf(map, "id"), "exitCodes.id 重复: " + id);
            var value = Integer(map, "value", "exitCodes[]", true, 0);
            if (value < 0)
                Report("JCCP005", LineOf(map, "value"), "exitCodes[].value 必须是非负整数");
            if (!seenValues.Add(value))
                Report("JCCP008", LineOf(map, "value"), "exitCodes.value 重复: " + value);
            Text(map, "summary", "exitCodes[]", true);
            Text(map, "category", "exitCodes[]", false);
        }
    }

    private void ValidateEnvVars() {
        var items = Items(_doc, "envVars", "顶层", false);
        if (items == null)
            return;
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items) {
            var map = item as YamlMapping;
            if (map == null) {
                Report("JCCP003", item.Line, "envVars 元素必须是映射");
                continue;
            }
            CheckKeys(map, "envVars[]", EnvVarKeys);
            var id = Text(map, "id", "envVars[]", true);
            if (id != null && !IsIdentifier(id))
                Report("JCCP005", LineOf(map, "id"), "envVars[].id 必须为字母开头的标识符: '" + id + "'");
            if (id != null && !seenIds.Add(id))
                Report("JCCP008", LineOf(map, "id"), "envVars.id 重复: " + id);
            var name = Text(map, "name", "envVars[]", true);
            if (name != null && !IsEnvVarName(name))
                Report("JCCP005", LineOf(map, "name"), "envVars[].name 必须是大写环境变量名: '" + name + "'");
            if (name != null && !seenNames.Add(name))
                Report("JCCP008", LineOf(map, "name"), "envVars.name 重复: " + name);
            Text(map, "summary", "envVars[]", false);
            Text(map, "category", "envVars[]", false);
        }
    }

    private static bool IsEnvVarName(string text) {
        if (text.Length == 0)
            return false;
        for (var i = 0; i < text.Length; i++) {
            var c = text[i];
            var ok = (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
            if (!ok) return false;
        }
        return true;
    }

    private void ValidateDiscovery() {
        var node = Find(_doc, "discovery");
        if (node == null)
            return;
        if (node is not YamlMapping map) {
            Report("JCCP003", node.Line, "discovery 必须是映射");
            return;
        }
        CheckKeys(map, "discovery", DiscoveryKeys);
        var exes = TextItems(map, "exes", "discovery", false, false);
        if (exes == null)
            return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var exe in exes) {
            if (!IsLowerKebab(exe))
                Report("JCCP005", LineOf(map, "exes"), "discovery.exes 必须为小写 kebab 名: '" + exe + "'");
            else if (!seen.Add(exe))
                Report("JCCP008", LineOf(map, "exes"), "discovery.exes 重复: " + exe);
        }
    }

    private void ValidateCapabilities() {
        var items = TextItems(_doc, "capabilities", "顶层", false, false);
        if (items == null)
            return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capability in items) {
            if (!IsLowerKebab(capability))
                Report("JCCP005", LineOf(_doc, "capabilities"), "capabilities 必须为小写 kebab 能力名: '" + capability + "'");
            else if (!seen.Add(capability))
                Report("JCCP008", LineOf(_doc, "capabilities"), "capabilities 重复: " + capability);
        }
    }

    private void ValidateCodingMap() {
        var node = Find(_doc, "codingMap");
        if (node == null) {
            Report("JCCP002", _doc.Line, "顶层缺少必填字段 'codingMap'");
            return;
        }
        var map = node as YamlMapping;
        if (map == null) {
            Report("JCCP003", node.Line, "codingMap 必须是映射");
            return;
        }
        CheckKeys(map, "codingMap", CodingMapKeys);
        var layers = Items(map, "layers", "codingMap", true);
        if (layers != null) {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in layers) {
                var layerMap = item as YamlMapping;
                if (layerMap == null) {
                    Report("JCCP003", item.Line, "codingMap.layers 元素必须是映射");
                    continue;
                }
                CheckKeys(layerMap, "codingMap.layers[]", LayerKeys);
                var layerName = Text(layerMap, "name", "codingMap.layers[]", true);
                if (layerName != null && !seen.Add(layerName))
                    Report("JCCP008", LineOf(layerMap, "name"), "codingMap 层级名重复: " + layerName);
                Integer(layerMap, "priority", "codingMap.layers[]", true, 0);
                Text(layerMap, "location", "codingMap.layers[]", true);
                Flag(layerMap, "writable", "codingMap.layers[]", true, false);
            }
        }
        var entries = Items(map, "entries", "codingMap", true);
        if (entries != null)
            ValidateConfigEntries(entries, "codingMap.entries");
    }

    private void ValidateRelatedRefs() {
        foreach (var pair in _relatedConfigRefs) {
            if (!_configKeys.Contains(pair.Value))
                Report("JCCP009", pair.Key, "relatedConfigKeys 引用了未声明的配置 key: " + pair.Value);
        }
        foreach (var pair in _relatedCommandRefs) {
            if (!_commandNames.Contains(pair.Value))
                Report("JCCP009", pair.Key, "relatedCommands 引用了未声明的命令: " + pair.Value);
        }
    }

    private void ValidateConfigEntries(IList<YamlNode> items, string where) {
        foreach (var item in items) {
            var map = item as YamlMapping;
            if (map == null) {
                Report("JCCP003", item.Line, where + " 元素必须是映射");
                continue;
            }
            var ctx = where + "[]";
            CheckKeys(map, ctx, ConfigKeys);
            var key = Text(map, "key", ctx, true);
            if (key != null && !_configKeys.Add(key))
                Report("JCCP008", LineOf(map, "key"), "codingMap 配置 key 重复: " + key);
            var valueKind = Text(map, "type", ctx, true);
            ValidateValueKind(valueKind, map, ctx);
            Text(map, "summary", ctx, true);
            Text(map, "description", ctx, false);
            Text(map, "defaultValue", ctx, false);
            var enumValues = TextItems(map, "enumValues", ctx, false, false);
            ValidateEnumValues(valueKind, enumValues, map, ctx);
            Flag(map, "isSecret", ctx, false, false);
            Text(map, "deprecatedBy", ctx, false);
            var relatedCommands = TextItems(map, "relatedCommands", ctx, false, false);
            if (relatedCommands != null) {
                foreach (var command in relatedCommands)
                    _relatedCommandRefs.Add(new KeyValuePair<int, string>(LineOf(map, "relatedCommands"), command));
            }
            var isObjectRef = Flag(map, "isObjectRef", ctx, false, false);
            ValidateObjectRef(valueKind, isObjectRef, map, ctx);
            var binding = Text(map, "binding", ctx, false);
            if (binding != null) {
                var bindingLine = LineOf(map, "binding");
                if (TryParseBinding(binding, out _, out _)) {
                    _bindingTargets.Add(new BindingTarget(bindingLine, key ?? binding, binding, valueKind ?? ""));
                } else {
                    Report("JCCP010", bindingLine, "binding 格式必须为 `<类型元数据名>.<成员名>`: '" + binding + "'");
                }
            }
            var children = Items(map, "children", ctx, false);
            if (children != null)
                ValidateConfigEntries(children, ctx + ".children");
        }
    }

    /// <summary>解析绑定目标为 (类型元数据名, 成员名)；格式非法返回 false。</summary>
    internal static bool TryParseBinding(string binding, out string metadataName, out string memberName) {
        metadataName = "";
        memberName = "";
        if (string.IsNullOrWhiteSpace(binding)) return false;
        var lastDot = binding.LastIndexOf('.');
        if (lastDot <= 0 || lastDot == binding.Length - 1) return false;
        metadataName = binding.Substring(0, lastDot);
        memberName = binding.Substring(lastDot + 1);
        if (!IsIdentifier(memberName)) return false;
        foreach (var segment in metadataName.Split('.')) {
            if (!IsIdentifier(segment)) return false;
        }
        return true;
    }

    private void ValidateValueKind(string? label, YamlMapping map, string where) {
        if (label == null)
            return;
        if (Array.IndexOf(ValueKinds, label) < 0)
            Report("JCCP005", LineOf(map, "type"), where + ".type 非法: '" + label + "'");
    }

    private void ValidateEnumValues(string? label, List<string>? enumValues, YamlMapping map, string where) {
        if (enumValues != null) {
            foreach (var value in enumValues) {
                if (!IsLowerKebab(value))
                    Report("JCCP005", LineOf(map, "enumValues"), where + ".enumValues 值必须全小写 kebab: " + value);
            }
        }
        if (label == "Enum") {
            if (enumValues == null || enumValues.Count == 0)
                Report("JCCP005", map.Line, where + " type=Enum 必须提供非空 enumValues");
        } else if (Find(map, "enumValues") != null) {
            Report("JCCP003", LineOf(map, "enumValues"), where + " enumValues 仅 type=Enum 可用");
        }
    }

    private void ValidateObjectRef(string? label, bool isObjectRef, YamlMapping map, string where) {
        var objectTypeId = Text(map, "objectTypeId", where, false);
        if (objectTypeId != null && !_types.ContainsKey(objectTypeId))
            Report("JCCP006", LineOf(map, "objectTypeId"), where + ".objectTypeId 未在 registry 声明: " + objectTypeId);
        if ((label == "ObjectRef" || isObjectRef) && objectTypeId == null)
            Report("JCCP002", map.Line, where + " 使用 ObjectRef 时必须提供 objectTypeId");
    }

    private void Report(string code, int line, string message) {
        _diags.Add(new ProtocolDiagnostic(code, line, message));
    }

    private static YamlNode? Find(YamlMapping map, string key) {
        foreach (var pair in map.Entries) {
            if (string.Equals(pair.Key, key, StringComparison.Ordinal))
                return pair.Value;
        }
        return null;
    }

    private static int LineOf(YamlMapping map, string key) {
        var node = Find(map, key);
        return node == null ? map.Line : node.Line;
    }

    private static string? PeekText(YamlMapping map, string key) {
        var scalar = Find(map, key) as YamlScalar;
        return scalar != null && !scalar.IsEmpty ? scalar.Text : null;
    }

    private void CheckKeys(YamlMapping map, string where, string[] allowed) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in map.Entries) {
            if (!seen.Add(pair.Key))
                Report("JCCP008", pair.Value.Line, where + " 字段重复: '" + pair.Key + "'");
            if (Array.IndexOf(allowed, pair.Key) < 0)
                Report("JCCP003", pair.Value.Line, where + " 出现未知字段 '" + pair.Key + "'");
        }
    }

    private YamlScalar? RequireScalar(YamlMapping map, string key, string where, bool mandatory) {
        var node = Find(map, key);
        if (node == null) {
            if (mandatory)
                Report("JCCP002", map.Line, where + " 缺少必填字段 '" + key + "'");
            return null;
        }
        var scalar = node as YamlScalar;
        if (scalar == null) {
            Report("JCCP003", node.Line, where + "." + key + " 必须是标量");
            return null;
        }
        if (scalar.IsEmpty) {
            if (mandatory)
                Report("JCCP002", node.Line, where + "." + key + " 不能为空");
            return null;
        }
        return scalar;
    }

    private string? Text(YamlMapping map, string key, string where, bool mandatory) {
        var scalar = RequireScalar(map, key, where, mandatory);
        return scalar == null ? null : scalar.Text;
    }

    private bool Flag(YamlMapping map, string key, string where, bool mandatory, bool fallback) {
        var scalar = RequireScalar(map, key, where, mandatory);
        if (scalar == null)
            return fallback;
        if (scalar.Quoted) {
            Report("JCCP003", scalar.Line, where + "." + key + " 必须是 true/false 布尔值");
            return fallback;
        }
        if (scalar.Text == "true")
            return true;
        if (scalar.Text == "false")
            return false;
        Report("JCCP003", scalar.Line, where + "." + key + " 必须是 true/false 布尔值");
        return fallback;
    }

    private int Integer(YamlMapping map, string key, string where, bool mandatory, int fallback) {
        var scalar = RequireScalar(map, key, where, mandatory);
        if (scalar == null)
            return fallback;
        int parsed;
        if (scalar.Quoted || !int.TryParse(scalar.Text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parsed)) {
            Report("JCCP003", scalar.Line, where + "." + key + " 必须是整数");
            return fallback;
        }
        return parsed;
    }

    private IList<YamlNode>? Items(YamlMapping map, string key, string where, bool mandatory) {
        var node = Find(map, key);
        if (node == null) {
            if (mandatory)
                Report("JCCP002", map.Line, where + " 缺少必填字段 '" + key + "'");
            return null;
        }
        var seq = node as YamlSequence;
        if (seq == null) {
            Report("JCCP003", node.Line, where + "." + key + " 必须是数组");
            return null;
        }
        return seq.Items;
    }

    private List<string>? TextItems(YamlMapping map, string key, string where, bool mandatory, bool requireNonEmpty) {
        var items = Items(map, key, where, mandatory);
        if (items == null)
            return null;
        var values = new List<string>();
        foreach (var item in items) {
            var scalar = item as YamlScalar;
            if (scalar == null || scalar.IsEmpty) {
                Report("JCCP003", item.Line, where + "." + key + " 元素必须是非空标量");
                continue;
            }
            values.Add(scalar.Text);
        }
        if (requireNonEmpty && values.Count == 0)
            Report("JCCP002", LineOf(map, key), where + "." + key + " 不能为空数组");
        return values;
    }

    internal static bool IsIdentifier(string text) {
        if (text.Length == 0 || !char.IsLetter(text[0]))
            return false;
        for (var i = 1; i < text.Length; i++) {
            var c = text[i];
            if (!char.IsLetterOrDigit(c) && c != '_')
                return false;
        }
        return true;
    }

    internal static bool IsVersionText(string text) {
        var dots = 0;
        var digits = 0;
        foreach (var c in text) {
            if (c == '.') {
                if (digits == 0) return false;
                dots++;
                digits = 0;
                continue;
            }
            if (c < '0' || c > '9') return false;
            digits++;
        }
        return dots >= 1 && digits > 0;
    }

    internal static bool IsSemanticText(string text) {
        var core = text;
        var plus = core.IndexOf('+');
        if (plus >= 0) {
            if (!IsLabelTail(core.Substring(plus + 1))) return false;
            core = core.Substring(0, plus);
        }
        var dash = core.IndexOf('-');
        if (dash >= 0) {
            if (!IsLabelTail(core.Substring(dash + 1))) return false;
            core = core.Substring(0, dash);
        }
        if (core.Length == 0) return false;
        var parts = core.Split('.');
        if (parts.Length < 1 || parts.Length > 3) return false;
        foreach (var part in parts) {
            if (part.Length == 0) return false;
            for (var i = 0; i < part.Length; i++) {
                if (part[i] < '0' || part[i] > '9') return false;
            }
        }
        return true;
    }

    private static bool IsLabelTail(string text) {
        if (text.Length == 0) return false;
        foreach (var c in text) {
            var ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '.' || c == '-';
            if (!ok) return false;
        }
        return true;
    }

    internal static bool IsLowerKebab(string text) {
        if (text.Length == 0) return false;
        var first = text[0];
        if (first < 'a' || first > 'z') return false;
        for (var i = 1; i < text.Length; i++) {
            var c = text[i];
            var ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
            if (!ok) return false;
        }
        return true;
    }

    private static bool IsOptionName(string text) {
        if (text.Length < 2 || text[0] != '-') return false;
        var start = text[1] == '-' ? 2 : 1;
        if (start >= text.Length) return false;
        for (var i = start; i < text.Length; i++) {
            var c = text[i];
            var ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-';
            if (!ok) return false;
        }
        return true;
    }

    private static bool IsShortOptionName(string text) =>
        text.Length == 2 && text[0] == '-' && text[1] != '-';
}

/// <summary>把已校验的 YAML 树发射为协议 JSON 文本 — 保源字段顺序、裸标量推断 bool/int。</summary>
internal static class JsonTextEmitter {
    public static string Emit(YamlNode document) {
        var sb = new StringBuilder();
        WriteNode(sb, document, 0);
        sb.Append('\n');
        return sb.ToString();
    }

    private static void WriteNode(StringBuilder sb, YamlNode node, int depth) {
        var map = node as YamlMapping;
        if (map != null) {
            WriteMapping(sb, map, depth);
            return;
        }
        var seq = node as YamlSequence;
        if (seq != null) {
            WriteSequence(sb, seq, depth);
            return;
        }
        WriteScalar(sb, (YamlScalar)node);
    }

    private static void WriteMapping(StringBuilder sb, YamlMapping map, int depth) {
        if (map.Entries.Count == 0) {
            sb.Append("{}");
            return;
        }
        sb.Append("{\n");
        for (var i = 0; i < map.Entries.Count; i++) {
            var pair = map.Entries[i];
            AppendIndent(sb, depth + 1);
            AppendString(sb, pair.Key);
            sb.Append(": ");
            WriteNode(sb, pair.Value, depth + 1);
            if (i + 1 < map.Entries.Count)
                sb.Append(',');
            sb.Append('\n');
        }
        AppendIndent(sb, depth);
        sb.Append('}');
    }

    private static void WriteSequence(StringBuilder sb, YamlSequence seq, int depth) {
        if (seq.Items.Count == 0) {
            sb.Append("[]");
            return;
        }
        sb.Append("[\n");
        for (var i = 0; i < seq.Items.Count; i++) {
            AppendIndent(sb, depth + 1);
            WriteNode(sb, seq.Items[i], depth + 1);
            if (i + 1 < seq.Items.Count)
                sb.Append(',');
            sb.Append('\n');
        }
        AppendIndent(sb, depth);
        sb.Append(']');
    }

    private static void WriteScalar(StringBuilder sb, YamlScalar scalar) {
        if (!scalar.Quoted) {
            var text = scalar.Text;
            if (text == "true" || text == "false" || text == "null")
                sb.Append(text);
            else if (IsIntegerText(text))
                sb.Append(text);
            else
                AppendString(sb, text);
            return;
        }
        AppendString(sb, scalar.Text);
    }

    private static bool IsIntegerText(string text) {
        if (text.Length == 0) return false;
        var start = text[0] == '-' ? 1 : 0;
        if (start >= text.Length) return false;
        for (var i = start; i < text.Length; i++) {
            if (text[i] < '0' || text[i] > '9') return false;
        }
        return true;
    }

    private static void AppendIndent(StringBuilder sb, int depth) {
        for (var i = 0; i < depth; i++)
            sb.Append("  ");
    }

    private static void AppendString(StringBuilder sb, string text) {
        sb.Append('"');
        foreach (var c in text) {
            switch (c) {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                        sb.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}
