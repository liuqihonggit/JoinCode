namespace JoinCode.Abstractions.Protocol;

/// <summary>命令节点 — 递归描述一个子命令（含参数、约束、示例与子命令）。</summary>
public sealed class CommandNode {
    /// <summary>命令名。</summary>
    public string Name { get; init; } = "";

    /// <summary>一句话摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>可选长描述。</summary>
    public string? Description { get; init; }

    /// <summary>代码侧稳定标识（子命令枚举成员名，如 RemoteControl）。</summary>
    public string? Id { get; init; }

    /// <summary>帮助分类（如 自省 / MCP 工具）。</summary>
    public string? Category { get; init; }

    /// <summary>命令是否自行处理 --help。</summary>
    public bool? SelfHelp { get; init; }

    /// <summary>是否已废弃。</summary>
    public bool? Deprecated { get; init; }

    /// <summary>命令别名（生成枚举成员与帮助别名条目）。</summary>
    public CommandAlias[] Aliases { get; init; } = [];

    /// <summary>本命令的参数列表。</summary>
    public Parameter[] Parameters { get; init; } = [];

    /// <summary>子命令（递归）。</summary>
    public CommandNode[] SubCommands { get; init; } = [];

    /// <summary>参数约束。</summary>
    public Constraint[] Constraints { get; init; } = [];

    /// <summary>完整调用示例（每个命令至少一个）。</summary>
    public Example[] Examples { get; init; } = [];
}

/// <summary>命令参数描述。</summary>
public sealed class Parameter {
    /// <summary>参数名（如 --env）。</summary>
    public string Name { get; init; } = "";

    /// <summary>短名（如 -e）。</summary>
    public string? ShortName { get; init; }

    /// <summary>代码侧稳定标识（CLI 生成器据此产出枚举成员名，如 PromptFile）。</summary>
    public string? Id { get; init; }

    /// <summary>取值类型。</summary>
    public ProtocolValueType Type { get; init; }

    /// <summary>是否必填。</summary>
    public bool Required { get; init; }

    /// <summary>是否可重复出现。</summary>
    public bool Repeatable { get; init; }

    /// <summary>默认值文本。</summary>
    public string? DefaultValue { get; init; }

    /// <summary>枚举取值（type = Enum 时必填，全小写）。</summary>
    public string[] EnumValues { get; init; } = [];

    /// <summary>一句话摘要。</summary>
    public string Summary { get; init; } = "";

    /// <summary>可选长描述。</summary>
    public string? Description { get; init; }

    /// <summary>动态候选源（补全时由运行时命令产出候选）。</summary>
    public DynamicSource? DynamicSource { get; init; }

    /// <summary>是否接收 objectId（type = ObjectRef）。</summary>
    public bool IsObjectRef { get; init; }

    /// <summary>ObjectRef 指向的 registry 类型 id。</summary>
    public RegistryTypeId? ObjectTypeId { get; init; }

    /// <summary>帮助文本分类（如 基础/输出/权限）。</summary>
    public string? Category { get; init; }

    /// <summary>风险级别（read / write / dangerous）。</summary>
    public string? RiskLevel { get; init; }

    /// <summary>该选项同步到的环境变量名（JSON 名 envVar）。</summary>
    [JsonPropertyName("envVar")]
    public string? EnvironmentBinding { get; init; }

    /// <summary>单条用法示例（如 jcc -p "hello"）。</summary>
    public string? Example { get; init; }

    /// <summary>别名指向的目标参数长名（如 --no-confirm）。</summary>
    public string? AliasOf { get; init; }

    /// <summary>别名展开时写入目标参数的固定值（如 bypass）。</summary>
    public string? AliasValue { get; init; }

    /// <summary>是否为否定式开关（--no-xxx）。</summary>
    public bool? IsNegation { get; init; }

    /// <summary>是否由协议入口提前拦截、不进入常规参数解析器。</summary>
    public bool? Early { get; init; }

    /// <summary>与本参数双向关联的配置 key（必须在 codingMap.entries 声明）。</summary>
    public string[] RelatedConfigKeys { get; init; } = [];
}

/// <summary>动态候选源 — 参数候选值来自一条运行时命令的输出。</summary>
public sealed class DynamicSource {
    /// <summary>要执行的命令（仅允许协议显式声明的来源）。JSON 名 command。</summary>
    [JsonPropertyName("command")]
    public string Runner { get; init; } = "";

    /// <summary>命令参数。</summary>
    public string[] Args { get; init; } = [];

    /// <summary>输出解析方式。</summary>
    public DynamicParser Parser { get; init; }

    /// <summary>超时毫秒数（超时降级为空候选）。JSON 名 timeoutMs。</summary>
    [JsonPropertyName("timeoutMs")]
    public int CutoffMs { get; init; }

    /// <summary>parser = objectIds 时指向的 registry 类型 id。</summary>
    public RegistryTypeId? ObjectTypeId { get; init; }
}

/// <summary>参数约束 — 互斥 / 依赖 / 至少其一。</summary>
public sealed class Constraint {
    /// <summary>约束种类。</summary>
    public ConstraintKind Kind { get; init; }

    /// <summary>参与约束的参数名（只能引用本命令声明的参数）。</summary>
    public string[] Parameters { get; init; } = [];
}

/// <summary>命令别名 — 主命令的等价入口（生成枚举成员与帮助别名）。</summary>
public sealed class CommandAlias {
    /// <summary>代码侧稳定标识（枚举成员名，如 Rc）。</summary>
    public string Id { get; init; } = "";

    /// <summary>别名文本（如 rc）。</summary>
    public string Name { get; init; } = "";

    /// <summary>一句话摘要。</summary>
    public string Summary { get; init; } = "";
}

/// <summary>完整调用示例。</summary>
public sealed class Example {
    /// <summary>示例说明。</summary>
    public string Description { get; init; } = "";

    /// <summary>完整命令行文本。</summary>
    public CommandLine CommandLine { get; init; }
}
