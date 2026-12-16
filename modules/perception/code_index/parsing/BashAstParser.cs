namespace JoinCode.CodeIndex.Ast;

/// <summary>
/// Bash AST 解析器 — 使用 TreeSitter.DotNet 解析 bash 命令
/// 对齐 TS ast.ts 的 parseForSecurity 功能
/// 语义检查和常量委托给 BashSemanticChecker / BashSecurityConstants / BashSafeWrapperStripper
/// </summary>
public sealed partial class BashAstParser : IDisposable {
    private readonly Language _language;
    private readonly Parser _parser;
    private readonly List<Tree> _trees = new();
    private int _disposed;

    /// <summary>
    /// 构造 BashAstParser — 初始化 TreeSitter bash 语言和解析器
    /// </summary>
    public BashAstParser() {
        _language = new Language("bash");
        _parser = new Parser(_language);
    }

    /// <summary>
    /// 尝试解析 bash 命令为 AST 根节点
    /// </summary>
    /// <param name="command">bash 命令字符串（超过 10000 字符直接失败）</param>
    /// <param name="root">AST 根节点</param>
    /// <returns>解析成功返回 true；空命令、超长或解析失败返回 false</returns>
    public bool TryParse(string command, [NotNullWhen(true)] out Node? root) {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);

        if (string.IsNullOrEmpty(command) || command.Length > 10_000) {
            root = null;
            return false;
        }

        try {
            var tree = _parser.Parse(command);
            if (tree is null) {
                root = null;
                return false;
            }
            _trees.Add(tree);
            root = tree.RootNode;
            return true;
        } catch {
            root = null;
            return false;
        }
    }

    /// <summary>
    /// 从 AST 根节点提取所有简单命令信息
    /// </summary>
    /// <param name="root">AST 根节点</param>
    /// <returns>简单命令信息列表</returns>
    public static List<BashSimpleCommandInfo> ExtractSimpleCommands(Node root) {
        var commands = new List<BashSimpleCommandInfo>();
        WalkForCommands(root, commands);
        return commands;
    }

    /// <summary>
    /// 安全解析 — 解析 bash 命令并提取简单命令用于安全检查
    /// </summary>
    /// <param name="command">bash 命令字符串</param>
    /// <returns>安全解析结果（Simple/ParseUnavailable/TooComplex）</returns>
    public BashAstSecurityResult ParseForSecurity(string command) {
        if (!TryParse(command, out var root))
            return new BashAstSecurityResult.ParseUnavailable("tree-sitter 解析失败");

        if (HasErrorNode(root))
            return new BashAstSecurityResult.TooComplex("AST 包含错误节点");

        var commands = ExtractSimpleCommands(root);
        if (commands.Count == 0)
            return new BashAstSecurityResult.TooComplex("无法提取任何命令");

        return new BashAstSecurityResult.Simple([.. commands]);
    }

    /// <summary>
    /// 语义检查 — 委托给 BashSemanticChecker 检查命令语义
    /// </summary>
    /// <param name="commands">简单命令数组</param>
    /// <returns>语义检查结果</returns>
    public static BashSemanticCheckResult CheckSemantics(BashSimpleCommandInfo[] commands)
        => BashSemanticChecker.CheckSemantics(commands);

    private static bool HasErrorNode(Node node) {
        var pending = new Stack<Node>();
        pending.Push(node);
        while (pending.Count > 0) {
            var current = pending.Pop();
            if (current.IsError || current.IsMissing) return true;
            foreach (var child in current.Children) pending.Push(child);
        }
        return false;
    }

    private static void WalkForCommands(Node node, List<BashSimpleCommandInfo> commands) {
        var pending = new Stack<Node>();
        pending.Push(node);
        while (pending.Count > 0) {
            var current = pending.Pop();
            switch (current.Type) {
                case "program":
                case "list":
                case "pipeline":
                case "subshell":
                case "compound_statement":
                case "if_command":
                case "while_command":
                case "for_command":
                case "case_command":
                case "function_definition": {
                    var children = current.Children;
                    for (var i = children.Count - 1; i >= 0; i--) pending.Push(children[i]);
                    break;
                }

                case "redirected_statement":
                ExtractRedirectedStatement(current, commands);
                break;

                case "command":
                case "declaration_command":
                var cmd = ExtractCommand(current);
                if (cmd is not null) commands.Add(cmd);
                break;
            }
        }
    }

    private static void ExtractRedirectedStatement(Node node, List<BashSimpleCommandInfo> commands) {
        BashSimpleCommandInfo? baseCmd = null;
        var redirects = new List<BashRedirectInfo>();

        foreach (var child in node.Children) {
            switch (child.Type) {
                case "command":
                case "declaration_command":
                baseCmd = ExtractCommand(child);
                break;

                case "file_redirect":
                var redirect = ExtractRedirect(child);
                if (redirect is not null) redirects.Add(redirect);
                break;

                default:
                WalkForCommands(child, commands);
                break;
            }
        }

        if (baseCmd is not null && redirects.Count > 0) {
            var mergedRedirects = baseCmd.Redirects.ToList();
            mergedRedirects.AddRange(redirects);
            baseCmd = baseCmd with { Redirects = [.. mergedRedirects] };
        }

        if (baseCmd is not null) commands.Add(baseCmd);
    }

    private static BashSimpleCommandInfo? ExtractCommand(Node commandNode) {
        var argv = new List<string>();
        var envVars = new List<BashEnvVarInfo>();
        var redirects = new List<BashRedirectInfo>();

        foreach (var child in commandNode.Children) {
            switch (child.Type) {
                case "variable_assignment":
                var eqIdx = child.Text.IndexOf('=');
                if (eqIdx > 0) {
                    envVars.Add(new BashEnvVarInfo(
                        child.Text[..eqIdx],
                        eqIdx + 1 < child.Text.Length ? child.Text[(eqIdx + 1)..] : ""));
                }
                break;

                case "command_name":
                argv.Add(StripQuotes(child.Text));
                break;

                case "word":
                case "string":
                case "raw_string":
                case "number":
                argv.Add(StripQuotes(child.Text));
                break;

                case "simple_expansion":
                case "expansion":
                case "command_substitution":
                case "arithmetic_expansion":
                argv.Add(child.Text);
                break;

                case "file_redirect":
                var redirect = ExtractRedirect(child);
                if (redirect is not null) redirects.Add(redirect);
                break;
            }
        }

        if (argv.Count == 0) return null;

        return new BashSimpleCommandInfo(
            [.. argv],
            [.. envVars],
            [.. redirects],
            commandNode.Text);
    }

    private static BashRedirectInfo? ExtractRedirect(Node redirectNode) {
        var children = redirectNode.Children;
        if (children.Count == 0) return null;

        var op = "";
        var target = "";
        var fd = -1;

        foreach (var child in children) {
            switch (child.Type) {
                case "file_descriptor":
                fd = int.TryParse(child.Text, out var f) ? f : -1;
                break;
                case ">":
                case ">>":
                case "<":
                case ">&":
                case "<&":
                case ">|":
                case "&>":
                case "&>>":
                op = child.Type;
                break;
                case "word":
                case "string":
                case "simple_expansion":
                target = child.Text;
                break;
            }
        }

        if (string.IsNullOrEmpty(op)) return null;

        return new BashRedirectInfo(op, target, fd >= 0 ? fd : null);
    }

    private static string StripQuotes(string text) {
        if (text.Length >= 2) {
            if ((text[0] == '"' && text[^1] == '"') ||
                (text[0] == '\'' && text[^1] == '\''))
                return text[1..^1];
        }
        return text;
    }

    /// <summary>
    /// 释放 TreeSitter 解析器和语言资源
    /// </summary>
    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        foreach (var t in _trees) t.Dispose();
        _parser.Dispose();
        _language.Dispose();
    }
}