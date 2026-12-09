namespace JoinCode.Gui.WebHost;

/// <summary>响应结果（成功带 value，失败带 error）</summary>
internal sealed class DshRpcResult {
    /// <summary>是否成功</summary>
    public bool Ok { get; set; }
    /// <summary>成功值（null 表示 DSH wire 的 undefined：省略 value 键，前端按 undefined 解码）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Value { get; set; }
    /// <summary>失败详情</summary>
    public DshRpcError? Error { get; set; }
    /// <summary>
    /// 二进制附件（不参与 JSON 序列化）：宿主转 multipart/form-data 时作为 Blob 部件，
    /// value 对应路径写 null 占位，前端 parseBinaryResponse 回填 Uint8Array。
    /// </summary>
    [JsonIgnore]
    public DshRpcBinaryAttachment? Binary { get; set; }
}
