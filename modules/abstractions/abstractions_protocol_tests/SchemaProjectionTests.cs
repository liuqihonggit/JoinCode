namespace Abstractions.Protocol.Tests;

/// <summary>协议模型 JSON 往返与线格式 — 锁定 camelCase、枚举原始成员名与值对象裸字符串。</summary>
public sealed class JccProtocolJsonTests {
    [Fact]
    public void RoundTrip_PreservesNestedCommandConfigAndRegistry() {
        var parsed = JccProtocolJson.Parse(JccProtocolJson.Serialize(BuildProtocol()));

        Assert.Equal("1.1", parsed.ProtocolVersion.ToString());
        Assert.Equal("deploy", parsed.Exe.Name);
        Assert.Equal("2.3.1", parsed.Exe.Version.ToString());
        var target = Assert.Single(parsed.Root.Parameters, p => p.Name == "--target");
        Assert.Equal(ProtocolValueType.ObjectRef, target.Type);
        Assert.NotNull(target.ObjectTypeId);
        Assert.Equal("DeployTarget", target.ObjectTypeId.Value.ToString());
        Assert.NotNull(target.DynamicSource);
        Assert.Equal("git", target.DynamicSource.Runner);
        Assert.Equal(DynamicParser.ObjectIds, target.DynamicSource.Parser);
        Assert.Equal(5000, target.DynamicSource.CutoffMs);
        var env = Assert.Single(parsed.Root.Parameters, p => p.Name == "--env");
        Assert.Equal(ProtocolValueType.EnumType, env.Type);
        Assert.Equal(["dev", "staging", "prod"], env.EnumValues);
        Assert.Equal(ConstraintKind.Requires, Assert.Single(parsed.Root.Constraints).Kind);
        Assert.Equal("deploy rollback", Assert.Single(Assert.Single(parsed.Root.SubCommands).Examples).CommandLine.Value);
        Assert.True(Assert.Single(parsed.CodingMap.Entries).IsSensitive);
        Assert.Equal(100, Assert.Single(parsed.CodingMap.Layers).Rank);
        Assert.Equal("~/.config/deploy.yaml", Assert.Single(parsed.CodingMap.Layers).Origin);
        var registryType = Assert.Single(parsed.Registry.Types);
        Assert.Equal("DeployTarget", registryType.TypeId.ToString());
        Assert.True(Assert.Single(registryType.Fields, f => f.Name == "parent").IsRef);
    }

    [Fact]
    public void Serialize_UsesWireNamesFromProtocolSpec() {
        var wire = JccProtocolJson.Serialize(BuildWireSample());

        Assert.Contains("\"protocolVersion\": \"1.1\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"objectTypeId\": \"DeployTarget\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"type\": \"ObjectRef\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"isSecret\": true", wire, StringComparison.Ordinal);
    }

    private static JccProtocol BuildWireSample() => new() {
        ProtocolVersion = new ProtocolVersion("1.1"),
        Root = new CommandNode {
            Name = "root",
            Summary = "根",
            Parameters = [
                new Parameter {
                    Name = "--target",
                    Type = ProtocolValueType.ObjectRef,
                    ObjectTypeId = new RegistryTypeId("DeployTarget"),
                    Summary = "目标",
                },
            ],
        },
        CodingMap = new CodingMap {
            Entries = [new ConfigEntry { Key = "api.token", Type = ProtocolValueType.String, Summary = "令牌", IsSensitive = true }],
        },
    };

    private static JccProtocol BuildProtocol() => new() {
        ProtocolVersion = new ProtocolVersion("1.1"),
        Exe = new ExeDescriptor {
            Name = "deploy",
            Version = SemanticVersion.Parse("2.3.1"),
            Summary = "部署服务",
            Capabilities = ["config-read", "object-create"],
        },
        Root = BuildRoot(),
        CodingMap = BuildCodingMap(),
        Registry = BuildRegistry(),
    };

    private static CommandNode BuildRoot() => new() {
        Name = "deploy",
        Summary = "根命令",
        Parameters = [BuildTargetParameter(), BuildEnvParameter()],
        SubCommands = [
            new CommandNode {
                Name = "rollback",
                Summary = "回滚",
                Examples = [new Example { Description = "回滚到上一版本", CommandLine = CommandLine.Parse("deploy rollback") }],
            },
        ],
        Constraints = [new Constraint { Kind = ConstraintKind.Requires, Parameters = ["--target", "--env"] }],
        Examples = [new Example { Description = "部署到 staging", CommandLine = CommandLine.Parse("deploy --env staging") }],
    };

    private static Parameter BuildTargetParameter() => new() {
        Name = "--target",
        Type = ProtocolValueType.ObjectRef,
        Required = true,
        IsObjectRef = true,
        ObjectTypeId = new RegistryTypeId("DeployTarget"),
        Summary = "部署目标（传 objectId）",
        DynamicSource = new DynamicSource {
            Runner = "git",
            Args = ["branch", "--format=%(refname:short)"],
            Parser = DynamicParser.ObjectIds,
            CutoffMs = 5000,
            ObjectTypeId = new RegistryTypeId("DeployTarget"),
        },
    };

    private static Parameter BuildEnvParameter() => new() {
        Name = "--env",
        Type = ProtocolValueType.EnumType,
        EnumValues = ["dev", "staging", "prod"],
        Summary = "环境",
    };

    private static CodingMap BuildCodingMap() => new() {
        Layers = [new ConfigLayer { Name = "user", Rank = 100, Origin = "~/.config/deploy.yaml", Writable = true }],
        Entries = [
            new ConfigEntry {
                Key = "api.token",
                Type = ProtocolValueType.String,
                Summary = "API 令牌",
                IsSensitive = true,
                RelatedCommands = ["deploy"],
            },
        ],
    };

    private static ObjectRegistry BuildRegistry() => new() {
        Types = [
            new RegistryType {
                TypeId = new RegistryTypeId("DeployTarget"),
                Summary = "部署目标",
                Fields = [
                    new ObjectField { Name = "name", Type = new FieldType("String"), IsRef = false },
                    new ObjectField { Name = "parent", Type = new FieldType("DeployTarget"), IsRef = true },
                ],
                Operations = ["create", "delete", "list"],
            },
        ],
    };
}

/// <summary>--path / --depth 投影语义 — 裁剪不改变原模型、错误路径不输出半截结果。</summary>
public sealed class SchemaProjectionTests {
    private static JccProtocol Sample() => new() {
        ProtocolVersion = new ProtocolVersion("1.1"),
        Root = new CommandNode {
            Name = "jcc",
            Summary = "根",
            Examples = [new Example { Description = "示例", CommandLine = CommandLine.Parse("jcc") }],
            SubCommands = [
                new CommandNode {
                    Name = "deploy",
                    Summary = "部署",
                    Examples = [new Example { Description = "示例", CommandLine = CommandLine.Parse("jcc deploy") }],
                    SubCommands = [
                        new CommandNode {
                            Name = "rollback",
                            Summary = "回滚",
                            Examples = [new Example { Description = "示例", CommandLine = CommandLine.Parse("jcc deploy rollback") }],
                        },
                    ],
                },
                new CommandNode {
                    Name = "status",
                    Summary = "状态",
                    Examples = [new Example { Description = "示例", CommandLine = CommandLine.Parse("jcc status") }],
                },
            ],
        },
    };

    [Fact]
    public void Depth0_KeepsNodeSelfWithoutSubCommands() {
        var result = SchemaProjection.Select(Sample(), null, 0);

        Assert.True(result.Success);
        Assert.NotNull(result.Protocol);
        Assert.Empty(result.Protocol.Root.SubCommands);
        Assert.Equal("jcc", result.Protocol.Root.Name);
        Assert.Single(result.Protocol.Root.Examples);
    }

    [Fact]
    public void Depth1_KeepsDirectChildrenOnly() {
        var result = SchemaProjection.Select(Sample(), null, 1);

        Assert.NotNull(result.Protocol);
        Assert.Equal(2, result.Protocol.Root.SubCommands.Length);
        var deploy = Assert.Single(result.Protocol.Root.SubCommands, c => c.Name == "deploy");
        Assert.Empty(deploy.SubCommands);
    }

    [Fact]
    public void NullDepth_KeepsWholeTree() {
        var result = SchemaProjection.Select(Sample(), null, null);

        Assert.NotNull(result.Protocol);
        Assert.Equal(4, CountNodes(result.Protocol.Root));
    }

    [Fact]
    public void Route_SelectsSubtree_WithOptionalRootName() {
        var byShort = SchemaProjection.Select(Sample(), "deploy.rollback", null);
        var byFull = SchemaProjection.Select(Sample(), "jcc deploy rollback", null);

        Assert.True(byShort.Success);
        Assert.NotNull(byShort.Protocol);
        Assert.Equal("rollback", byShort.Protocol.Root.Name);
        Assert.Equal(1, CountNodes(byShort.Protocol.Root));
        Assert.True(byFull.Success);
        Assert.NotNull(byFull.Protocol);
        Assert.Equal("rollback", byFull.Protocol.Root.Name);
    }

    [Fact]
    public void UnknownRoute_FailsWithAvailableChildren() {
        var result = SchemaProjection.Select(Sample(), "deploy.nope", null);

        Assert.False(result.Success);
        Assert.Contains("rollback", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void NegativeDepth_Fails() {
        var result = SchemaProjection.Select(Sample(), null, -1);

        Assert.False(result.Success);
        Assert.Contains("--depth", result.Error, StringComparison.Ordinal);
    }

    private static int CountNodes(CommandNode node) {
        var total = 0;
        var pending = new Stack<CommandNode>();
        pending.Push(node);
        while (pending.Count > 0) {
            var current = pending.Pop();
            total++;
            foreach (var child in current.SubCommands)
                pending.Push(child);
        }
        return total;
    }
}
