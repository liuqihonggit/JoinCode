#requires -Version 7.0
<#
.SYNOPSIS
    本地 Mock LLM 端点 — 按场景返回 200 流 / 500 / 畸形 JSON / 挂起 / 断连，并记录请求数。

.DESCRIPTION
    TASK170 P5 D1/D2 的注入器。仅监听 127.0.0.1，收到请求即把 "METHOD PATH" 追加到 -MarkerFile，
    便于断言「请求是否真的到达本地」（而不是被上层供应商配置吃掉）。

.PARAMETER Port
    监听端口。
.PARAMETER Mode
    ok | status500 | malformed | hang | close。
.PARAMETER MarkerFile
    请求记录文件（每行一次请求）。
.PARAMETER Seconds
    最长存活秒数，超时自行退出（脚本结束时也会被父进程杀掉）。
#>
[CmdletBinding()]
param(
    [int]$Port = 18099,
    [ValidateSet("ok", "status500", "malformed", "hang", "close")][string]$Mode = "ok",
    [string]$MarkerFile,
    [int]$Seconds = 60
)
$ErrorActionPreference = "Stop"
if (-not $MarkerFile) { $MarkerFile = Join-Path $env:TEMP "mock-endpoint-$Port.marker" }
[System.IO.File]::WriteAllText($MarkerFile, "", [System.Text.UTF8Encoding]::new($false))

$listener = [System.Net.HttpListener]::new()
$listener.Prefixes.Add("http://127.0.0.1:$Port/")
$listener.Start()
Write-Host "[MOCK] listening 127.0.0.1:$Port mode=$Mode"

function Write-Marker([string]$text) {
    [System.IO.File]::AppendAllText($MarkerFile, $text + "`n", [System.Text.UTF8Encoding]::new($false))
}

function Write-Sse($stream) {
    $chunks = @(
        'data: {"id":"mock-1","object":"chat.completion.chunk","created":0,"model":"deepseek-chat","choices":[{"index":0,"delta":{"role":"assistant","content":"pong"},"finish_reason":null}]}',
        'data: {"id":"mock-1","object":"chat.completion.chunk","created":0,"model":"deepseek-chat","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}',
        'data: [DONE]'
    )
    foreach ($c in $chunks) {
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($c + "`n`n")
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Flush()
    }
}

$deadline = (Get-Date).AddSeconds($Seconds)
try {
    while ((Get-Date) -lt $deadline -and $listener.IsListening) {
        $ctx = $listener.GetContext()
        $req = $ctx.Request
        Write-Marker ("{0} {1}" -f $req.HttpMethod, $req.Url.AbsolutePath)

        if ($req.HasEntityBody) {
            $reader = [System.IO.StreamReader]::new($req.InputStream)
            $null = $reader.ReadToEnd()
            $reader.Dispose()
        }

        # /models 是启动期的模型列表探测，任何模式下都给合法 JSON，避免把 D 用例污染成「模型列表失败」。
        if ($req.Url.AbsolutePath -match "/models$") {
            $bytes = [System.Text.Encoding]::UTF8.GetBytes('{"object":"list","data":[{"id":"deepseek-chat","object":"model"}]}')
            $ctx.Response.StatusCode = 200
            $ctx.Response.ContentType = "application/json"
            $ctx.Response.ContentLength64 = $bytes.Length
            $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
            $ctx.Response.Close()
            continue
        }

        switch ($Mode) {
            "close" {
                try { $ctx.Response.Abort() } catch { }
            }
            "hang" {
                Start-Sleep -Seconds 40
                try { $ctx.Response.Abort() } catch { }
            }
            "status500" {
                $bytes = [System.Text.Encoding]::UTF8.GetBytes('{"error":{"message":"mock 500","type":"mock_error"}}')
                $ctx.Response.StatusCode = 500
                $ctx.Response.ContentType = "application/json"
                $ctx.Response.ContentLength64 = $bytes.Length
                $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
                $ctx.Response.Close()
            }
            "malformed" {
                $bytes = [System.Text.Encoding]::UTF8.GetBytes('{"choices":[{"delta":{"content": "unterminated')
                $ctx.Response.StatusCode = 200
                $ctx.Response.ContentType = "application/json"
                $ctx.Response.ContentLength64 = $bytes.Length
                $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
                $ctx.Response.Close()
            }
            default {
                $ctx.Response.StatusCode = 200
                $ctx.Response.ContentType = "text/event-stream"
                $ctx.Response.SendChunked = $true
                Write-Sse $ctx.Response.OutputStream
                $ctx.Response.Close()
            }
        }
    }
} finally {
    try { $listener.Stop() } catch { }
}
