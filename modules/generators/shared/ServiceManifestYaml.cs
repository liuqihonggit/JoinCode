/// <summary>
/// 生成器共享的「服务装配清单」解析器 — 从 <c>resources/composition/services/*.yaml</c> 读 <c>parts[]</c>。
/// <para>
/// ADR 0180：装配关系以 YAML 为唯一真相，条目携带 <c>type:</c>（实现类型全限定名）与可选 <c>lifetime:</c>。
/// 源码生成器据此产出 DI 注册与零件目录，代码里不再需要任何装配特性。
/// </para>
/// <para>
/// 刻意不引 YamlDotNet：生成器是 netstandard2.0，额外依赖会被塞进每个消费工程的编译。
/// 只认本项目约定的形状（顶格 <c>parts:</c> + <c>- id:</c> 后跟缩进字段）；
/// 未知字段静默忽略，严格校验由运行期 <c>ServicePartsLoader</c> 负责（它对未知字段 fail-closed）。
/// </para>
/// </summary>
public static class ServiceManifestYaml {
    /// <summary>一条服务装配条目。</summary>
    public sealed class Part {
        /// <summary>零件 ID，形如 <c>service/{接口短名}</c> 或 <c>service/{实现短名}</c>（后台服务）。</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>实现类型全限定名；未声明时该条不产生注册（只留在 YAML 里供人阅读）。</summary>
        public string? Type { get; set; }

        /// <summary>
        /// 静态工厂零件全名（<c>Type.Method</c>），返回服务类型；参数可为 <see cref="IServiceProvider"/>，
        /// 也可为任意可由 DI 解析的类型（生成器逐个发 <c>GetRequiredService&lt;T&gt;()</c>，ADR 0183）。
        /// <para>ADR 0182：YAML 声明组装，C# 只提供工厂零件；与 <see cref="Type"/> / <see cref="Instance"/> 互斥。</para>
        /// </summary>
        public string? Factory { get; set; }

        /// <summary>
        /// 静态实例零件全名（<c>Type.Member</c>，静态字段或属性）。
        /// <para>与 <see cref="Type"/> / <see cref="Factory"/> 互斥。</para>
        /// </summary>
        public string? Instance { get; set; }

        /// <summary>
        /// 环境切换键（<c>JccEnvVar</c> 的成员名，如 <c>FileSystemMode</c>）。
        /// <para>ADR 0184：与 <see cref="Type"/> / <see cref="Factory"/> / <see cref="Instance"/> 互斥。</para>
        /// </summary>
        public string? EnvSwitch { get; set; }

        /// <summary>环境切换的命中值（忽略大小写比较，如 <c>InMemory</c>）。</summary>
        public string? EnvValue { get; set; }

        /// <summary>命中时的工厂零件全名（写法同 <see cref="Factory"/>）。</summary>
        public string? WhenMatch { get; set; }

        /// <summary>
        /// 未命中时的工厂零件全名；为 <see langword="null"/> 表示未命中不注册（由同 id 的 <c>type:</c> 条目兜底）。
        /// </summary>
        public string? WhenMiss { get; set; }

        /// <summary>生命周期（<c>singleton</c> / <c>scoped</c> / <c>transient</c>）；未声明时为 <see langword="null"/>。</summary>
        public string? Lifetime { get; set; }

        /// <summary>
        /// 显式服务类型全限定名（<c>service:</c>）；未声明时按 <see cref="Id"/> 的短名从实现类型推导。
        /// <para>仅用于「同一实现向多个同名接口注册」等无法从 ID 唯一判定的场合。</para>
        /// </summary>
        public string? Service { get; set; }

        /// <summary>
        /// 场景标签（<c>scenarios: [bridge-minimal]</c>），用于给最小容器按场景取清单子集。
        /// <para>空集合表示该条目属于完整宿主装配；非空表示同时属于列出的场景装配。</para>
        /// </summary>
        public List<string> Scenarios { get; } = new List<string>();

        /// <summary>来源文件名（诊断与目录展示用）。</summary>
        public string FileName { get; set; } = string.Empty;
    }

    /// <summary>解析一份服务清单文本。</summary>
    /// <param name="text">YAML 文本。</param>
    /// <param name="fileName">来源文件名（写入 <see cref="Part.FileName"/>）。</param>
    /// <returns>条目列表（含未写 <c>type:</c> 的条目，由调用方决定是否使用）。</returns>
    public static List<Part> Parse(string text, string fileName) {
        var parts = new List<Part>();
        if (string.IsNullOrEmpty(text)) return parts;

        Part? current = null;
        var inParts = false;

        foreach (var rawLine in text.Split('\n')) {
            var line = rawLine.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal)) continue;

            if (!line.StartsWith(" ", StringComparison.Ordinal)) {
                inParts = line.StartsWith("parts:", StringComparison.Ordinal);
                current = null;
                continue;
            }

            if (!inParts) continue;

            if (trimmed.StartsWith("- ", StringComparison.Ordinal)) {
                current = new Part { FileName = fileName };
                parts.Add(current);
                Assign(current, trimmed.Substring(2));
                continue;
            }

            if (current is not null) Assign(current, trimmed);
        }

        return parts;

        static void Assign(Part part, string text) {
            var colon = text.IndexOf(':');
            if (colon <= 0) return;
            var key = text.Substring(0, colon).Trim();
            var value = text.Substring(colon + 1).Trim().Trim('"');
            if (value.Length == 0) return;
            switch (key) {
                case "id": part.Id = value; break;
                case "type": part.Type = value; break;
                case "factory": part.Factory = value; break;
                case "instance": part.Instance = value; break;
                case "envSwitch": part.EnvSwitch = value; break;
                case "envValue": part.EnvValue = value; break;
                case "whenMatch": part.WhenMatch = value; break;
                case "whenMiss": part.WhenMiss = value; break;
                case "lifetime": part.Lifetime = value; break;
                case "service": part.Service = value; break;
                case "scenarios":
                    foreach (var scenario in value.Trim('[', ']').Split(',')) {
                        var name = scenario.Trim();
                        if (name.Length > 0) part.Scenarios.Add(name);
                    }
                    break;
            }
        }
    }
}
