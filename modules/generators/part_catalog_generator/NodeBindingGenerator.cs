using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace PartCatalog.Generator;

/// <summary>
/// 节点绑定生成器 — 把 <c>resources/composition/nodes/*.yaml</c> 的「consumer:node → 实现」绑定
/// 编成静态工厂目录（<c>KeyValuePair&lt;string, Func&lt;IServiceProvider, object&gt;&gt;</c>）。
/// <para>
/// ADR 0178 D2/D4：装配层此前把节点实现写在 <c>BuildLocalNodeFactories()</c> 的 200 行 lambda 里，
/// profile 与本文件是两份手写真相 —— 删一个节点要改两处 C#/YAML，漏改只会在运行期被门禁发现。
/// 改成「绑定在 YAML、代码由生成器产出」后，增删节点只动 YAML。
/// </para>
/// <para>
/// 只在 <c>assembly:</c> 与当前编译程序集一致时产出：绑定表达式里的类型必须在该程序集的编译闭包里，
/// 否则生成代码会 CS0246。函数体按原样搬运（不做类型解析），因此拼错类型名是编译错误而不是运行期空指针。
/// </para>
/// </summary>
[Generator]
public sealed class NodeBindingGenerator : IIncrementalGenerator {
    private const string BindingMarker = "/resources/composition/nodes/";

    private static readonly DiagnosticDescriptor MissingBindingRule = new(
        "JCC4026",
        "节点绑定条目缺少 type/factory",
        "绑定条目 '{0}' 必须且只能声明 type:（DI 解析）或 factory:（参数化工厂）之一。",
        "PartCatalog",
        DiagnosticSeverity.Error,
        true,
        "两种绑定语义不同 (GetRequiredService vs new Factory().Create), 二选一才可判定.");

    private static readonly DiagnosticDescriptor DuplicateBindingRule = new(
        "JCC4027",
        "节点绑定键重复",
        "节点绑定键 '{0}' 在多个绑定文件里重复（{1}）。同一 consumer:nodeId 只能有一个绑定。",
        "PartCatalog",
        DiagnosticSeverity.Error,
        true,
        "重复绑定会让装配结果取决于文件读取顺序.");

    private static readonly DiagnosticDescriptor UnknownConsumerRule = new(
        "JCC4028",
        "节点零件所属消费点未在 root.yaml 登记",
        "绑定键 '{0}' 的消费点未在 resources/composition/root.yaml 的 consumers: 段登记。",
        "PartCatalog",
        DiagnosticSeverity.Error,
        true,
        "契约映射是「声明 ↔ 目录 ↔ 实现」三方比对的判据.");

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context) {
        var bindings = context.AdditionalTextsProvider
            .Where(static file => file.Path.Replace('\\', '/').Contains(BindingMarker, StringComparison.OrdinalIgnoreCase)
                                  && file.Path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => (Path: file.Path.Replace('\\', '/'), Text: file.GetText(ct)?.ToString() ?? string.Empty))
            .Collect();

        var manifests = context.AdditionalTextsProvider
            .Where(static file => string.Equals(Path.GetFileName(file.Path), "root.yaml", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => file.GetText(ct)?.ToString() ?? string.Empty)
            .Collect();

        var source = context.CompilationProvider.Combine(bindings).Combine(manifests);

        context.RegisterSourceOutput(source, static (ctx, payload) => {
            var ((compilation, files), manifests) = payload;
            Emit(ctx, compilation, files, manifests);
        });
    }

    private static void Emit(
        SourceProductionContext context,
        Compilation compilation,
        ImmutableArray<(string Path, string Text)> files,
        ImmutableArray<string> manifests) {
        if (files.IsDefaultOrEmpty) return;

        var contracts = PartManifestReader.ParseConsumerContracts(manifests);
        var currentAssembly = compilation.AssemblyName ?? "CurrentAssembly";
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        var entries = new List<BindingEntry>();

        foreach (var (path, text) in files.OrderBy(static f => f.Path, StringComparer.Ordinal)) {
            var header = BindingFileHeader.Parse(text);
            var fileName = Path.GetFileName(path);
            foreach (var part in header.Parts) {
                if (string.IsNullOrWhiteSpace(part.Key)) {
                    context.ReportDiagnostic(Diagnostic.Create(MissingBindingRule, part.Location, fileName));
                    continue;
                }
                if ((part.Type is null) == (part.Factory is null)) {
                    context.ReportDiagnostic(Diagnostic.Create(MissingBindingRule, part.Location, part.Key));
                    continue;
                }
                if (seen.TryGetValue(part.Key, out var previousFile)) {
                    context.ReportDiagnostic(Diagnostic.Create(DuplicateBindingRule, part.Location, part.Key, $"{previousFile} / {fileName}"));
                    continue;
                }
                seen[part.Key] = fileName;

                var consumer = part.Key.Split(':')[0];
                if (contracts.Count > 0 && !contracts.ContainsKey(consumer)) {
                    context.ReportDiagnostic(Diagnostic.Create(UnknownConsumerRule, part.Location, part.Key));
                    continue;
                }

                if (!string.Equals(header.Assembly, currentAssembly, StringComparison.Ordinal)) continue;
                entries.Add(new BindingEntry(part.Key, header.Namespace, part.Type, part.Factory, fileName, consumer));
            }
        }

        if (entries.Count == 0) return;

        foreach (var group in entries.GroupBy(static e => e.Namespace, StringComparer.Ordinal)) {
            context.AddSource(
                $"NodeBindings_{Sanitize(currentAssembly)}_{Sanitize(group.Key)}.g.cs",
                SourceText.From(Render(currentAssembly, group.Key, group.ToList(), contracts), Encoding.UTF8));
        }
    }

    private static string Render(string assembly, string ns, List<BindingEntry> entries, Dictionary<string, string> contracts) {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine($"namespace {ns} {{");
        sb.AppendLine("    /// <summary>");
        sb.AppendLine($"    /// {assembly} 程序集的节点绑定目录（由源码生成器 NodeBindingGenerator 从 resources/composition/nodes/*.yaml 生成）。");
        sb.AppendLine("    /// 静态清单：无反射、无运行期扫描，AOT 友好。");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    internal static class NodeBindingCatalog_{Sanitize(assembly)} {{");
        sb.AppendLine("        /// <summary>绑定键 → 工厂委托（键为 consumer:nodeId）。</summary>");
        sb.AppendLine("        /// <returns>工厂序列。</returns>");
        sb.AppendLine("        internal static global::System.Collections.Generic.IEnumerable<global::System.Collections.Generic.KeyValuePair<string, global::System.Func<global::System.IServiceProvider, object>>> CreateFactories() {");

        foreach (var entry in entries) {
            var body = entry.Type is not null
                ? $"static sp => sp.GetRequiredService<{entry.Type}>()"
                : $"static sp => new {entry.Factory}().Create(sp)";
            sb.AppendLine($"            yield return new global::System.Collections.Generic.KeyValuePair<string, global::System.Func<global::System.IServiceProvider, object>>(\"{Escape(entry.Key)}\", {body});");
        }

        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        /// <summary>绑定键 → 零件描述符（供零件目录与门禁比对）。</summary>");
        sb.AppendLine("        /// <returns>描述符只读列表。</returns>");
        sb.AppendLine("        internal static global::System.Collections.Generic.IReadOnlyList<global::JoinCode.Abstractions.Parts.PartDescriptor> Create() {");
        sb.AppendLine("            return new global::JoinCode.Abstractions.Parts.PartDescriptor[] {");

        foreach (var entry in entries) {
            var type = entry.Type ?? entry.Factory!;
            var contract = contracts.TryGetValue(entry.Consumer, out var value) ? value : "middleware";
            var kind = KindOf(contract);
            var nodeId = entry.Key.Contains(":") ? entry.Key.Substring(entry.Key.IndexOf(':') + 1) : entry.Key;
            sb.Append("                new global::JoinCode.Abstractions.Parts.PartDescriptor(");
            sb.Append($"\"{Escape(entry.Key)}\", ");
            sb.Append($"global::JoinCode.Abstractions.Parts.PartKind.{kind}, ");
            sb.Append($"\"{Escape(contract)}\", ");
            sb.Append($"typeof({type}), ");
            sb.Append("global::JoinCode.Abstractions.Attributes.ServiceLifetime.Singleton, ");
            sb.Append($"\"{Escape(assembly)}\", ");
            sb.Append($"\"{Escape(entry.File)}\", ");
            sb.Append($"\"{Escape(entry.Consumer)}\", ");
            sb.Append($"\"{Escape(nodeId)}\"),");
            sb.AppendLine();
        }

        sb.AppendLine("            };");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string KindOf(string contract) => contract switch {
        "middleware" => "Middleware",
        "guard" => "Guard",
        "provider" => "Provider",
        "role" => "Role",
        "capability" => "Capability",
        "command-group" => "CommandGroup",
        "service" => "Service",
        _ => "Leaf"
    };

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Sanitize(string value) {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value) sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        return sb.ToString();
    }

    private sealed class BindingEntry {
        public string Key { get; }
        public string Namespace { get; }
        public string? Type { get; }
        public string? Factory { get; }
        public string File { get; }
        public string Consumer { get; }

        public BindingEntry(string key, string ns, string? type, string? factory, string file, string consumer) {
            Key = key;
            Namespace = ns;
            Type = type;
            Factory = factory;
            File = file;
            Consumer = consumer;
        }
    }

    private sealed class BindingPart {
        public string Key { get; set; } = "";
        public string? Type { get; set; }
        public string? Factory { get; set; }
        public Location Location { get; set; } = Location.None;
    }

    private sealed class BindingFileHeader {
        public string Namespace { get; private set; } = "Core.DependencyInjection";
        public string Assembly { get; private set; } = "";
        public List<BindingPart> Parts { get; } = new();

        /// <summary>
        /// 解析绑定文件（严格子集：<c>namespace:</c>/<c>assembly:</c>/<c>parts:</c> + 每项 <c>- key:</c> 后跟
        /// <c>type:</c> 或 <c>factory:</c>）。缩进写错会解析成空条目，被 JCC4026 当场指出。
        /// </summary>
        public static BindingFileHeader Parse(string text) {
            var header = new BindingFileHeader();
            BindingPart? current = null;
            var inParts = false;
            var lineNumber = 0;

            foreach (var rawLine in text.Split('\n')) {
                lineNumber++;
                var line = rawLine.TrimEnd('\r');
                if (line.Length == 0 || line.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;

                if (!line.StartsWith(" ", StringComparison.Ordinal)) {
                    var colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    var key = line.Substring(0, colon).Trim();
                    var value = line.Substring(colon + 1).Trim();
                    if (key == "namespace" && value.Length > 0) header.Namespace = value;
                    else if (key == "assembly" && value.Length > 0) header.Assembly = value;
                    else if (key == "parts") inParts = true;
                    continue;
                }

                if (!inParts) continue;
                var trimmed = line.TrimStart();

                if (trimmed.StartsWith("- ", StringComparison.Ordinal)) {
                    current = new BindingPart { Location = Location.None };
                    header.Parts.Add(current);
                    Assign(current, trimmed.Substring(2));
                    continue;
                }

                if (current is not null) Assign(current, trimmed);
            }

            header.Parts.RemoveAll(static p => p.Key.Length == 0 && p.Type is null && p.Factory is null);
            return header;

            static void Assign(BindingPart part, string text) {
                var colon = text.IndexOf(':');
                if (colon <= 0) return;
                var key = text.Substring(0, colon).Trim();
                var value = text.Substring(colon + 1).Trim();
                if (value.Length == 0) return;
                switch (key) {
                    case "key": part.Key = value; break;
                    case "type": part.Type = value; break;
                    case "factory": part.Factory = value; break;
                }
            }
        }
    }
}
