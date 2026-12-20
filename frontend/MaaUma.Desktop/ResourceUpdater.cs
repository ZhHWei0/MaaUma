using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MaaUma.Desktop;

internal sealed record ResourceRelease(string Version, Uri Download, long Size, byte[] Digest);

internal static class ResourceFeed
{
    private const string Repository = "ZhHWei0/MaaUma";
    private const string Latest = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };
    internal const long MaxArchive = 256L * 1024 * 1024;

    internal static Version StableVersion(string? value) => value is not null &&
        Regex.IsMatch(value, @"\Av?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z") &&
        Version.TryParse(value.TrimStart('v'), out var version) ? version :
        throw new InvalidDataException("更新仅支持三段式正式版本（例如 v0.3.1）。预发行版请通过完整包升级。");

    internal static async Task<ResourceRelease?> CheckAsync(string installed)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var request = new HttpRequestMessage(HttpMethod.Get, Latest);
        request.Headers.UserAgent.ParseAdd("MaaUma-Desktop/1.0");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var release = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
        return FindUpdate(release.RootElement, installed);
    }

    internal static ResourceRelease? FindUpdate(JsonElement release, string installed)
    {
        var tag = release.GetProperty("tag_name").GetString();
        var version = StableVersion(tag);
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("GitHub 没有返回可用的正式发行版。");
        if (version <= StableVersion(installed)) return null;
        var name = $"MaaUma-v{version}-resource-win-x64.zip";
        var expected = new Uri($"https://github.com/{Repository}/releases/download/v{version}/{name}");
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name) continue;
            var digest = asset.TryGetProperty("digest", out var hash) ? hash.GetString() : null;
            var size = asset.GetProperty("size").GetInt64();
            if (size <= 0 || size > MaxArchive || digest is null ||
                !Regex.IsMatch(digest, @"\Asha256:[0-9a-fA-F]{64}\z") ||
                !string.Equals(asset.GetProperty("browser_download_url").GetString(), expected.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("GitHub 资源附件的地址、大小或 SHA-256 校验信息无效，已拒绝安装。");
            return new(version.ToString(), expected, size, Convert.FromHexString(digest[7..]));
        }
        throw new InvalidDataException($"发现 v{version}，但没有官方资源更新 ZIP。请在项目发布页查看升级说明。");
    }

    internal static async Task DownloadAsync(ResourceRelease release, string path, IProgress<int>? progress)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var token = timeout.Token;
        var address = release.Download;
        for (var redirects = 0; redirects <= 4; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd("MaaUma-Desktop/1.0");
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                if (response.Headers.Location is not { } location) break;
                address = new Uri(address, location);
                if (address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort || address.UserInfo.Length != 0 ||
                    address.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new InvalidDataException("GitHub 下载跳转到了不受信任的地址，已停止下载。");
                continue;
            }
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(token);
            await using var file = new FileStream(path, FileMode.Truncate, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long received = 0;
            int lastPercent = -1;
            while (await source.ReadAsync(buffer, token) is var count && count > 0)
            {
                received += count;
                if (received > release.Size) throw new InvalidDataException("下载大小与官方附件不符。");
                sha.AppendData(buffer, 0, count);
                await file.WriteAsync(buffer.AsMemory(0, count), token);
                int percent = (int)(received * 100 / release.Size);
                if (percent != lastPercent) progress?.Report(lastPercent = percent);
            }
            if (received != release.Size || !CryptographicOperations.FixedTimeEquals(sha.GetHashAndReset(), release.Digest))
                throw new InvalidDataException("下载不完整或 SHA-256 校验失败，已拒绝安装。");
            return;
        }
        throw new InvalidDataException("GitHub 下载重定向失败。");
    }
}

internal sealed class ResourceInstaller(string root)
{
    private static readonly string[] Managed = ["interface.json", "resource", "agent"];
    private string Transaction => Path.Combine(root, ".maauma-resource-update");
    private string Discarded => Path.Combine(root, ".maauma-resource-cleanup");
    private string Stage => Path.Combine(Transaction, "stage");
    private string Backup => Path.Combine(Transaction, "backup");
    private string Pending => Path.Combine(Transaction, "pending");
    private string Committed => Path.Combine(Transaction, "committed");

    internal void Recover()
    {
        TryCleanup(Discarded);
        if (!Directory.Exists(Transaction)) return;
        RequireRealDirectory(Transaction);
        if (File.Exists(Pending) && !File.Exists(Committed))
        {
            RequireRealDirectory(Backup);
            RequireRealDirectory(Stage);
            foreach (var name in Managed.Reverse())
            {
                var saved = Path.Combine(Backup, name);
                if (!Exists(saved)) continue; // Not yet swapped, or already restored.
                var target = Path.Combine(root, name);
                if (Exists(target)) Move(name, target, Path.Combine(Stage, name));
                Move(name, saved, target);
            }
        }
        // Rename atomically before deleting: a partial cleanup must never look like an interrupted install.
        if (!Directory.Exists(Discarded))
        {
            Directory.Move(Transaction, Discarded);
            TryCleanup(Discarded);
        }
        else if (File.Exists(Pending) && !File.Exists(Committed))
            throw new IOException("无法清理上次更新的备份。请检查目录权限并重启 MaaUma。");
    }

    internal async Task<ProjectInterface> InstallAsync(string archive, string installed, string? expected,
        Func<Task> validate)
    {
        Recover();
        if (Directory.Exists(Transaction)) throw new IOException("请先清理上次更新的临时目录，再试一次。");
        Directory.CreateDirectory(Stage);
        try
        {
            Extract(archive, Stage);
            var updated = Storage.LoadInterface(Stage);
            var incoming = ResourceFeed.StableVersion(updated.Version);
            if (expected is not null && incoming != ResourceFeed.StableVersion(expected))
                throw new InvalidDataException("资源包内的版本与 GitHub 发行版本不一致。");
            if (incoming <= ResourceFeed.StableVersion(installed))
                throw new InvalidDataException($"资源包版本 v{incoming} 不高于当前版 v{installed}，不覆盖现有资源。");
            ValidateLayout(updated);
            Directory.CreateDirectory(Backup);
            using (var marker = File.Create(Pending)) marker.Flush(flushToDisk: true);
            foreach (var name in Managed)
            {
                Move(name, Path.Combine(root, name), Path.Combine(Backup, name));
                Move(name, Path.Combine(Stage, name), Path.Combine(root, name));
            }
            await validate().ConfigureAwait(false);
            File.Move(Pending, Committed);
            // The update has committed; any cleanup failure can be retried next time.
            try { Recover(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return updated;
        }
        catch (Exception original)
        {
            try { Recover(); }
            catch (Exception recovery)
            {
                throw new ResourceRecoveryException("更新未完成且无法自动恢复。请关闭程序，解除文件占用或修复目录权限后重开。", new AggregateException(original, recovery));
            }
            throw;
        }
    }

    private void ValidateLayout(ProjectInterface updated)
    {
        if (!string.Equals(updated.Name, "MaaUma", StringComparison.Ordinal) || updated.Task.All(t => t.IsTest) ||
            !File.Exists(Path.Combine(Stage, "agent", "main.py")) ||
            !Directory.Exists(Path.Combine(Stage, "resource", "pipeline")) ||
            new[] { "det.onnx", "rec.onnx", "keys.txt" }.Any(file => !File.Exists(Path.Combine(Stage, "resource", "model", "ocr", file))))
            throw new InvalidDataException("不是完整、兼容的 MaaUma 资源更新包。");
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Stage, "interface.json")));
        var data = document.RootElement;
        var bundles = data.GetProperty("resource")[0].GetProperty("path");
        var agent = data.GetProperty("agent");
        if (bundles.GetArrayLength() != 1 || bundles[0].GetString() != "./resource" ||
            agent.GetProperty("child_exec").GetString() != "./python/python.exe" ||
            !agent.GetProperty("child_args").EnumerateArray().Select(arg => arg.GetString()).SequenceEqual(["-B", "-u", "./agent/main.py"]))
            throw new InvalidDataException("资源包要求不同的运行布局，请安装完整便携包。");
        foreach (var name in Managed)
        {
            if (name == "interface.json")
            {
                if ((File.GetAttributes(Path.Combine(root, name)) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("不能更新通过链接引用的 interface.json。");
            }
            else RequireRealDirectory(Path.Combine(root, name));
        }
    }

    private static void Extract(string archive, string stage)
    {
        using var file = File.OpenRead(archive);
        if (file.Length > ResourceFeed.MaxArchive) throw new InvalidDataException("资源包过大。");
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (zip.Entries.Count > 30_000) throw new InvalidDataException("资源包内文件过多。");
        long remaining = 1024L * 1024 * 1024;
        var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            var directory = entry.FullName.EndsWith('/');
            var name = directory ? entry.FullName[..^1] : entry.FullName;
            var parts = name.Split('/');
            if (!entries.Add(name) || parts.Any(UnsafeSegment) || parts[0] is not ("interface.json" or "resource" or "agent") ||
                (parts[0] == "interface.json" ? directory || parts.Length != 1 : !directory && parts.Length < 2) ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("ZIP 包含不安全的路径，或不是独立的 MaaUma 资源更新 ZIP。");
            var target = Path.Combine(stage, Path.Combine(parts));
            if (directory) Directory.CreateDirectory(target);
            else
            {
                remaining -= entry.Length;
                if (remaining < 0) throw new InvalidDataException("资源包解压体积超出限制。");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var source = entry.Open();
                using var output = new FileStream(target, FileMode.CreateNew);
                var buffer = new byte[81920];
                long written = 0;
                int count;
                while ((count = source.Read(buffer)) != 0)
                {
                    written += count;
                    if (written > entry.Length) throw new InvalidDataException("ZIP 文件大小不一致。");
                    output.Write(buffer, 0, count);
                }
                if (written != entry.Length) throw new InvalidDataException("ZIP 文件不完整。");
            }
        }
    }

    private static bool UnsafeSegment(string part) => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
        part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Regex.IsMatch(part.Split('.')[0].TrimEnd(' '),
            @"\A(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static void Move(string name, string from, string to)
    {
        if (name == "interface.json") File.Move(from, to);
        else Directory.Move(from, to);
    }

    private static void RequireRealDirectory(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
            throw new IOException("更新需要普通的本地目录，不能使用符号链接或目录联接。");
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static void TryCleanup(string path)
    {
        if (!Directory.Exists(path)) return;
        try { RequireRealDirectory(path); Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed class ResourceRecoveryException(string message, Exception inner) : IOException(message, inner);
