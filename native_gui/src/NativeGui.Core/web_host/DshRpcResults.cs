namespace JoinCode.Gui.WebHost;

/// <summary>一元调用结果工厂（成功/失败信封的唯一构造点）</summary>
internal static class DshRpcResults {
    /// <summary>构造成功信封</summary>
    internal static DshRpcResult Ok(JsonElement value) => new() { Ok = true, Value = value };

    /// <summary>构造带二进制附件的成功信封（宿主以 multipart 返回）</summary>
    internal static DshRpcResult Ok(JsonElement value, DshRpcBinaryAttachment binary) =>
        new() { Ok = true, Value = value, Binary = binary };

    /// <summary>构造失败信封（details 恒为对象，前端按对象解析）</summary>
    internal static DshRpcResult Fail(string code, string message) => new() {
        Ok = false,
        Error = new DshRpcError {
            Code = code,
            Message = message,
            Details = JsonSerializer.SerializeToElement(new DshRpcErrorDetails(), DshJsonContext.Default.DshRpcErrorDetails),
        },
    };
}
