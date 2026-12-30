namespace Guard.Tests.Hooks.Execution.Interception;

/// <summary>DSG080 B4：蜜蜂编译守卫 — 蜂群上下文命中 dotnet 构建或 YAML 非 .NET 构建动词即硬拒绝。</summary>
public sealed class SwarmBeeBuildGuardTests {
    private static SubAgentContext CreateBeeContext() => new() {
        AgentId = AgentId.From("agent-bee-build-test"),
        Role = AgentRole.Executor,
        Task = "bee",
        SwarmContext = new SwarmRuntimeContext {
            SwarmId = SwarmId.From("swarm_B1_1_test"),
            NodeId = BeeNodeId.From("n1"),
            Batch = 1,
            Variant = "code"
        }
    };

    [Theory]
    [InlineData("dotnet build src/App.csproj")]
    [InlineData("pwsh -Command \"dotnet test\"")]
    [InlineData("cd src && npm run build --silent")]
    [InlineData("cargo test --all")]
    [InlineData("make -j4")]
    public void Evaluate_BeeBuildCommand_DeniesWithSwarmNoBuild(string command) {
        var previous = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        var previousDeny = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION_BEE_BUILD_DENY");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "1");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_BEE_BUILD_DENY", "1");
        try {
            var guard = new SwarmBeeBuildGuard();
            var ctx = new GuardContext(SystemActuatorKind.Bash, "");
            using var scope = CreateBeeContext().EnterScope();

            guard.CanHandle(command, ctx).Should().BeTrue();
            var decision = guard.Evaluate(command, ctx);
            var denied = decision.Should().BeOfType<CommandDecision.Deny>().Subject;
            denied.Diagnostic.FormattedMessage.Should().Contain("[SWARM_NO_BUILD]");
            denied.Diagnostic.FormattedMessage.Should().Contain("next=");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previous);
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_BEE_BUILD_DENY", previousDeny);
        }
    }

    [Fact]
    public void Evaluate_BeeBuildCommand_WhenMasterSwitchOff_StillDeniesInFlightBee() {
        var previous = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        var previousDeny = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION_BEE_BUILD_DENY");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "0");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_BEE_BUILD_DENY", "1");
        try {
            var guard = new SwarmBeeBuildGuard();
            var ctx = new GuardContext(SystemActuatorKind.Bash, "");
            using var scope = CreateBeeContext().EnterScope();
            guard.CanHandle("dotnet build src/App.csproj", ctx).Should().BeTrue();
            guard.Evaluate("dotnet build src/App.csproj", ctx)
                .Should().BeOfType<CommandDecision.Deny>().Subject.Diagnostic.FormattedMessage
                .Should().Contain("[SWARM_NO_BUILD]");
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previous);
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION_BEE_BUILD_DENY", previousDeny);
        }
    }

    [Fact]
    public void Evaluate_MainAgentOrPlainCommand_Allows() {
        var previous = Environment.GetEnvironmentVariable("JCC_SWARM_FORMATION");
        Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", "1");
        try {
            var guard = new SwarmBeeBuildGuard();
            var ctx = new GuardContext(SystemActuatorKind.Bash, "");
            guard.CanHandle("dotnet build", ctx).Should().BeFalse();

            using var scope = CreateBeeContext().EnterScope();
            guard.CanHandle("git status", ctx).Should().BeFalse();
            guard.Evaluate("git status", ctx).Should().BeOfType<CommandDecision.Allow>();
        } finally {
            Environment.SetEnvironmentVariable("JCC_SWARM_FORMATION", previous);
        }
    }

    [Fact]
    public void HookGuardData_ContainsUniversalBuildVerbs() {
        HookGuardData.Default.BeeForbiddenBuildVerbs.Should().Contain("npm run build");
        HookGuardData.Default.BeeForbiddenBuildVerbs.Should().Contain("cargo build");
        HookGuardData.Default.BeeForbiddenBuildVerbs.Should().Contain("make");
    }
}