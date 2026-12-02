namespace JoinCode.Tests.Guard;

/// <summary>
/// <see cref="PsDangerousCmdletData"/> yml 解析契约 — 内嵌表可用、fail-closed 校验。
/// </summary>
public class PsDangerousCmdletDataTests {
    private const string MinimalYaml = """
        file_path_execution:
          - "invoke-command"
        dangerous_script_block:
          - "invoke-expression"
        module_loading:
          - "import-module"
        network:
          - "invoke-webrequest"
        alias_hijack:
          - "set-alias"
        wmi_cim:
          - "invoke-wmimethod"
        safe_script_block:
          - "where-object"
        downloader_names:
          - "iwr"
        scheduled_task:
          - "register-scheduledtask"
        env_write:
          - "set-item"
        runtime_state:
          - "set-variable"
        """;

    [Fact]
    public void Default_Should_Load_Embedded_Yml() {
        var data = JoinCode.Guard.Security.PowerShell.PsDangerousCmdletData.Default;
        data.FilePathExecution.Should().Contain("register-scheduledjob");
        data.DangerousScriptBlock.Should().Contain("enter-pssession");
        data.ModuleLoading.Should().Contain("install-module");
        data.Network.Should().Contain("invoke-restmethod");
        data.AliasHijack.Should().Contain("new-variable");
        data.WmiCim.Should().Contain("invoke-cimmethod");
        data.SafeScriptBlock.Should().Contain("group-object");
        data.DownloaderNames.Should().Contain("start-bitstransfer");
        data.ScheduledTask.Should().Contain("new-scheduledtaskaction");
        data.EnvWrite.Should().Contain("add-content");
        data.RuntimeState.Should().Contain("new-alias");
    }

    [Fact]
    public void PsDangerousCmdlets_Should_Delegate_To_Yml() {
        JoinCode.Guard.Security.PowerShell.PsDangerousCmdlets.FilePathExecution
            .Should().BeEquivalentTo(JoinCode.Guard.Security.PowerShell.PsDangerousCmdletData.Default.FilePathExecution);
        JoinCode.Guard.Security.PowerShell.PsDangerousCmdlets.RuntimeState
            .Should().BeEquivalentTo(JoinCode.Guard.Security.PowerShell.PsDangerousCmdletData.Default.RuntimeState);
    }

    [Fact]
    public void Parse_Should_Load_Custom_Tables() {
        var data = JoinCode.Guard.Security.PowerShell.PsDangerousCmdletData.Parse(MinimalYaml, "test");
        data.FilePathExecution.Should().Equal("invoke-command");
        data.EnvWrite.Should().Equal("set-item");
    }

    [Fact]
    public void Parse_Should_Fail_On_Missing_Table() {
        const string yaml = """
            file_path_execution:
              - "invoke-command"
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsDangerousCmdletData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*dangerous_script_block*");
    }

    [Fact]
    public void Parse_Should_Fail_On_Duplicate_Element() {
        const string yaml = """
            file_path_execution:
              - "invoke-command"
              - "INVOKE-COMMAND"
            dangerous_script_block:
              - "invoke-expression"
            module_loading:
              - "import-module"
            network:
              - "invoke-webrequest"
            alias_hijack:
              - "set-alias"
            wmi_cim:
              - "invoke-wmimethod"
            safe_script_block:
              - "where-object"
            downloader_names:
              - "iwr"
            scheduled_task:
              - "register-scheduledtask"
            env_write:
              - "set-item"
            runtime_state:
              - "set-variable"
            """;

        var act = () => JoinCode.Guard.Security.PowerShell.PsDangerousCmdletData.Parse(yaml, "test");
        act.Should().Throw<InvalidOperationException>().WithMessage("*YAML-PARSE*重复*");
    }
}
