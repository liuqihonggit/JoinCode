// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Integration.Tests.PrefixCache.Unit;

public sealed class ToolCallRepairServiceTests {
    [Fact]
    public void RepairJson_TrailingCommaInObject_RemovesComma() {
        var result = ToolCallRepairService.RepairJson("""{"filePath": "/src/Program.cs",}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("filePath").GetString().Should().Be("/src/Program.cs");
        result.RepairHint.Should().Contain("trailing comma");
    }

    [Fact]
    public void RepairJson_TrailingCommaInArray_RemovesComma() {
        var result = ToolCallRepairService.RepairJson("""{"paths": ["/a", "/b",]}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("paths").GetArrayLength().Should().Be(2);
        result.RepairHint.Should().Contain("trailing comma");
    }

    [Fact]
    public void RepairJson_UnquotedKeys_AddsQuotes() {
        var result = ToolCallRepairService.RepairJson("""{filePath: "/src/Program.cs"}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("filePath").GetString().Should().Be("/src/Program.cs");
        result.RepairHint.Should().Contain("unquoted key");
    }

    [Fact]
    public void RepairJson_SingleQuotedKeys_ConvertsToDoubleQuotes() {
        var result = ToolCallRepairService.RepairJson("""{'filePath': '/src/Program.cs'}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("filePath").GetString().Should().Be("/src/Program.cs");
        result.RepairHint.Should().Contain("single-quoted");
    }

    [Fact]
    public void RepairJson_ValidJson_ReturnsAsIs() {
        var json = """{"filePath": "/src/Program.cs"}""";
        var result = ToolCallRepairService.RepairJson(json);

        result.Success.Should().BeTrue();
        result.RepairedJson.Should().Be(json);
        result.RepairHint.Should().BeNull();
    }

    [Fact]
    public void RepairJson_NumberWithZeroInMiddle_PreservesNumber() {
        var result = ToolCallRepairService.RepairJson("""{"pr_number":206}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("pr_number").GetInt32().Should().Be(206);
    }

    [Fact]
    public void RepairJson_Number206AsString_PreservesNumber() {
        var result = ToolCallRepairService.RepairJson("""{"pr_number":"206"}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("pr_number").GetString().Should().Be("206");
    }

    [Fact]
    public void RepairJson_HexNumber_ConvertsToDecimal() {
        var result = ToolCallRepairService.RepairJson("""{"value":0x10}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("value").GetInt32().Should().Be(16);
    }

    [Fact]
    public void RepairJson_LeadingZeroNumber_StripsLeadingZeros() {
        var result = ToolCallRepairService.RepairJson("""{"value":0123}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("value").GetInt32().Should().Be(123);
    }

    [Fact]
    public void RepairJson_UnquotedNumber206_PreservesNumber() {
        var result = ToolCallRepairService.RepairJson("{pr_number:206}");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("pr_number").GetInt32().Should().Be(206);
    }

    [Fact]
    public void RepairJson_EmptyString_ReturnsEmptyObject() {
        var result = ToolCallRepairService.RepairJson("");

        result.Success.Should().BeTrue();
        result.RepairedJson.Should().Be("{}");
        result.RepairHint.Should().BeNull();
    }

    [Fact]
    public void RepairJson_NullInput_ReturnsEmptyObject() {
        var result = ToolCallRepairService.RepairJson(null);

        result.Success.Should().BeTrue();
        result.RepairedJson.Should().Be("{}");
        result.RepairHint.Should().BeNull();
    }

    [Fact]
    public void RepairJson_UnrepairableJson_ReturnsFailure() {
        var result = ToolCallRepairService.RepairJson("{{{{not json at all");

        result.Success.Should().BeFalse();
        result.RepairHint.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void RepairArguments_WrongParameterName_RenamesToCorrectName() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["filePath"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonElementHelper.FromString("/src/Program.cs")
        };

        var result = ToolCallRepairService.RepairArguments("ReadFile", args, schema);

        result.RepairedArguments.Should().ContainKey("filePath");
        result.RepairedArguments.Should().NotContainKey("file_path");
        result.RepairHint.Should().Contain("'file_path'");
        result.RepairHint.Should().Contain("'filePath'");
    }

    [Fact]
    public void RepairArguments_ArrayWhereStringExpected_TakesFirstElement() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["filePath"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["filePath"] = JsonElementHelper.FromJson("""["/src/Program.cs", "/src/Other.cs"]""")
        };

        var result = ToolCallRepairService.RepairArguments("ReadFile", args, schema);

        result.RepairedArguments["filePath"].ValueKind.Should().Be(JsonValueKind.String);
        result.RepairedArguments["filePath"].GetString().Should().Be("/src/Program.cs");
        result.RepairHint.Should().Contain("'filePath'");
    }

    [Fact]
    public void RepairArguments_StringWhereNumberExpected_ConvertsToNumber() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["offset"] = new() { Type = "integer" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["offset"] = JsonElementHelper.FromString("42")
        };

        var result = ToolCallRepairService.RepairArguments("ReadFile", args, schema);

        result.RepairedArguments["offset"].ValueKind.Should().Be(JsonValueKind.Number);
        result.RepairedArguments["offset"].GetInt32().Should().Be(42);
        result.RepairHint.Should().Contain("'offset'");
    }

    [Fact]
    public void RepairArguments_NumberWhereStringExpected_ConvertsToString() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["lineNumber"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["lineNumber"] = JsonElementHelper.FromInt32(42)
        };

        var result = ToolCallRepairService.RepairArguments("ReadFile", args, schema);

        result.RepairedArguments["lineNumber"].ValueKind.Should().Be(JsonValueKind.String);
        result.RepairedArguments["lineNumber"].GetString().Should().Be("42");
        result.RepairHint.Should().Contain("'lineNumber'");
    }

    [Fact]
    public void RepairArguments_BooleanWhereStringExpected_ConvertsToString() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["flag"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["flag"] = JsonElementHelper.FromBoolean(true)
        };

        var result = ToolCallRepairService.RepairArguments("ReadFile", args, schema);

        result.RepairedArguments["flag"].ValueKind.Should().Be(JsonValueKind.String);
        result.RepairedArguments["flag"].GetString().Should().Be("true");
    }

    [Fact]
    public void RepairArguments_MultipleWrongNames_RenamesAll() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["filePath"] = new() { Type = "string" },
                ["old_string"] = new() { Type = "string" },
                ["new_string"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonElementHelper.FromString("/src/a.cs"),
            ["oldString"] = JsonElementHelper.FromString("foo"),
            ["newString"] = JsonElementHelper.FromString("bar")
        };

        var result = ToolCallRepairService.RepairArguments("EditFile", args, schema);

        result.RepairedArguments.Should().ContainKey("filePath");
        result.RepairedArguments.Should().ContainKey("old_string");
        result.RepairedArguments.Should().ContainKey("new_string");
        result.RepairedArguments.Should().NotContainKey("file_path");
        result.RepairedArguments.Should().NotContainKey("oldString");
        result.RepairedArguments.Should().NotContainKey("newString");
    }

    [Fact]
    public void RepairArguments_NoRepairsNeeded_ReturnsOriginal() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["filePath"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["filePath"] = JsonElementHelper.FromString("/src/Program.cs")
        };

        var result = ToolCallRepairService.RepairArguments("ReadFile", args, schema);

        result.RepairedArguments.Should().BeSameAs(args);
        result.RepairHint.Should().BeNull();
    }

    [Fact]
    public void RepairArguments_EmptySchema_ReturnsOriginal() {
        var schema = new ToolSchema();
        var args = new Dictionary<string, JsonElement> {
            ["anything"] = JsonElementHelper.FromString("value")
        };

        var result = ToolCallRepairService.RepairArguments("Tool", args, schema);

        result.RepairedArguments.Should().BeSameAs(args);
        result.RepairHint.Should().BeNull();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void RepairArguments_NullArguments_ReturnsEmpty() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["filePath"] = new() { Type = "string" }
            }
        };

        var result = ToolCallRepairService.RepairArguments("ReadFile", null!, schema);

        result.RepairedArguments.Should().BeEmpty();
        result.RepairHint.Should().BeNull();
    }

    [Fact]
    public void RepairJson_MultipleTrailingCommas_FixesAll() {
        var result = ToolCallRepairService.RepairJson("""{"a": 1, "b": [1, 2,],}""");

        result.Success.Should().BeTrue();
        result.RepairHint.Should().Contain("trailing comma");
    }

    [Fact]
    public void RepairArguments_ObjectWhereStringExpected_SerializesToString() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["query"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["query"] = JsonElementHelper.FromJson("""{"key": "value"}""")
        };

        var result = ToolCallRepairService.RepairArguments("Search", args, schema);

        result.RepairedArguments["query"].ValueKind.Should().Be(JsonValueKind.String);
    }

    [Fact]
    public void RepairArguments_ArrayOfOneWhereStringExpected_Unwraps() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["url"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["url"] = JsonElementHelper.FromJson("""["https://example.com"]""")
        };

        var result = ToolCallRepairService.RepairArguments("web_fetch", args, schema);

        result.RepairedArguments["url"].ValueKind.Should().Be(JsonValueKind.String);
        result.RepairedArguments["url"].GetString().Should().Be("https://example.com");
    }

    [Fact]
    public void RepairArguments_EmptyArrayWhereStringExpected_ConvertsToEmptyString() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["pattern"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["pattern"] = JsonElementHelper.FromJson("[]")
        };

        var result = ToolCallRepairService.RepairArguments("Search", args, schema);

        result.RepairedArguments["pattern"].ValueKind.Should().Be(JsonValueKind.String);
        result.RepairedArguments["pattern"].GetString().Should().BeEmpty();
    }

    [Fact]
    public void RepairArguments_StringWhereBooleanExpected_ConvertsToBoolean() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["recursive"] = new() { Type = "boolean" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["recursive"] = JsonElementHelper.FromString("true")
        };

        var result = ToolCallRepairService.RepairArguments("Search", args, schema);

        result.RepairedArguments["recursive"].ValueKind.Should().Be(JsonValueKind.True);
    }

    [Fact]
    public void RepairArguments_StringWhereBooleanExpected_InvalidValue_KeepsOriginal() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["recursive"] = new() { Type = "boolean" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["recursive"] = JsonElementHelper.FromString("yes")
        };

        var result = ToolCallRepairService.RepairArguments("Search", args, schema);

        result.RepairedArguments["recursive"].ValueKind.Should().Be(JsonValueKind.String);
        result.RepairedArguments["recursive"].GetString().Should().Be("yes");
    }

    [Theory]
    [InlineData("read", "read")]
    [InlineData("READ", "read")]
    [InlineData("Read", "read")]
    [InlineData("write", "write")]
    [InlineData("WRITE", "write")]
    [InlineData("edit", "edit")]
    [InlineData("glob", "glob")]
    [InlineData("GLOB", "glob")]
    [InlineData("grep", "grep")]
    [InlineData("bash", "bash")]
    [InlineData("BASH", "bash")]
    [InlineData("webfetch", "web_fetch")]
    [InlineData("WEBFETCH", "web_fetch")]
    [InlineData("web_fetch", "web_fetch")]
    [InlineData("directory_list", "directory_list")]
    [InlineData("DIRECTORY_LIST", "directory_list")]
    public void RepairToolName_NormalizesCase(string input, string expected) {
        // LLM 返回的工具名可能是任意大小写，归一化后应返回标准名
        var result = ToolCallRepairService.RepairToolName(input);

        result.Should().Be(expected);
    }

    [Fact]
    public void RepairToolName_UnknownTool_ReturnsOriginal() {
        // 未知工具名（如 MCP 工具或自定义工具）应原样返回
        var result = ToolCallRepairService.RepairToolName("custom_mcp_tool");

        result.Should().Be("custom_mcp_tool");
    }

    [Fact]
    public void RepairToolName_NullOrEmpty_ReturnsEmpty() {
        ToolCallRepairService.RepairToolName(null).Should().BeEmpty();
        ToolCallRepairService.RepairToolName("").Should().BeEmpty();
    }

    /// <summary>
    /// G2 场景: PascalCase 参数名（如 Pattern/Path）应被修复为 snake_case（pattern/path）
    /// 根因: RepairParameterNames 使用 OrdinalIgnoreCase HashSet，Contains("Pattern") 返回 true，
    ///       但直接用原 key 存储，导致 Grep 工具收到的参数 key 仍是 "Pattern" 而非 "pattern"
    /// </summary>
    [Fact]
    public void RepairArguments_PascalCaseParameter_RenamesToSnakeCase() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["pattern"] = new() { Type = "string" },
                ["path"] = new() { Type = "string" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["Pattern"] = JsonElementHelper.FromString("JoinCode"),
            ["Path"] = JsonElementHelper.FromString("/src/README.md")
        };

        var result = ToolCallRepairService.RepairArguments("grep", args, schema);

        result.RepairedArguments.Should().ContainKey("pattern");
        result.RepairedArguments.Should().ContainKey("path");
        result.RepairedArguments.Should().NotContainKey("Pattern");
        result.RepairedArguments.Should().NotContainKey("Path");
        result.RepairHint.Should().Contain("'Pattern'");
        result.RepairHint.Should().Contain("'pattern'");
    }

    /// <summary>
    /// 别名匹配不应覆盖已由直接匹配设置的参数值。
    /// 场景: schema 有 file_path，LLM 同时发送 file_path(直接匹配) 和 path(别名→filePath→snake_case file_path)。
    /// 修复前: path 的别名匹配会覆盖 file_path 的正确值（数据丢失，且依赖 JSON key 顺序不可重现）。
    /// 修复后: 直接匹配优先，别名不覆盖已占用的 key。
    /// </summary>
    [Fact]
    public void RepairArguments_AliasWouldOverwriteDirectMatch_PreservesDirectMatchValue() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["file_path"] = new() { Type = "string" }
            }
        };
        // file_path 直接匹配 schema，path 经别名→filePath→snake_case 也映射到 file_path
        var args = new Dictionary<string, JsonElement> {
            ["file_path"] = JsonElementHelper.FromString("/src/README.md"),
            ["path"] = JsonElementHelper.FromString("/other/path")
        };

        var result = ToolCallRepairService.RepairArguments("Read", args, schema);

        // 直接匹配的值必须保留，不被别名覆盖
        result.RepairedArguments["file_path"].GetString().Should().Be("/src/README.md");
    }

    /// <summary>
    /// 反向 JSON key 顺序也应保留直接匹配的值（验证修复不依赖 key 顺序）。
    /// </summary>
    [Fact]
    public void RepairArguments_AliasBeforeDirectMatch_StillPreservesDirectMatchValue() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["file_path"] = new() { Type = "string" }
            }
        };
        // path(别名)在前，file_path(直接匹配)在后
        var args = new Dictionary<string, JsonElement> {
            ["path"] = JsonElementHelper.FromString("/other/path"),
            ["file_path"] = JsonElementHelper.FromString("/src/README.md")
        };

        var result = ToolCallRepairService.RepairArguments("Read", args, schema);

        // 无论 key 顺序如何，直接匹配的值必须保留
        result.RepairedArguments["file_path"].GetString().Should().Be("/src/README.md");
    }

    [Fact]
    public void RepairJson_TruncatedObject_ClosesBraces() {
        var result = ToolCallRepairService.RepairJson("""{"filePath": "/src/Program.cs""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("filePath").GetString().Should().Be("/src/Program.cs");
        result.RepairHint.Should().Contain("truncated");
    }

    [Fact]
    public void RepairJson_TruncatedNestedObject_ClosesAllBraces() {
        var result = ToolCallRepairService.RepairJson("""{"outer": {"inner": "value""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("outer").GetProperty("inner").GetString().Should().Be("value");
    }

    [Fact]
    public void RepairJson_TruncatedArray_ClosesBrackets() {
        var result = ToolCallRepairService.RepairJson("""{"paths": ["/a", "/b""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("paths").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public void RepairJson_TruncatedString_ClosesQuote() {
        var result = ToolCallRepairService.RepairJson("""{"filePath": "/src/Prog""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("filePath").GetString().Should().Be("/src/Prog");
        result.RepairHint.Should().Contain("truncated string");
    }

    [Fact]
    public void RepairJson_TruncatedMixedStructure_ClosesAll() {
        var result = ToolCallRepairService.RepairJson("""{"items": [{"name": "test""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("items")[0].GetProperty("name").GetString().Should().Be("test");
    }

    [Fact]
    public void RepairJson_TrailingCommaAndTruncation_FixesBoth() {
        var result = ToolCallRepairService.RepairJson("""{"a": 1, "b": 2,}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("a").GetInt32().Should().Be(1);
        parsed.RootElement.GetProperty("b").GetInt32().Should().Be(2);
    }

    [Fact]
    public void RepairJson_TruncatedWithTrailingComma_ClosesAndRemovesComma() {
        var input = """{"a": 1, "b": 2,""";
        var result = ToolCallRepairService.RepairJson(input);

        result.Success.Should().BeTrue($"Input: '{input}', RepairedJson: '{result.RepairedJson}', Hint: {result.RepairHint}");
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("a").GetInt32().Should().Be(1);
        parsed.RootElement.GetProperty("b").GetInt32().Should().Be(2);
    }

    #region P0: 转义字符宽容

    [Fact]
    public void RepairJson_SingleQuoteEscapeInString_RemovesEscape() {
        var result = ToolCallRepairService.RepairJson("""{"text": "it\'s a test"}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("text").GetString().Should().Be("it's a test");
        result.RepairHint.Should().Contain("escape");
    }

    [Fact]
    public void RepairJson_BareNewlineInString_EscapesNewline() {
        var json = "{\"text\": \"line1\nline2\"}";
        var result = ToolCallRepairService.RepairJson(json);

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("text").GetString().Should().Be("line1\nline2");
    }

    [Fact]
    public void RepairJson_BareTabInString_EscapesTab() {
        var json = "{\"text\": \"col1\tcol2\"}";
        var result = ToolCallRepairService.RepairJson(json);

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("text").GetString().Should().Be("col1\tcol2");
    }

    [Fact]
    public void RepairJson_LegalEscapeSequences_Preserved() {
        var result = ToolCallRepairService.RepairJson("""{"text": "line1\nline2\ttab"}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("text").GetString().Should().Be("line1\nline2\ttab");
        result.RepairHint.Should().BeNull();
    }

    #endregion

    #region P1: 分号结尾剥离

    [Fact]
    public void RepairJson_TrailingSemicolon_StripsSemicolon() {
        var result = ToolCallRepairService.RepairJson("""{"key": "value"};""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("key").GetString().Should().Be("value");
    }

    [Fact]
    public void RepairJson_TrailingSemicolonWithWhitespace_StripsSemicolon() {
        var result = ToolCallRepairService.RepairJson("""{"key": "value"} ;  """);

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("key").GetString().Should().Be("value");
    }

    [Fact]
    public void RepairJson_SemicolonInsideString_NotStripped() {
        var result = ToolCallRepairService.RepairJson("""{"cmd": "echo hello; ls"}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("cmd").GetString().Should().Be("echo hello; ls");
        result.RepairHint.Should().BeNull();
    }

    #endregion

    #region P2: Infinity/NaN 字面量

    [Fact]
    public void RepairJson_InfinityLiteral_QuotedAsStjString() {
        var result = ToolCallRepairService.RepairJson("""{"value": Infinity}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("value").ValueKind.Should().Be(JsonValueKind.String);
        parsed.RootElement.GetProperty("value").GetString().Should().Be("Infinity");
    }

    [Fact]
    public void RepairJson_NegativeInfinityLiteral_QuotedAsStjString() {
        var result = ToolCallRepairService.RepairJson("""{"value": -Infinity}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("value").ValueKind.Should().Be(JsonValueKind.String);
        parsed.RootElement.GetProperty("value").GetString().Should().Be("-Infinity");
    }

    [Fact]
    public void RepairJson_NanLiteral_QuotedAsStjString() {
        var result = ToolCallRepairService.RepairJson("""{"value": NaN}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("value").ValueKind.Should().Be(JsonValueKind.String);
        parsed.RootElement.GetProperty("value").GetString().Should().Be("NaN");
    }

    [Fact]
    public void RepairJson_InfinityInsideString_NotModified() {
        var result = ToolCallRepairService.RepairJson("""{"desc": "approaches Infinity"}""");

        result.Success.Should().BeTrue();
        result.RepairHint.Should().BeNull();
    }

    #endregion

    #region P2: 单引号 value 修复

    [Fact]
    public void RepairJson_SingleQuotedValue_ConvertsToDoubleQuotes() {
        var result = ToolCallRepairService.RepairJson("""{"key": 'value'}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("key").GetString().Should().Be("value");
        result.RepairHint.Should().Contain("single-quoted");
    }

    [Fact]
    public void RepairJson_MixedSingleQuotedKeyAndValue_ConvertsAll() {
        var result = ToolCallRepairService.RepairJson("""{'key': 'value'}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("key").GetString().Should().Be("value");
    }

    #endregion

    #region TryConvertToArray: string→array 宽容

    [Fact]
    public void RepairArguments_StringJsonArrayWhereArrayExpected_ParsesToArray() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["items"] = new() { Type = "array" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["items"] = JsonElementHelper.FromString("""[{"id":1},{"id":2}]""")
        };

        var result = ToolCallRepairService.RepairArguments("Tool", args, schema);

        result.RepairedArguments["items"].ValueKind.Should().Be(JsonValueKind.Array);
        result.RepairedArguments["items"].GetArrayLength().Should().Be(2);
    }

    [Fact]
    public void RepairArguments_StringJsonObjectWhereArrayExpected_WrapsToSingleElementArray() {
        var schema = new ToolSchema {
            Properties = new Dictionary<string, ToolSchemaProperty> {
                ["items"] = new() { Type = "array" }
            }
        };
        var args = new Dictionary<string, JsonElement> {
            ["items"] = JsonElementHelper.FromString("""{"id":1,"name":"x"}""")
        };

        var result = ToolCallRepairService.RepairArguments("Tool", args, schema);

        result.RepairedArguments["items"].ValueKind.Should().Be(JsonValueKind.Array);
        result.RepairedArguments["items"].GetArrayLength().Should().Be(1);
        result.RepairedArguments["items"][0].GetProperty("id").GetInt32().Should().Be(1);
        result.RepairedArguments["items"][0].GetProperty("name").GetString().Should().Be("x");
    }

    #endregion

    #region FixUnquotedValues — 无引号 value 加引号（PowerShell 引号剥离）

    [Fact]
    public void RepairJson_UnquotedValues_AddsQuotes() {
        var result = ToolCallRepairService.RepairJson("""{"filePath": "/src/Program.cs", "mode": read}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("mode").GetString().Should().Be("read");
        result.RepairHint.Should().Contain("unquoted value");
    }

    [Fact]
    public void RepairJson_UnquotedKeysAndValues_AddsQuotes() {
        var result = ToolCallRepairService.RepairJson("""{filePath: /src/Program.cs}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("filePath").GetString().Should().Be("/src/Program.cs");
    }

    [Fact]
    public void RepairJson_UnquotedValueSkipsNumbers_KeepsAsNumber() {
        var result = ToolCallRepairService.RepairJson("""{"count": 42, "name": test}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("count").GetInt32().Should().Be(42);
        parsed.RootElement.GetProperty("name").GetString().Should().Be("test");
    }

    [Fact]
    public void RepairJson_UnquotedValueSkipsTrueFalseNull_KeepsAsLiteral() {
        var result = ToolCallRepairService.RepairJson("""{"a": true, "b": false, "c": null, "d": hello}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("a").GetBoolean().Should().BeTrue();
        parsed.RootElement.GetProperty("b").GetBoolean().Should().BeFalse();
        parsed.RootElement.GetProperty("c").ValueKind.Should().Be(JsonValueKind.Null);
        parsed.RootElement.GetProperty("d").GetString().Should().Be("hello");
    }

    /// <summary>
    /// PowerShell 剥掉引号后 {prompt:echo hello} 应修复为 {"prompt":"echo hello"}
    /// 根因: FixUnquotedValues 遇到空格停止收集(第366行 !char.IsWhiteSpace),导致 "echo hello" 无法整体加引号
    /// </summary>
    [Fact]
    public void RepairJson_UnquotedValueWithSpaces_AddsQuotes() {
        var result = ToolCallRepairService.RepairJson("""{prompt:echo hello}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("prompt").GetString().Should().Be("echo hello");
        result.RepairHint.Should().Contain("unquoted value");
    }

    /// <summary>
    /// 日志真实场景: {prompt:echo hello,enableWorktreeIsolation:true}
    /// 带空格值 + bool 字面量混合,PowerShell 引号剥落后 jcc 应能自动修复
    /// </summary>
    [Fact]
    public void RepairJson_UnquotedValueWithSpaces_MixedWithBoolLiteral_AddsQuotes() {
        var result = ToolCallRepairService.RepairJson("""{prompt:echo hello,enableWorktreeIsolation:true}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("prompt").GetString().Should().Be("echo hello");
        parsed.RootElement.GetProperty("enableWorktreeIsolation").GetBoolean().Should().BeTrue();
    }

    /// <summary>
    /// 带空格值 + 多对 key:value,每对的值都含空格
    /// </summary>
    [Fact]
    public void RepairJson_UnquotedValueWithSpaces_MultiplePairs_AddsQuotes() {
        var result = ToolCallRepairService.RepairJson("""{prompt:echo hello world,name:test agent}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("prompt").GetString().Should().Be("echo hello world");
        parsed.RootElement.GetProperty("name").GetString().Should().Be("test agent");
    }

    /// <summary>
    /// 带空格值后紧跟嵌套对象 — 确保激进收集在遇到 { 时停止,不吞掉嵌套结构
    /// </summary>
    [Fact]
    public void RepairJson_UnquotedValueWithSpaces_BeforeNestedObject_AddsQuotes() {
        var result = ToolCallRepairService.RepairJson("""{prompt:echo hello,options:{verbose:true}}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("prompt").GetString().Should().Be("echo hello");
        parsed.RootElement.GetProperty("options").GetProperty("verbose").GetBoolean().Should().BeTrue();
    }

    #endregion

    #region StripOuterQuotes — 外层多余引号去除

    [Fact]
    public void RepairJson_OuterDoubleQuotes_Stripped() {
        var result = ToolCallRepairService.RepairJson("\"{\"key\":\"value\"}\"");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("key").GetString().Should().Be("value");
    }

    [Fact]
    public void RepairJson_OuterSingleQuotes_Stripped() {
        var result = ToolCallRepairService.RepairJson("'{\"key\":\"value\"}'");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("key").GetString().Should().Be("value");
    }

    #endregion

    #region FixRawNewlines — 裸换行符/制表符替换

    [Fact]
    public void RepairJson_RawNewlineOutsideString_ReplacedWithEscape() {
        var json = "{\"key\":\"value1\"\n,\"key2\":\"value2\"}";
        var result = ToolCallRepairService.RepairJson(json);

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("key").GetString().Should().Be("value1");
        parsed.RootElement.GetProperty("key2").GetString().Should().Be("value2");
    }

    [Fact]
    public void RepairJson_RawTab_ReplacedWithEscape() {
        var json = "{\"key\":\"val\tue\"}";
        var result = ToolCallRepairService.RepairJson(json);

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("key").GetString().Should().Be("val\tue");
    }

    #endregion

    #region FixEscapeSequences — 无效反斜杠转义（Windows 路径）

    [Fact]
    public void RepairJson_InvalidBackslashEscape_Doubled() {
        var result = ToolCallRepairService.RepairJson("""{"path": "D:\data\config.txt"}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("path").GetString().Should().Be("D:\\data\\config.txt");
    }

    [Fact]
    public void RepairJson_ValidBackslashEscape_Preserved() {
        var result = ToolCallRepairService.RepairJson("""{"text": "line1\nline2"}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("text").GetString().Should().Be("line1\nline2");
    }

    #endregion

    #region 组合场景 — PowerShell 引号剥离 + Windows 路径

    [Fact]
    public void RepairJson_PowerShellStrippedJson_WindowsPath_Repaired() {
        var result = ToolCallRepairService.RepairJson("""{file_path: D:\project\README.md}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("file_path").GetString().Should().Be("D:\\project\\README.md");
    }

    [Fact]
    public void RepairJson_PowerShellStrippedJson_MultipleKeys_Repaired() {
        var result = ToolCallRepairService.RepairJson("""{file_path: D:\project\README.md, start_line: 1, end_line: 5}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("file_path").GetString().Should().Be("D:\\project\\README.md");
        parsed.RootElement.GetProperty("start_line").GetInt32().Should().Be(1);
        parsed.RootElement.GetProperty("end_line").GetInt32().Should().Be(5);
    }

    [Fact]
    public void RepairJson_PowerShellStrippedJson_NestedObject_Repaired() {
        var result = ToolCallRepairService.RepairJson("""{path: D:\test, options: {verbose: true, count: 3}}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("path").GetString().Should().Be("D:\\test");
        parsed.RootElement.GetProperty("options").GetProperty("verbose").GetBoolean().Should().BeTrue();
        parsed.RootElement.GetProperty("options").GetProperty("count").GetInt32().Should().Be(3);
    }

    [Fact]
    public void RepairJson_PowerShellStrippedJson_ValueWithBraces_Repaired() {
        var result = ToolCallRepairService.RepairJson("""{code:public class Foo { public void Bar() { int x = 1; } }}""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("code").GetString().Should().Be("public class Foo { public void Bar() { int x = 1; } }");
    }

    [Fact]
    public void RepairJson_PowerShellStrippedJson_CodeWithIfStatement_Repaired() {
        var result = ToolCallRepairService.RepairJson("""{code:int x = 1; if (x == 1) { x = 2; } }""");

        result.Success.Should().BeTrue();
        using var parsed = JsonDocument.Parse(result.RepairedJson);
        parsed.RootElement.GetProperty("code").GetString().Should().Be("int x = 1; if (x == 1) { x = 2; }");
    }

    #endregion

    #region SuggestToolNames — 工具名模糊匹配建议

    /// <summary>
    /// agent_launch 找不到时,应建议前缀匹配的 agent
    /// </summary>
    [Fact]
    public void SuggestToolNames_AgentLaunch_SuggestsAgent() {
        var available = new[] { "agent", "agent_list", "agent_status", "bash", "read" };
        var suggestions = ToolCallRepairService.SuggestToolNames("agent_launch", available);

        suggestions.Should().NotBeEmpty();
        suggestions.Should().Contain("agent");
    }

    /// <summary>
    /// 大小写不同的精确匹配应排第一
    /// </summary>
    [Fact]
    public void SuggestToolNames_ExactMatchDifferentCase_ReturnsFirst() {
        var available = new[] { "agent", "bash" };
        var suggestions = ToolCallRepairService.SuggestToolNames("AGENT", available);

        suggestions.Should().NotBeEmpty();
        suggestions[0].Should().Be("agent");
    }

    /// <summary>
    /// 无相似工具名时返回空列表
    /// </summary>
    [Fact]
    public void SuggestToolNames_NoSimilar_ReturnsEmpty() {
        var available = new[] { "agent", "bash", "read" };
        var suggestions = ToolCallRepairService.SuggestToolNames("zzzzzzz", available);

        suggestions.Should().BeEmpty();
    }

    /// <summary>
    /// 拼写错误(编辑距离小)应通过编辑距离匹配建议
    /// </summary>
    [Fact]
    public void SuggestToolNames_Typo_SuggestsByEditDistance() {
        var available = new[] { "agent", "bash", "read" };
        var suggestions = ToolCallRepairService.SuggestToolNames("agetn", available);

        suggestions.Should().Contain("agent");
    }

    /// <summary>
    /// 短名改掉 3 个字符（正好半个词）不应给建议 — bogus→logout 只会让人困惑。
    /// </summary>
    [Fact]
    public void SuggestToolNames_ShortNameThreeEdits_NoSuggestion() {
        var available = new[] { "logout", "compact", "commit", "status" };
        var suggestions = ToolCallRepairService.SuggestToolNames("bogus", available);

        suggestions.Should().NotContain("logout");
    }

    /// <summary>
    /// 空输入或空工具列表应返回空
    /// </summary>
    [Fact]
    public void SuggestToolNames_EmptyInputOrTools_ReturnsEmpty() {
        ToolCallRepairService.SuggestToolNames("", new[] { "agent" }).Should().BeEmpty();
        ToolCallRepairService.SuggestToolNames("agent", Array.Empty<string>()).Should().BeEmpty();
    }

    /// <summary>
    /// 前缀命中时,应压掉仅因子串命中产生的弱相关候选
    /// </summary>
    [Fact]
    public void SuggestToolNames_PrefixMatch_DropsSubstringNoise() {
        var available = new[] { "read", "read_mcp_resource", "create_index", "cron_create" };
        var suggestions = ToolCallRepairService.SuggestToolNames("rea", available);

        suggestions.Should().Contain("read");
        suggestions.Should().NotContain("create_index");
    }

    /// <summary>
    /// 短名称的距离 3 属噪声，不应混入建议
    /// </summary>
    [Fact]
    public void SuggestToolNames_ShortNameDistanceThree_NotSuggested() {
        var available = new[] { "git", "mcp", "web" };
        var suggestions = ToolCallRepairService.SuggestToolNames("gti", available);

        suggestions.Should().Contain("git");
        suggestions.Should().NotContain(new[] { "mcp", "web" });
    }

    /// <summary>
    /// 4 字名字改 3 个字（echo→edit）是另一个名字，不应作为拼写建议
    /// </summary>
    [Fact]
    public void SuggestToolNames_FourCharNameDistanceThree_NotSuggested() {
        var available = new[] { "edit", "read" };
        var suggestions = ToolCallRepairService.SuggestToolNames("echo", available);

        suggestions.Should().NotContain("edit");
    }

    /// <summary>
    /// 建议数量应限制(最多 5 个),避免输出过长
    /// </summary>
    [Fact]
    public void SuggestToolNames_LimitsToFiveSuggestions() {
        var available = new[] { "agent", "agent_list", "agent_status", "agent_stop", "agent_get_messages", "agent_running" };
        var suggestions = ToolCallRepairService.SuggestToolNames("agent_xxx", available);

        suggestions.Count.Should().BeLessThanOrEqualTo(5);
    }

    #endregion

    #region BuildShellCallExamples — 跨 shell 调用示例

    [Fact]
    public void BuildShellCallExamples_ContainsAllShells() {
        var examples = ToolCallRepairService.BuildShellCallExamples("agent");

        examples.Should().Contain("PowerShell");
        examples.Should().Contain("Bash");
        examples.Should().Contain("Cmd");
        examples.Should().Contain("agent");
        examples.Should().Contain("'{\"key\":\"value\"}'");
        examples.Should().NotContain("--%");
    }

    [Fact]
    public void BuildShellCallExamples_ContainsToolName() {
        var examples = ToolCallRepairService.BuildShellCallExamples("my_tool");

        examples.Should().Contain("my_tool");
    }

    #endregion

    #region BuildShellQuoteHint — 引号被剥落的修正写法提示

    /// <summary>
    /// PowerShell 剥掉引号后的裸对象 {prompt:echo hello} 应触发引号转义提示
    /// </summary>
    [Fact]
    public void BuildShellQuoteHint_StrippedJson_ReturnsHint() {
        var hint = ToolCallRepairService.BuildShellQuoteHint("{prompt:echo hello}");

        hint.Should().NotBeNull();
        hint.Should().Contain("PowerShell");
        hint.Should().Contain("'{\"key\":\"value\"}'");
    }

    /// <summary>
    /// 合法 JSON(有双引号)不应触发提示
    /// </summary>
    [Fact]
    public void BuildShellQuoteHint_ValidJson_ReturnsNull() {
        var hint = ToolCallRepairService.BuildShellQuoteHint("{\"prompt\":\"hello\"}");

        hint.Should().BeNull();
    }

    /// <summary>
    /// 非 JSON(不以 { 开头)不应触发提示
    /// </summary>
    [Fact]
    public void BuildShellQuoteHint_NoBrace_ReturnsNull() {
        var hint = ToolCallRepairService.BuildShellQuoteHint("not json");

        hint.Should().BeNull();
    }

    #endregion
}