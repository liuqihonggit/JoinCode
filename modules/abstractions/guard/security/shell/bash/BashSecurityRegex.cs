namespace JoinCode.Abstractions.Security.Shell;

public static partial class BashSecurityRegex {
    [GeneratedRegex(@"^\d+(\.\d+)?[smhd]?$")]
    public static partial Regex DurationRegex();

    [GeneratedRegex(@"^-?\d+$")]
    public static partial Regex NiceNumRegex();

    [GeneratedRegex(@"^-\d+$")]
    public static partial Regex NiceLegacyRegex();

    [GeneratedRegex(@"^-[oei]$")]
    public static partial Regex StdbufShortSepRegex();

    [GeneratedRegex(@"^-[oei][0Ll]$")]
    public static partial Regex StdbufShortFusedRegex();

    [GeneratedRegex(@"^--(?:output|error|input)=[0Ll]$")]
    public static partial Regex StdbufLongRegex();

    [GeneratedRegex(@"\bsystem\s*\(")]
    public static partial Regex JqSystemRegex();

    [GeneratedRegex(@"^(?:-[fL](?:$|[^A-Za-z])|--(?:from-file|rawfile|slurpfile|library-path)(?:$|=))")]
    public static partial Regex JqDangerousFlagsRegex();

    [GeneratedRegex(@"/proc/\S+/environ")]
    public static partial Regex ProcEnvironRegex();

    [GeneratedRegex(@"\n\s*#")]
    public static partial Regex NewlineHashRegex();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    public static partial Regex ValidVarNameRegex();

    [GeneratedRegex(@"\$\{[A-Za-z_][A-Za-z0-9_]*\}")]
    public static partial Regex Ps4VarRefRegex();

    [GeneratedRegex(@"^[A-Za-z0-9 _+:.=/\[\]-]*$")]
    public static partial Regex Ps4SafeCharsetRegex();

    [GeneratedRegex(@"[\s*$?[\]{}<>~`'""\\|&;()#!]")]
    public static partial Regex BareVarUnsafeRegex();

    [GeneratedRegex(@"\\(.)")]
    public static partial Regex BackslashUnescapeRegex();

    [GeneratedRegex(@"^[0-9]+$")]
    public static partial Regex DigitsOnlyRegex();

    [GeneratedRegex(@"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]")]
    public static partial Regex ControlCharRegex();

    [GeneratedRegex(@"[\u00A0\u1680\u2000-\u200B\u2028\u2029\u202F\u205F\u3000\uFEFF]")]
    public static partial Regex UnicodeWhitespaceRegex();

    [GeneratedRegex(@"\\[ \t]|[^ \t\n\\]\\\n")]
    public static partial Regex BackslashWhitespaceRegex();

    [GeneratedRegex(@"~\[")]
    public static partial Regex ZshTildeBracketRegex();

    [GeneratedRegex(@"(?:^|[\s;&|])=[a-zA-Z_]")]
    public static partial Regex ZshEqualsExpansionRegex();

    [GeneratedRegex(@"\{[^}]*['""]")]
    public static partial Regex BraceWithQuoteRegex();

    [GeneratedRegex(@"['""][{}]['""]")]
    public static partial Regex BraceWithQuotedBraceRegex();

    [GeneratedRegex(@"\$'[^']*'")]
    public static partial Regex AnsiCQuoteRegex();

    [GeneratedRegex(@"\$""[^""]*""")]
    public static partial Regex LocaleQuoteRegex();

    [GeneratedRegex(@"\$['""]{2}\s*-")]
    public static partial Regex EmptySpecialQuoteDashRegex();

    [GeneratedRegex(@"(?:^|\s)(?:''|"""")+\s*-")]
    public static partial Regex EmptyQuoteDashRegex();

    [GeneratedRegex(@"(?:""""|'')+['""]-")]
    public static partial Regex QuotePairDashRegex();

    [GeneratedRegex(@"(?:^|\s)['""]{3,}")]
    public static partial Regex TripleQuoteRegex();

    [GeneratedRegex(@"\s['""]-")]
    public static partial Regex SpaceQuotedDashRegex();

    [GeneratedRegex(@"['""]{2}-")]
    public static partial Regex QuotedDashRegex();

    [GeneratedRegex(@"(?:^|\s)[""'][^""']*[;&][^""']*[""'](?:\s|$)")]
    public static partial Regex QuotedShellOperatorRegex();

    [GeneratedRegex(@"-name\s+[""'][^""']*[;|&][^""']*[""']")]
    public static partial Regex FindNameOperatorRegex();

    [GeneratedRegex(@"-path\s+[""'][^""']*[;|&][^""']*[""']")]
    public static partial Regex FindPathOperatorRegex();

    [GeneratedRegex(@"-iname\s+[""'][^""']*[;|&][^""']*[""']")]
    public static partial Regex FindINameOperatorRegex();

    [GeneratedRegex(@"-regex\s+[""'][^""']*[;&][^""']*[""']")]
    public static partial Regex FindRegexOperatorRegex();

    [GeneratedRegex(@"[<>|]\s*\$[A-Za-z_]")]
    public static partial Regex RedirectBeforeVariableRegex();

    [GeneratedRegex(@"\$[A-Za-z_][A-Za-z0-9_]*\s*[|<>]")]
    public static partial Regex VariableBeforeRedirectRegex();

    [GeneratedRegex(@"^git[ \t]+commit[ \t]+[^;&|`$<>()\n\r]*?-m[ \t]+([""'])([\s\S]*?)\1(.*)$")]
    public static partial Regex GitCommitMessageRegex();

    [GeneratedRegex(@"\$\(|`|\$\{")]
    public static partial Regex CommandSubstitutionTokenRegex();

    [GeneratedRegex(@"[;|&()`]|\$\(|\$\{")]
    public static partial Regex CommitRemainderOperatorRegex();

    [GeneratedRegex(@"^[A-Za-z_]\w*=")]
    public static partial Regex EnvAssignmentPrefixRegex();

    [GeneratedRegex(@"\$\(cat[ \t]*<<(-?)[ \t]*(?:'+([A-Za-z_]\w*)'+|\\([A-Za-z_]\w*))")]
    public static partial Regex SafeHeredocMarkerRegex();

    [GeneratedRegex(@"<\(")]
    public static partial Regex ProcessSubstitutionInRegex();

    [GeneratedRegex(@">\(")]
    public static partial Regex ProcessSubstitutionOutRegex();

    [GeneratedRegex(@"=\(")]
    public static partial Regex ZshProcessSubstitutionRegex();

    [GeneratedRegex(@"\$\(")]
    public static partial Regex CommandSubstitutionRegex();

    [GeneratedRegex(@"\$\{")]
    public static partial Regex BraceParameterExpansionRegex();

    [GeneratedRegex(@"\$\[")]
    public static partial Regex OldArithmeticExpansionRegex();

    [GeneratedRegex(@"\(e:")]
    public static partial Regex ZshGlobQualifierERegex();

    [GeneratedRegex(@"\(\+")]
    public static partial Regex ZshGlobQualifierPlusRegex();

    [GeneratedRegex(@"\}\s*always\s*\{")]
    public static partial Regex ZshAlwaysBlockRegex();

    [GeneratedRegex(@"<#")]
    public static partial Regex PowerShellCommentRegex();

    [GeneratedRegex(@"\$\{[^}]*IFS")]
    public static partial Regex IfsBraceReferenceRegex();

    [GeneratedRegex(@"\s-\S*e")]
    public static partial Regex WhitespaceDashThenERegex();

    [GeneratedRegex(@"^echo(?:\s|$)")]
    public static partial Regex EchoCommandRegex();

    [GeneratedRegex(@"^cd\s+")]
    public static partial Regex CdCommandRegex();

    [GeneratedRegex(@"^ls(?:\s|$)")]
    public static partial Regex LsCommandRegex();

    [GeneratedRegex(@"^find(?:\s|$)")]
    public static partial Regex FindCommandRegex();

    [GeneratedRegex(@"^node\s+-v$")]
    public static partial Regex NodeShortVersionRegex();

    [GeneratedRegex(@"^node\s+--version$")]
    public static partial Regex NodeVersionRegex();

    [GeneratedRegex(@"^python3?\s+--version$")]
    public static partial Regex PythonVersionRegex();

    [GeneratedRegex(@"^history(?:\s+\d+)?\s*$")]
    public static partial Regex HistoryCommandRegex();

    [GeneratedRegex(@"^alias\s*$")]
    public static partial Regex AliasCommandRegex();

    [GeneratedRegex(@"^arch(?:\s+(?:--help|-h))?\s*$")]
    public static partial Regex ArchCommandRegex();

    [GeneratedRegex(@"^hostname(?:\s+(?:-[a-zA-Z]|--[a-zA-Z-]+))*\s*$")]
    public static partial Regex HostnameCommandRegex();
}