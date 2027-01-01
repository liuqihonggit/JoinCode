namespace JoinCode.Entry;

internal sealed partial class NonInteractivePromptStep : ServiceEntity, IMiddleware<StartupContext> {
    /// <summary>执行非交互模式提示词读取中间件 — 按 -p 文本 &gt; --file 文件 &gt; stdin 的优先级读取提示词并写入上下文，空提示词时短路终止管道</summary>
    /// <param name="context">启动上下文，用于存储读取到的提示词</param>
    /// <param name="next">下一个中间件委托</param>
    /// <param name="ct">取消令牌</param>
    public async Task InvokeAsync(StartupContext context, MiddlewareDelegate<StartupContext> next, CancellationToken ct) {
        Diag.WriteLine("[STEP] PromptStep start");
        var prompt = context.Options.Prompt;
        Diag.WriteLine($"[STEP] PromptStep options.Prompt={(string.IsNullOrWhiteSpace(prompt) ? "<null/empty>" : $"'{prompt}'")}");

        if (string.IsNullOrWhiteSpace(prompt)) {
            prompt = await ResolvePromptAsync(context, ct).ConfigureAwait(false);
            if (prompt is null) {
                Diag.WriteLine("[STEP] PromptStep file unreadable, short-circuit");
                return;
            }
        }

        if (string.IsNullOrWhiteSpace(prompt)) {
            context.ExitCode = (int)ExitCode.ArgumentParseError;
            context.StructuredError = new Cli.Output.CliStructuredError(
                "ARG_PROMPT_EMPTY", "提示词为空，请提供 -p 参数、--file 文件或通过 stdin 输入",
                hint: "用法: jcc -p \"你的问题\"、jcc --file prompt.txt 或 echo \"问题\" | jcc",
                retryable: false);
            if (context.OutputContract is null) {
                Cli.TerminalHelper.WriteLine("错误: 未提供提示词。");
                Cli.TerminalHelper.WriteLine("提示: 用法: jcc -p \"你的问题\"、jcc --file prompt.txt 或 echo \"问题\" | jcc");
            }
            Diag.WriteLine("[STEP] PromptStep empty, short-circuit");
            return;
        }

        context.NonInteractivePrompt = prompt;
        Diag.WriteLine("[STEP] PromptStep done, calling next");
        await next(context, ct).ConfigureAwait(false);
    }

    /// <summary>按 --file 文件优先、缺省回退 stdin 的顺序读取提示词；文件不可读返回 null 触发短路。</summary>
    private static async Task<string?> ResolvePromptAsync(StartupContext context, CancellationToken ct) {
        var promptFile = context.Options.PromptFile;
        if (!string.IsNullOrWhiteSpace(promptFile)) {
            return await ReadPromptFromFileAsync(context, promptFile, ct).ConfigureAwait(false);
        }

        Diag.WriteLine("[STEP] PromptStep reading from stdin...");
        var prompt = await System.Console.In.ReadToEndAsync(ct).ConfigureAwait(false);
        Diag.WriteLine($"[STEP] PromptStep stdin read, length={prompt?.Length ?? 0}");
        return prompt;
    }

    /// <summary>
    /// 从 <c>--file</c> 指定的 UTF-8 文本文件读取提示词；文件不存在或不可读时在上下文上写结构化错误并返回 <see langword="null"/>。
    /// <para>不回退 stdin 兜底：文件来源失败必须显式报错，避免脚本误把空 stdin 当成提示词。</para>
    /// </summary>
    private static async Task<string?> ReadPromptFromFileAsync(StartupContext context, string promptFile, CancellationToken ct) {
        if (!context.FileSystem.FileExists(promptFile)) {
            SetPromptFileError(context, promptFile, "文件不存在");
            return null;
        }

        string text;
        try {
            text = await context.FileSystem.ReadAllTextAsync(promptFile, Encoding.UTF8, ct).ConfigureAwait(false);
        } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) {
            SetPromptFileError(context, promptFile, $"无法读取文件: {ex.Message}");
            return null;
        }

        // StreamReader 通常已剥除 BOM；此处兜底去掉残留的 UTF-8 BOM 字符。
        if (text.Length > 0 && text[0] == '\uFEFF') {
            text = text[1..];
        }

        Diag.WriteLine($"[STEP] PromptStep file read, length={text.Length}");
        return text;
    }

    /// <summary>记录提示词文件不可读的结构化错误并落退出码，由 NonInteractiveModeRunner 统一输出。</summary>
    private static void SetPromptFileError(StartupContext context, string promptFile, string detail) {
        context.ExitCode = (int)ExitCode.ArgumentParseError;
        context.StructuredError = new Cli.Output.CliStructuredError(
            "ARG_PROMPT_FILE_UNREADABLE", $"提示词文件不可读: {promptFile}（{detail}）",
            hint: "用法: jcc --file prompt.txt，或 jcc -p \"你的问题\"",
            retryable: false);
        if (context.OutputContract is null) {
            Cli.TerminalHelper.WriteLine($"错误: 提示词文件不可读: {promptFile}（{detail}）");
            Cli.TerminalHelper.WriteLine("提示: 用法: jcc --file prompt.txt，或 jcc -p \"你的问题\"");
        }
    }
}
