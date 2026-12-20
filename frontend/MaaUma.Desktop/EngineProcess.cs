using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace MaaUma.Desktop;

internal sealed class EngineProcess
{
    private Process? process;
    private static readonly UTF8Encoding Utf8 = new(false);

    internal async Task<EngineResult> Execute(Request request, Action<EngineLog> log, CancellationToken token = default)
    {
        var info = new ProcessStartInfo(Path.Combine(Storage.Root, "python", "python.exe"))
        {
            WorkingDirectory = Storage.Root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
        };
        info.ArgumentList.Add("-B");
        info.ArgumentList.Add("-u");
        info.ArgumentList.Add(Path.Combine(Storage.Root, "engine", "worker.py"));
        using var child = Process.Start(info) ?? throw new IOException("无法启动执行引擎。");
        process = child;
        using var cancellation = token.Register(() =>
        {
            try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var diagnosticsTask = ReadDiagnostics(child.StandardError);
        try
        {
            var input = JsonSerializer.Serialize(request, Storage.Json);
            await child.StandardInput.WriteLineAsync(input);
            await child.StandardInput.FlushAsync();
            EngineResult? result = null;
            while (await child.StandardOutput.ReadLineAsync() is { } line)
            {
                if (!line.StartsWith('{')) continue;
                using var record = JsonDocument.Parse(line);
                var message = record.RootElement;
                if (!message.TryGetProperty("kind", out var kind)) continue;
                switch (kind.GetString())
                {
                    case "log":
                        log(EngineLog.Read(message));
                        break;
                    case "result":
                        result = message.Deserialize<EngineResult>(Storage.Json);
                        break;
                }
            }
            await child.WaitForExitAsync();
            var diagnostics = await diagnosticsTask;
            token.ThrowIfCancellationRequested();
            if (result is null || child.ExitCode != 0)
            {
                var hint = diagnostics.Count > 0 ? "\n" + diagnostics.Last() : "";
                return new("error", $"执行引擎异常退出（{child.ExitCode}）。{hint}", null);
            }
            return result;
        }
        finally
        {
            process = null;
            // Closing stdin also asks the worker to stop after any active native call returns.
            try { child.StandardInput.Close(); } catch (IOException) { }
            await child.WaitForExitAsync();
        }
    }

    internal async Task Stop()
    {
        if (process is not { HasExited: false } child) return;
        try
        {
            await child.StandardInput.WriteLineAsync("stop");
            await child.StandardInput.FlushAsync();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            // The operation completed while the stop request was in flight.
        }
    }

    private static async Task<Queue<string>> ReadDiagnostics(StreamReader stream)
    {
        var lines = new Queue<string>();
        while (await stream.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (lines.Count >= 8) lines.Dequeue();
            lines.Enqueue(line.Length <= 300 ? line : line[..300]);
        }
        return lines;
    }
}
