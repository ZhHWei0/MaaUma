using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;

namespace MaaUma.Desktop;

public partial class MainWindow
{
    private bool resourceRecoveryRequired;

    private void UpdateResourceVersion()
    {
        VersionLabel.Text = $"MaaUma {project.Version}  ·  独立前端预览";
        ResourceVersion.Text = $"当前任务资源：v{project.Version.TrimStart('v')}";
    }

    private async void CheckResources(object sender, RoutedEventArgs e)
    {
        await WithResourceUpdate("正在检查 GitHub 正式发行版…", async () =>
        {
            var release = await ResourceFeed.CheckAsync(project.Version);
            if (release is null)
            {
                ResourceUpdateStatus.Text = "GitHub 暂无比当前版本更新的正式发行版。";
                return;
            }
            if (MessageBox.Show(this, $"发现资源更新 v{release.Version}（{release.Size / 1024.0 / 1024.0:F1} MiB）。\n" +
                "下载安装会替换任务资源和 Agent，不会覆盖个人设置。现在安装吗？", "资源更新",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                ResourceUpdateStatus.Text = $"发现资源更新 v{release.Version}，尚未安装。";
                return;
            }
            var archive = Path.GetTempFileName();
            var downloading = true;
            try
            {
                ResourceUpdateStatus.Text = "正在下载官方资源包…";
                await ResourceFeed.DownloadAsync(release, archive, new Progress<int>(percent =>
                {
                    if (downloading) ResourceUpdateStatus.Text = $"正在下载官方资源包… {percent}%";
                }));
                downloading = false;
                await ApplyResourceArchive(archive, release.Version);
            }
            finally
            {
                downloading = false;
                try { File.Delete(archive); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        });
    }

    private async void ImportResources(object sender, RoutedEventArgs e)
    {
        if (operation is not null || resourceRecoveryRequired) return;
        var picker = new OpenFileDialog { Title = "选择官方 MaaUma 资源更新包", Filter = "资源更新包 (*.zip)|*.zip" };
        if (picker.ShowDialog(this) != true || MessageBox.Show(this,
            "资源包包含会执行的 Python Agent。请只安装从 MaaUma 官方发布页取得的资源更新 ZIP。\n确定此文件可信并继续吗？",
            "从本地 ZIP 更新", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await WithResourceUpdate("正在读取本地资源包…", () => ApplyResourceArchive(picker.FileName, null));
    }

    private async Task ApplyResourceArchive(string archive, string? expected)
    {
        ResourceUpdateStatus.Text = "正在安装并验证资源，不会连接模拟器…";
        var installedVersion = project.Version;
        var selected = current?.Name;
        project = await Task.Run(() => new ResourceInstaller(Storage.Root).InstallAsync(archive, installedVersion, expected, ValidateInstalledResources));
        var resolved = ResolveVisibleTasks(project.Task, preferences);
        tasks.Clear();
        tasks.AddRange(resolved);
        current = tasks.Find(task => task.Name == selected) ?? tasks.FirstOrDefault();
        UpdateResourceVersion();
        ResourceUpdateStatus.Text = $"已安装 v{project.Version.TrimStart('v')}，任务列表已刷新，无需重启。";
    }

    private async Task ValidateInstalledResources()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var result = await engine.Execute(new("probe"), _ => { }, timeout.Token);
        if (result.Status != "ok") throw new InvalidDataException("新资源无法在当前运行时加载，已恢复旧资源。" +
            (result.Message is null ? "" : "\n" + result.Message));
    }

    private async Task WithResourceUpdate(string message, Func<Task> update)
    {
        if (operation is not null || resourceRecoveryRequired) return;
        operation = "update";
        Status.Text = "正在处理资源更新…";
        ResourceUpdateStatus.Text = message;
        RenderTasks();
        RenderOptions();
        try
        {
            await update();
            Status.Text = "资源更新操作已完成。";
        }
        catch (ResourceRecoveryException ex)
        {
            resourceRecoveryRequired = true;
            Status.Text = "需要重启并恢复资源 · 请查看设置";
            ResourceUpdateStatus.Text = ex.Message;
        }
        catch (Exception ex)
        {
            Status.Text = "资源更新未完成 · 请查看设置";
            ResourceUpdateStatus.Text = ex switch
            {
                HttpRequestException => "无法访问 GitHub：" + ex.Message + "。也可使用官方本地资源 ZIP 更新。",
                OperationCanceledException => "操作超时，未安装新资源。请重试或检查网络与运行目录。",
                _ => "未安装新资源：" + ex.Message,
            };
        }
        finally
        {
            operation = null;
            RenderTasks();
            RenderOptions();
        }
    }

    private void OpenResourceReleases(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/ZhHWei0/MaaUma/releases") { UseShellExecute = true }); }
        catch (Win32Exception) { ResourceUpdateStatus.Text = "无法打开浏览器，请手动访问 GitHub 上的 MaaUma 发布页。"; }
    }
}
