namespace JccProtocol.Generator;

/// <summary>一个被纳入编译的 jcc.yaml 及其原文。</summary>
internal sealed class ProtocolInput {
    public ProtocolInput(string source, string text) {
        Source = source;
        Text = text;
    }

    public string Source { get; }
    public string Text { get; }
}

/// <summary>
/// JCC 统一协议源码生成器（ADR 0271）— 编译期读取 AdditionalFiles 里的 <c>jcc.yaml</c>，
/// 校验通过后生成内嵌协议 JSON（<c>JccProtocolDocument.ProtocolText</c>）；校验失败报 JCCP001..JCCP011 编译错误。
/// 运行时零 YAML 解析、零反射。
/// </summary>
[Generator]
public sealed partial class JccProtocolGenerator : IIncrementalGenerator {
    private static readonly DiagnosticDescriptor SyntaxError = new(
        "JCCP001", "jcc.yaml 语法错误", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor MissingField = new(
        "JCCP002", "jcc.yaml 缺少必填字段", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor BadField = new(
        "JCCP003", "jcc.yaml 字段非法", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor MissingExample = new(
        "JCCP004", "命令缺少 example", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor BadEnumValue = new(
        "JCCP005", "jcc.yaml 枚举或取值非法", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor UnknownObjectType = new(
        "JCCP006", "ObjectRef 类型未声明", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor AnchorForbidden = new(
        "JCCP007", "禁止 YAML anchor/alias", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor DuplicateName = new(
        "JCCP008", "jcc.yaml 名称重复", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor ConstraintTargetMissing = new(
        "JCCP009", "约束引用未声明参数", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor BindingTargetFormat = new(
        "JCCP010", "binding 格式非法", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor BindingTargetMissing = new(
        "JCCP011", "binding 目标不存在或类型不兼容", "{0}", "JCC.Protocol", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context) {
        var inputs = context.AdditionalTextsProvider
            .Where(static file => IsProtocolFile(file.Path))
            .Select(static (file, cancellationToken) => new ProtocolInput(file.Path, file.GetText(cancellationToken)?.ToString() ?? string.Empty))
            .Collect();

        var target = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
                provider.GlobalOptions.TryGetValue("build_property.JccProtocolEnumTarget", out var value) ? value : string.Empty);

        var compilation = context.CompilationProvider;
        context.RegisterSourceOutput(inputs.Combine(target).Combine(compilation),
            static (spc, pair) => EmitFor(spc, pair.Left.Left, pair.Left.Right, pair.Right));
    }

    private static bool IsProtocolFile(string sourceFile) {
        var fileName = Path.GetFileName(sourceFile);
        if (string.Equals(fileName, "jcc.yaml", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.Equals(Path.GetExtension(fileName), ".yaml", StringComparison.OrdinalIgnoreCase))
            return false;
        var directory = Path.GetFileName(Path.GetDirectoryName(sourceFile));
        return string.Equals(directory, "protocol", StringComparison.OrdinalIgnoreCase);
    }

    private static void EmitFor(SourceProductionContext spc, ImmutableArray<ProtocolInput> files, string target, Compilation roslynCompilation) {
        if (files.IsDefaultOrEmpty)
            return;
        for (var i = 1; i < files.Length; i++) {
            spc.ReportDiagnostic(Diagnostic.Create(
                DuplicateName, At(files[i].Source, 1), "同一编译内只能有一个 jcc.yaml：" + files[i].Source));
        }
        var file = files[0];
        var compilation = ProtocolCompiler.Compile(file.Text);
        foreach (var diagnostic in compilation.Diagnostics) {
            spc.ReportDiagnostic(Diagnostic.Create(
                ForCode(diagnostic.Code), At(file.Source, diagnostic.Line), diagnostic.Message));
        }
        ValidateBindings(spc, roslynCompilation, file.Source, compilation);
        if (compilation.Wire == null)
            return;
        if (!string.IsNullOrEmpty(target)) {
            EmitEnumTarget(spc, compilation, file.Text, target);
            return;
        }
        spc.AddSource("JccProtocolDocument.g.cs", SourceText.From(BuildSource(compilation.Wire, compilation.BindingTargets), Encoding.UTF8));
    }

    /// <summary>
    /// Roslyn 符号校验绑定目标：类型存在、成员存在、成员类型与协议取值类型兼容。
    /// 轻量编译（未引用完整配置程序集）解析不到类型时跳过存在性校验，由引用全量配置图的宿主编译复核。
    /// </summary>
    private static void ValidateBindings(SourceProductionContext spc, Compilation compilation, string source, ProtocolCompilation result) {
        foreach (var target in result.BindingTargets) {
            if (!ProtocolCompiler.TryParseBinding(target.Binding, out var metadataName, out var memberName))
                continue;
            var typeSymbol = compilation.GetTypeByMetadataName(metadataName);
            if (typeSymbol is null)
                continue;
            ISymbol? member = null;
            foreach (var candidate in typeSymbol.GetMembers(memberName)) {
                if (candidate is IPropertySymbol or IFieldSymbol) {
                    member = candidate;
                    break;
                }
            }
            if (member is null) {
                spc.ReportDiagnostic(Diagnostic.Create(BindingTargetMissing, At(source, target.Line),
                    target.Key + ": binding 指向的属性/成员不存在: " + target.Binding));
                continue;
            }
            var memberType = member switch {
                IPropertySymbol p => p.Type,
                IFieldSymbol f => f.Type,
                _ => null,
            };
            if (memberType is not null && !IsCompatible(target.ValueShape, memberType)) {
                spc.ReportDiagnostic(Diagnostic.Create(BindingTargetMissing, At(source, target.Line),
                    target.Key + ": binding 成员类型 " + memberType.ToDisplayString() + " 与协议类型 " + target.ValueShape + " 不兼容: " + target.Binding));
            }
        }
    }

    private static bool IsCompatible(string valueShape, ITypeSymbol memberType) {
        switch (valueShape) {
            case "String":
                return memberType.SpecialType == SpecialType.System_String;
            case "Int":
                return memberType.SpecialType == SpecialType.System_Int32;
            case "Bool":
                return memberType.SpecialType == SpecialType.System_Boolean;
            case "Float":
                return memberType.SpecialType is SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_Decimal;
            case "Enum":
                return memberType.TypeKind == TypeKind.Enum || memberType.SpecialType == SpecialType.System_String;
            case "ObjectRef":
                return true;
            default:
                return true;
        }
    }

    private static string BuildSource(string wire, List<BindingTarget> bindings) {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("using System.Collections.Frozen;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine();
        sb.AppendLine("namespace JoinCode.Abstractions.Protocol;");
        sb.AppendLine();
        sb.AppendLine("/// <summary>构建期从 jcc.yaml 生成的协议内嵌 JSON（ADR 0271）— 勿手工编辑。</summary>");
        sb.AppendLine("internal static class JccProtocolDocument {");
        sb.AppendLine("    /// <summary>协议 JSON 原文（camelCase，字段顺序与 YAML 一致）。</summary>");
        sb.Append("    public const string ProtocolText = ");
        sb.Append(SymbolDisplay.FormatLiteral(wire, true));
        sb.AppendLine(";");
        sb.AppendLine("}");
        sb.AppendLine();
        AppendBindingMap(sb, bindings);
        return sb.ToString();
    }

    private static void AppendBindingMap(StringBuilder sb, List<BindingTarget> bindings) {
        sb.AppendLine("/// <summary>配置 key → C# 绑定目标（类型元数据名.成员名）的编译期常量表（零反射，ADR 0271 / P15a）。</summary>");
        sb.AppendLine("internal static class JccProtocolBindingMap {");
        sb.AppendLine("    private static readonly FrozenDictionary<string, string> __bindings = new Dictionary<string, string> {");
        foreach (var target in bindings) {
            sb.Append("        [").Append(SymbolDisplay.FormatLiteral(target.Key, true)).Append("] = ")
                .Append(SymbolDisplay.FormatLiteral(target.Binding, true)).AppendLine(",");
        }
        sb.AppendLine("    }.ToFrozenDictionary(StringComparer.Ordinal);");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>取配置 key 的绑定目标；无绑定返回 null。</summary>");
        sb.AppendLine("    public static string? TryGetBinding(string key) =>");
        sb.AppendLine("        __bindings.TryGetValue(key, out var target) ? target : null;");
        sb.AppendLine("}");
    }

    private static DiagnosticDescriptor ForCode(string code) {
        switch (code) {
            case "JCCP001": return SyntaxError;
            case "JCCP002": return MissingField;
            case "JCCP003": return BadField;
            case "JCCP004": return MissingExample;
            case "JCCP005": return BadEnumValue;
            case "JCCP006": return UnknownObjectType;
            case "JCCP007": return AnchorForbidden;
            case "JCCP008": return DuplicateName;
            case "JCCP010": return BindingTargetFormat;
            case "JCCP011": return BindingTargetMissing;
            default: return ConstraintTargetMissing;
        }
    }

    private static Location At(string source, int line) {
        var zeroBased = line > 0 ? line - 1 : 0;
        var position = new LinePosition(zeroBased, 0);
        return Location.Create(source, new TextSpan(0, 0), new LinePositionSpan(position, position));
    }
}
