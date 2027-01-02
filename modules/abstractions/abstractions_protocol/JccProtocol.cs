namespace JoinCode.Abstractions.Protocol;

/// <summary>
/// JCC 统一协议运行时模型 — 单个 exe 的自描述根（ADR 0271）。
/// <para>由构建期从 <c>resources/protocol/&lt;exe&gt;.yaml</c> 生成的内嵌 JSON 反序列化而来；
/// 所有对外出口（<c>--jcc-schema</c> / <c>--jcc-complete</c> / <c>--jcc-config</c> / <c>--jcc-object</c> / <c>--help</c>）
/// 都只从本模型投影，不另写第二份描述。</para>
/// </summary>
public sealed class JccProtocol {
    /// <summary>协议版本号（如 "1.1"）。</summary>
    public ProtocolVersion ProtocolVersion { get; init; }

    /// <summary>exe 元信息与能力声明。</summary>
    public ExeDescriptor Exe { get; init; } = new();

    /// <summary>命令树根节点（递归可迭代）。</summary>
    public CommandNode Root { get; init; } = new();

    /// <summary>配置空间（codingMap）。</summary>
    public CodingMap CodingMap { get; init; } = new();

    /// <summary>对象空间（registry）。</summary>
    public ObjectRegistry Registry { get; init; } = new();

    /// <summary>退出码目录（--help exit 与脚本判定的唯一真相）。</summary>
    public ExitCodeEntry[] ExitCodes { get; init; } = [];

    /// <summary>环境变量目录（JccEnvVar 枚举与 --help env 的唯一真相）。</summary>
    public EnvVarEntry[] EnvVars { get; init; } = [];

    /// <summary>补全策略（动态候选源白名单与默认超时）。</summary>
    public CompletionPolicy? Completion { get; init; }

    /// <summary>跨 exe 发现策略（本 exe 已知的同目录兄弟 exe 名单；P7）。</summary>
    public DiscoveryPolicy? Discovery { get; init; }

    /// <summary>
    /// 协议能力声明（2.0 wire 演化的可选扩展；1.1 省略或为空数组）。
    /// 向后兼容策略：只做加法可选字段；1.1 消费方忽略未知能力名与未知字段（ADR 0271 / TASK425 P16）。
    /// </summary>
    public string[] Capabilities { get; init; } = [];
}

/// <summary>跨 exe 发现策略 — 只列可发现的同目录 exe 名（不含路径）。</summary>
public sealed class DiscoveryPolicy {
    /// <summary>兄弟 exe 名称白名单（如 jcc-update / jcc-gh）。</summary>
    public string[] Exes { get; init; } = [];
}

/// <summary>补全策略 — 动态候选源只允许显式白名单内的可执行名。</summary>
public sealed class CompletionPolicy {
    /// <summary>允许执行的命令名白名单（basename，不含路径）。</summary>
    public string[] AllowedCommands { get; init; } = [];

    /// <summary>动态候选源默认超时毫秒数（JSON 名 defaultTimeoutMs）。</summary>
    [JsonPropertyName("defaultTimeoutMs")]
    public int DefaultCutoffMs { get; init; } = 2000;
}

/// <summary>退出码条目 — value 为进程退出码，summary 为含义。</summary>
public sealed class ExitCodeEntry {
    /// <summary>代码侧稳定标识（枚举成员名）。</summary>
    public string Id { get; init; } = "";

    /// <summary>数值退出码。</summary>
    public int Value { get; init; }

    /// <summary>一句话含义。</summary>
    public string Summary { get; init; } = "";

    /// <summary>帮助分类（如 退出码）。</summary>
    public string? Category { get; init; }
}

/// <summary>环境变量条目 — name 为变量全名，summary/category 仅参与帮助时存在。</summary>
public sealed class EnvVarEntry {
    /// <summary>代码侧稳定标识（枚举成员名）。</summary>
    public string Id { get; init; } = "";

    /// <summary>环境变量全名（如 JCC_VENDOR）。</summary>
    public string Name { get; init; } = "";

    /// <summary>一句话说明（可选）。</summary>
    public string? Summary { get; init; }

    /// <summary>帮助分类（可选；无分类的条目不进入 --help env）。</summary>
    public string? Category { get; init; }
}

/// <summary>exe 元信息 — 名称、版本、摘要与能力声明。</summary>
public sealed class ExeDescriptor {
    /// <summary>exe 名称（如 jcc）。</summary>
    public string Name { get; init; } = "";

    /// <summary>exe 版本（语义化版本）。</summary>
    public SemanticVersion Version { get; init; }

    /// <summary>一句话摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>能力声明（如 schema / config-read / config-write / object-create）。</summary>
    public string[] Capabilities { get; init; } = [];
}
