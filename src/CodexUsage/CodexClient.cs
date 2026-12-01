using System.Diagnostics;
using System.Text.Json;

internal static class CodexClient
{
    public static async Task<AccountUsage> ReadAsync(Action<string?> identifyPool)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var start = new ProcessStartInfo(ResolveExecutable(), "app-server --listen stdio://")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = new Process { StartInfo = start };
        process.ErrorDataReceived += (_, _) => { };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode is 2 or 3)
        {
            throw new InvalidOperationException("找不到 Codex CLI。请安装后重新打开工具。");
        }
        process.BeginErrorReadLine();
        try
        {
            await Send(new { id = 1, method = "initialize", @params = new { clientInfo = new { name = "codex_usage_monitor", version = "0.1.0" } } });
            await Receive(1);
            await Send(new { method = "initialized" });
            await Send(new { id = 2, method = "account/read", @params = new { refreshToken = false } });
            var account = await Receive(2);
            if (!account.TryGetProperty("account", out var value) || value.ValueKind == JsonValueKind.Null ||
                value.TryGetProperty("type", out var kind) && kind.GetString() == "apiKey")
            {
                identifyPool(null);
                throw new InvalidOperationException("请先在 Codex CLI 中登录 ChatGPT 账号。");
            }
            identifyPool(CreditsDay.PoolKey(value));
            await Send(new { id = 3, method = "account/rateLimits/read" });
            return AccountUsage.Parse(await Receive(3));
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
        }

        async Task Send(object request)
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
        }

        async Task<JsonElement> Receive(int id)
        {
            while (await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
            {
                using var message = JsonDocument.Parse(line);
                var root = message.RootElement;
                if (root.TryGetProperty("id", out var responseId) && responseId.ValueKind == JsonValueKind.Number &&
                    responseId.TryGetInt32(out var response) && response == id)
                {
                    if (root.TryGetProperty("result", out var result))
                        return result.Clone();
                    throw new InvalidOperationException("Codex 暂时无法返回账号用量。");
                }
            }
            throw new InvalidOperationException("Codex 用量接口已断开。");
        }
    }

    internal static string ResolveExecutable()
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var path = directory.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(path)) continue;
            var candidate = Path.Combine(path, "codex.exe");
            if (File.Exists(candidate)) return candidate;
        }

        var bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAI", "Codex", "bin");
        try
        {
            var flat = Path.Combine(bin, "codex.exe");
            if (File.Exists(flat)) return flat;
            return Directory.EnumerateDirectories(bin)
                .Select(directory => new FileInfo(Path.Combine(directory, "codex.exe")))
                .Where(executable => executable.Exists)
                .OrderByDescending(executable => executable.LastWriteTimeUtc)
                .FirstOrDefault()?.FullName
                ?? throw new InvalidOperationException("找不到 Codex CLI。请安装后重新打开工具。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("找不到 Codex CLI。请安装后重新打开工具。");
        }
    }
}
