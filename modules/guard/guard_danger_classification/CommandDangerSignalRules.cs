namespace Core.Security.DangerClassification;

/// <summary>有序危险信号规则 — 单条规则产出 Signal（带 RuleId 与 Level），由分类器按顺序执行。</summary>
internal interface IDangerSignalRule {
    /// <summary>规则唯一标识。</summary>
    string RuleId { get; }
    /// <summary>评估命令并产出危险信号。</summary>
    IEnumerable<CommandDangerClassifier.Signal> Evaluate(ShellCommand command, bool unknownCommandIsRisk);
}

/// <summary>直接命令名查表规则。</summary>
internal sealed class CommandNameSignalRule : IDangerSignalRule {
    /// <summary>规则标识。</summary>
    public string RuleId => "command-name";
    /// <summary>评估命令名查表。</summary>
    public IEnumerable<CommandDangerClassifier.Signal> Evaluate(ShellCommand command, bool unknownCommandIsRisk)
        => CommandDangerClassifier.ClassifyByCommandName(command, unknownCommandIsRisk: false);
}

/// <summary>参数级危险标志与危险路径规则。</summary>
internal sealed class ArgumentSignalRule : IDangerSignalRule {
    /// <summary>规则标识。</summary>
    public string RuleId => "argument-risk";
    /// <summary>评估参数风险。</summary>
    public IEnumerable<CommandDangerClassifier.Signal> Evaluate(ShellCommand command, bool unknownCommandIsRisk)
        => CommandDangerClassifier.ClassifyByArguments(command);
}

/// <summary>分位置危险组合规则。</summary>
internal sealed class CombinationSignalRule : IDangerSignalRule {
    /// <summary>规则标识。</summary>
    public string RuleId => "combination-risk";
    /// <summary>评估危险组合。</summary>
    public IEnumerable<CommandDangerClassifier.Signal> Evaluate(ShellCommand command, bool unknownCommandIsRisk)
        => CommandDangerClassifier.ClassifyByCombinations(command);
}

/// <summary>删除命令递归 + 强制组合启发式规则。</summary>
internal sealed class RecurseForceSignalRule : IDangerSignalRule {
    /// <summary>规则标识。</summary>
    public string RuleId => "recurse-force-heuristic";
    /// <summary>评估递归强制组合。</summary>
    public IEnumerable<CommandDangerClassifier.Signal> Evaluate(ShellCommand command, bool unknownCommandIsRisk)
        => CommandDangerClassifier.ClassifyByRecurseForce(command);
}

/// <summary>默认未知命令规则 — 始终排在链尾，未登记命令产出 Unknown（fail-closed）。</summary>
internal sealed class UnknownCommandSignalRule : IDangerSignalRule {
    /// <summary>规则标识。</summary>
    public string RuleId => "unknown-command-default";
    /// <summary>评估未登记命令默认未知信号。</summary>
    public IEnumerable<CommandDangerClassifier.Signal> Evaluate(ShellCommand command, bool unknownCommandIsRisk)
        => CommandDangerClassifier.ClassifyByUnknownCommand(command, unknownCommandIsRisk);
}