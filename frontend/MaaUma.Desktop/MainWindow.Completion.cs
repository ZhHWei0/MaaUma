using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace MaaUma.Desktop;

public partial class MainWindow
{
    private void ShowCompletion(object sender, RoutedEventArgs e)
    {
        editingCompletion = true;
        RenderTasks();
        RenderOptions();
        OptionsScroll.ScrollToTop();
    }

    private void UpdateCompletionSummary()
    {
        var action = CurrentCompletion;
        CompletionSummary.Text = (oneTimeCompletion is not null ? "仅当次 · " : "") + (action.IsEmpty ? "无动作" : action.Summary);
        CompletionGear.SetResourceReference(ForegroundProperty, editingCompletion ? "Accent" : "Muted");
        CompletionEntry.SetResourceReference(Border.BorderBrushProperty, editingCompletion ? "Accent" : "Line");
    }

    private void RenderCompletion()
    {
        TaskOptions.Children.Add(new TextBlock { Text = "完成后", FontSize = 21, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 6) });
        TaskOptions.Children.Add(Description("仅在全部勾选的任务成功完成后执行。手动停止、任务失败或连接异常时不执行。"));
        var idle = operation is null;
        var header = new DockPanel { Margin = new(0, 10, 0, 6) };
        var clear = new Button { Content = "清空", IsEnabled = idle, Margin = new(8, 0, 0, 0), Padding = new(12, 4, 12, 4) };
        DockPanel.SetDock(clear, Dock.Right);
        clear.Click += (_, _) => SetCompletion(new());
        header.Children.Add(clear);
        var once = new CheckBox { Content = "仅当次", IsChecked = oneTimeCompletion is not null, IsEnabled = idle,
            ToolTip = "临时设置只用于下一次开始任务，开始后恢复长期设置。" };
        once.Click += (_, _) =>
        {
            oneTimeCompletion = once.IsChecked == true ? CurrentCompletion : null;
            UpdateCompletionSummary();
            RenderOptions();
        };
        header.Children.Add(once);
        TaskOptions.Children.Add(header);
        var line = new Border { Height = 1, Margin = new(0, 2, 0, 7) };
        line.SetResourceReference(BackgroundProperty, "Line");
        TaskOptions.Children.Add(line);

        var value = CurrentCompletion;
        AddAction("返回模拟器主屏幕", value.ReturnHome, active => CurrentCompletion with { ReturnHome = active }, "按 Android Home 键，游戏不一定退出。");
        AddAction("退出赛马娘", value.CloseGame, active => CurrentCompletion with { CloseGame = active }, "仅停止赛马娘进程，不影响其他应用。");
        AddAction("退出模拟器", value.CloseEmulator, active => CurrentCompletion with { CloseEmulator = active }, "目前支持能验证实例的 MuMu 和 Android Studio 模拟器；其他类型不做猜测或批量关闭。");
        AddAction("退出 MaaUma", value.CloseFrontend, active => CurrentCompletion with { CloseFrontend = active }, "其他已选动作成功后关闭本前端；日志保存在 debug/maauma-frontend.log。");
        TaskOptions.Children.Add(Description("按以上顺序执行。仅关闭本次连接的设备；若关闭失败，保留前端与日志。"));

        void AddAction(string title, bool isChecked, Func<bool, CompletionActions> update, string hint)
        {
            var toggle = new CheckBox { Content = title, IsEnabled = idle, IsChecked = isChecked };
            AutomationProperties.SetName(toggle, title);
            toggle.Click += (_, _) => SetCompletion(update(toggle.IsChecked == true));
            TaskOptions.Children.Add(toggle);
            var detail = Description(hint);
            detail.Margin = new(27, 0, 0, 8);
            TaskOptions.Children.Add(detail);
        }
    }

    private void SetCompletion(CompletionActions actions)
    {
        if (operation is not null) return;
        if (oneTimeCompletion is not null) oneTimeCompletion = actions;
        else { preferences.Completion = actions; Save(); }
        UpdateCompletionSummary();
        RenderOptions();
    }
}
