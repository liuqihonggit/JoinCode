using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace PartCatalog.Generator;

/// <summary>
/// 装配根清单读取器 — 解析 <c>resources/composition/root.yaml</c> 的 <c>consumers:</c> 段。
/// <para>
/// 刻意不用完整 YAML 解析器：本工程是 netstandard2.0 分析器，引 YAML 库会把依赖塞进每个编译单元。
/// 此处只认「<c>consumers:</c> 顶格 + 缩进 key: value」这一种写法；缩进写错会解析成 0 条，
/// 从而被 JCC4020 当场发现，不会静默降级。
/// </para>
/// </summary>
internal static class PartManifestReader {
    /// <summary>consumerId → 契约字符串（middleware/guard/provider/role/capability/command-group）。</summary>
    internal static Dictionary<string, string> ParseConsumerContracts(ImmutableArray<string> manifests) {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (manifests.IsDefaultOrEmpty) return result;

        foreach (var text in manifests) {
            var inConsumers = false;
            foreach (var rawLine in text.Split('\n')) {
                var line = rawLine.TrimEnd('\r');
                if (line.Length == 0 || line.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;

                if (line[0] != ' ' && line[0] != '\t' && line[0] != '-') {
                    inConsumers = line.StartsWith("consumers:", StringComparison.Ordinal);
                    continue;
                }
                if (!inConsumers) continue;

                var separator = line.IndexOf(':');
                if (separator <= 0) continue;
                var key = line.Substring(0, separator).Trim();
                var value = line.Substring(separator + 1).Trim();
                if (key.Length == 0 || value.Length == 0) continue;
                result[key] = value;
            }
        }

        return result;
    }
}
