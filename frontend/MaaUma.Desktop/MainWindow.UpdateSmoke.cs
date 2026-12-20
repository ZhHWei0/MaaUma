using System.IO;
using System.Text.Json;

namespace MaaUma.Desktop;

public partial class MainWindow
{
    internal async Task CheckResourceUpdate(string good, string broken, string unsafeArchive)
    {
        smokeCheck = true;
        static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        var root = Storage.Root;
        var oldVersion = project.Version;
        var oldConfig = File.ReadAllText(Path.Combine(root, "config", "maauma-preview.json"));
        var debugMarker = Path.Combine(root, "debug", "update-check.txt");
        var oldResource = Path.Combine(root, "resource", "old-version-marker.txt");
        File.WriteAllText(oldResource, "old resources");
        preferences.Enabled.Add("领取奖励");
        preferences.Order = ["领取奖励", "进入主界面"];

        // Model an interruption after moving one of the old roots away and replacing another.
        var transaction = Path.Combine(root, ".maauma-resource-update");
        var stage = Directory.CreateDirectory(Path.Combine(transaction, "stage")).FullName;
        var backup = Directory.CreateDirectory(Path.Combine(transaction, "backup")).FullName;
        File.WriteAllText(Path.Combine(transaction, "pending"), "");
        var liveInterface = Path.Combine(root, "interface.json");
        File.Move(liveInterface, Path.Combine(backup, "interface.json"));
        File.WriteAllText(liveInterface, "partially installed");
        Directory.Move(Path.Combine(root, "resource"), Path.Combine(backup, "resource"));
        Directory.CreateDirectory(Path.Combine(stage, "resource"));
        new ResourceInstaller(root).Recover();
        Require(Storage.LoadInterface().Version == oldVersion && File.Exists(oldResource) && !Directory.Exists(transaction),
            "Interrupted resource swaps must restore the original installation.");

        await WithResourceUpdate("test", () => ApplyResourceArchive(unsafeArchive, null));
        Require(ResourceUpdateStatus.Text.Contains("不安全") && !File.Exists(Path.Combine(root, "escaped.txt")) && File.Exists(oldResource),
            "Unsafe ZIP paths must be rejected before the swap.");

        await WithResourceUpdate("test", () => ApplyResourceArchive(broken, null));
        Require(ResourceUpdateStatus.Text.Contains("无法在当前运行时加载") && Storage.LoadInterface().Version == oldVersion &&
            File.Exists(oldResource) && !resourceRecoveryRequired, "A failed engine probe must roll back the archive.");

        await WithResourceUpdate("test", () => ApplyResourceArchive(good, null));
        var installed = Storage.LoadInterface().Version;
        Require(ResourceFeed.StableVersion(installed) > ResourceFeed.StableVersion(oldVersion) && installed == project.Version &&
            !File.Exists(oldResource) && ResourceVersion.Text.EndsWith(installed) && current is not null &&
            tasks.Take(2).Select(t => t.Name).SequenceEqual(["领取奖励", "进入主界面"]) && preferences.Enabled.Contains("领取奖励"),
            "A successful install must replace resources, refresh the UI, and retain the saved order and checks.");
        await WithResourceUpdate("test", () => ApplyResourceArchive(good, null));
        Require(ResourceUpdateStatus.Text.Contains("不高于") && Storage.LoadInterface().Version == installed,
            "An equal or older ZIP must not overwrite a working installation.");
        Require(File.ReadAllText(Path.Combine(root, "config", "maauma-preview.json")) == oldConfig &&
            File.ReadAllText(debugMarker) == "keep log", "An update must not overwrite saved settings or logs.");

        using var feed = JsonDocument.Parse("""
            {"tag_name":"v0.10.0","draft":false,"prerelease":false,"assets":[
              {"name":"MaaUma-v0.10.0-portable.zip"},
              {"name":"MaaUma-v0.10.0-resource-win-x64.zip","size":2048,
               "browser_download_url":"https://github.com/ZhHWei0/MaaUma/releases/download/v0.10.0/MaaUma-v0.10.0-resource-win-x64.zip",
               "digest":"sha256:0000000000000000000000000000000000000000000000000000000000000000"}]}
            """);
        Require(ResourceFeed.FindUpdate(feed.RootElement, "0.9.0") is { Version: "0.10.0", Size: 2048 } &&
            ResourceFeed.FindUpdate(feed.RootElement, "0.10.0") is null, "Release checks must compare numeric versions and choose only the resource attachment.");
    }
}
