namespace McpToolDispatch;

/// <summary>
/// <c>--json</c> 请求的字段一个都没解析出来（原样 / 结构别名 / camelCase→snake_case 全落空）。
/// <para>存在的理由：旧实现对此**静默返回 `{}` 或 `[{}]`**，使用者会把它读成"这条记录确实没有该信息"。
/// 实测踩坑：<c>gh pr view 903 --json mergedAt</c> 返回 <c>{}</c>，据此差点判断"PR 没合并"，
/// 而真相是 REST 字段叫 <c>merged_at</c>、工具没做 camelCase 映射。</para>
/// <para>与 <see cref="JqSyntaxException"/> 同档：属参数错误，由 <c>GhSubCommand</c> 转「错误输出 + 退出码 2」。</para>
/// </summary>
internal sealed class UnknownJsonFieldException : Exception {
    /// <summary>用请求字段与实际可用字段构造可读原因。</summary>
    /// <param name="fields">使用者请求的逗号分隔字段名（原样回显，便于对照修改）。</param>
    /// <param name="body">该命令返回的原始 JSON，用于回显顶层可用字段名。</param>
    public UnknownJsonFieldException(string fields, string body)
        : base($"--json 字段无法解析: {fields}\n原因: 响应里既没有同名字段，也没有可映射的别名（含 camelCase→snake_case 与 headRefName→head.ref 这类结构别名）。\n可用字段: {DescribeAvailableFields(body)}") { }

    /// <summary>回显顶层字段名（数组/包裹对象取首个元素），最多 40 个，避免刷屏。</summary>
    /// <para>超过 40 个时在末尾标出总数 —— PR/issue 这类对象的 REST 字段常有一百多个，
    /// 只列前 40 个会让使用者以为自己要找的字段"不存在"，而它排在后面。</para>
    private static string DescribeAvailableFields(string body) {
        try {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == System.Text.Json.JsonValueKind.Array) {
                if (root.GetArrayLength() == 0) return "(响应是空数组，无法列出字段 — 先用不带 --json 的调用确认数据存在)";
                root = root[0];
            }
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
                return "(响应不是对象，无法列出字段)";
            var names = new List<string>();
            var total = 0;
            foreach (var prop in root.EnumerateObject()) {
                total++;
                if (names.Count < 40) names.Add(prop.Name);
            }
            if (names.Count == 0) return "(无字段)";
            var listed = string.Join(", ", names);
            return total > 40 ? $"{listed} …(共 {total} 个)" : listed;
        } catch {
            return "(响应 JSON 无法解析)";
        }
    }
}
