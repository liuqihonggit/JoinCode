namespace JoinCode.Updater;

/// <summary>jcc-update.exe 入口 — 独立于宿主进程的整包更新器（ADR 0254）。</summary>
internal static class Program {
    private static async Task<int> Main(string[] args) {
        if (ProtocolEntry.TryHandle(args, JccProtocolDocument.ProtocolText, out var protocolExitCode, includeHelpAndCompletion: true, includeConfigAndObject: true)) return protocolExitCode;
        if (args.Contains("--version")) {
            Console.WriteLine($"JoinCode v{typeof(Program).Assembly.GetName().Version}");
            return 0;
        }
        if (args.Length == 0 || args.Contains("--help") || args.Contains("-h")) {
            PrintUsage();
            return args.Length == 0 ? 2 : 0;
        }
        if (!UpdaterOptions.TryParse(args, out var options, out var error) || options is null) {
            Console.Error.WriteLine($"[jcc-update] 参数错误: {error}");
            PrintUsage();
            return 2;
        }
        return await UpdateInstaller.RunAsync(FileSystemFactory.Create(), options).ConfigureAwait(false);
    }

    private static void PrintUsage() => Console.WriteLine(
        "用法: jcc-update --wait-pid <pid> --zip <zipPath> --sha256 <hex> --target <dir> --restart <exeName> [--wait-seconds <n>] [--log <path>] | --version");
}
