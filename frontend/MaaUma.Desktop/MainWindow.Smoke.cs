using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MaaUma.Desktop;

public partial class MainWindow
{
    internal void CheckInterface(string? directory)
    {
        smokeCheck = true;
        void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

        string[] defaultOrder = ["进入主界面", "社团签到", "团队竞技场", "日常赛事安排", "限时售卖购买", "自动养成", "领取奖励"];
        Require(tasks.Select(t => t.Name).SequenceEqual(defaultOrder) && TaskRows.Children.Count == defaultOrder.Length,
            "The fresh preview must show only the seven regular tasks in default order.");
        var legacy = new Preferences { Order = ["领取奖励", "临时测试：传奇赛事选卡", "进入主界面"],
            Enabled = ["领取奖励", "临时测试：传奇赛事选卡"] };
        var restored = ResolveVisibleTasks(project.Task, legacy).Select(t => t.Name);
        Require(restored.SequenceEqual(defaultOrder.TakeLast(1).Concat(defaultOrder.SkipLast(1))) && legacy.Enabled.SetEquals(["领取奖励"]),
            "A saved custom order and checks must be preserved without restoring the hidden task.");

        var task = tasks.First(t => t.Name == "自动养成");
        preferences.Enabled.Clear();
        RenderTasks();
        var row = ((Border)TaskRows.Children[tasks.IndexOf(task)]).Child as Grid;
        var gear = (Button)row!.Children[1];
        gear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(current == task && preferences.Enabled.Count == 0, "Task settings must not enable the task.");
        var values = preferences.Options[task.Name];
        values["开启自动养成"] = "No";
        RenderOptions();
        Require(!TaskOptions.Children.OfType<StackPanel>().Any(panel => Equals(panel.Tag, "自动养成马娘")), "Inactive options must be hidden.");
        ChangeOption("开启自动养成", "Yes", values, false);
        Require(TaskOptions.Children.OfType<StackPanel>().Any(panel => Equals(panel.Tag, "自动养成马娘")), "Active nested option must be visible.");
        TaskChoiceList InlineChoice(string key) => TaskOptions.Children.OfType<StackPanel>()
            .Single(panel => Equals(panel.Tag, key)).Children.OfType<TaskChoiceList>().Single();
        var horse = InlineChoice("自动养成马娘");
        horse.IsExpanded = true;
        var listPanel = (DockPanel)((Border)horse.Content).Child;
        var search = listPanel.Children.OfType<TextBox>().Single();
        var list = listPanel.Children.OfType<ListBox>().Single();
        var choice = project.Option["自动养成马娘"].Cases[1];
        var count = list.Items.Count;
        search.Text = "__MaaUma_no_such_option__";
        Require(list.Items.Count == 0 && horse.IsExpanded && !values.ContainsKey("自动养成马娘"),
            "Filtering the inline list must not pick a choice.");
        search.Text = choice.Title;
        Require(list.Items.Contains(choice) && list.Items.Count < count, "Search must narrow the list without a modal dialog.");
        InlineChoice("自动养成剧本").IsExpanded = true;
        Require(!horse.IsExpanded, "Opening another option must fold the previous list.");
        horse.IsExpanded = true;
        horse.Commit(choice);
        Require(values["自动养成马娘"] == choice.Name && Equals(InlineChoice("自动养成马娘").Header, choice.Title),
            "Selecting a row must apply that choice directly and refresh the header.");
        SelectAllTasks(this, new RoutedEventArgs());
        Require(preferences.Enabled.SetEquals(defaultOrder), "Bulk selection must select only the visible tasks.");
        ClearTasks(this, new RoutedEventArgs());
        preferences.Enabled.UnionWith(new[] { "进入主界面", "自动养成", "日常赛事安排", "领取奖励" });
        RenderTasks();
        preferences.Mode = "dark";
        ApplyTheme();
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
            Capture("tasks-dark.png");
            InlineChoice("自动养成马娘").IsExpanded = true;
            Capture("tasks-choice-dark.png");
            InlineChoice("自动养成马娘").IsExpanded = false;
        }
        var originalOrder = tasks.ToArray();
        var first = originalOrder[0];
        var oldChecks = preferences.Enabled.ToHashSet();
        Require(ReorderTask(first, tasks.Count) && tasks[^1] == first, "Dropping after the last row must move the first task to the end.");
        Require(preferences.Order.SequenceEqual(tasks.Select(t => t.Name)), "Dragged order must be saved in preferences.");
        Require(first == tasks[^1] && ReorderTask(first, 0) && tasks.SequenceEqual(originalOrder), "Dropping before the first row must restore order.");
        Require(!ReorderTask(first, 1) && preferences.Enabled.SetEquals(oldChecks) && current == task, "Reordering must not change checks or selected settings.");
        operation = "run";
        Require(!ReorderTask(first, tasks.Count), "Running tasks must not be reordered.");
        operation = null;

        Require(logs.Count == 0 && !ExportLogButton.IsEnabled, "Task logs must start empty.");
        BeginRunLog();
        AddLog("上一轮测试");
        Require(ExportLogButton.IsEnabled && FormatRunLog().Contains("上一轮测试"), "Current-run logs must be exportable.");
        BeginRunLog();
        void EngineEvent(string json)
        {
            using var document = JsonDocument.Parse(json);
            RecordRunEvent(EngineLog.Read(document.RootElement));
        }
        AddLog("正在运行任务…");
        EngineEvent("""{"scope":"task","level":"info","message":"开始任务：团队竞技场"}""");
        EngineEvent("""{"scope":"detail","level":"info","message":"执行：团队竞技场_点击团队赛事"}""");
        EngineEvent("""{"level":"info","message":"未分类的引擎事件"}""");
        EngineEvent("""{"scope":"task","level":"info","message":"团队竞技场：竞技值不足，不再参赛。"}""");
        EngineEvent("""{"scope":"task","level":"success","message":"完成任务：团队竞技场"}""");
        AddLog("已完成全部勾选任务。", "success");
        string[] visible = ["正在运行任务…", "开始任务：团队竞技场", "团队竞技场：竞技值不足，不再参赛。",
            "完成任务：团队竞技场", "已完成全部勾选任务。"];
        Require(LogRows.Children.OfType<Border>().Select(row => ((TextBlock)((DockPanel)row.Child).Children[1]).Text)
            .SequenceEqual(visible), "Task milestones and useful notices must be shown without per-step diagnostics.");
        var exported = FormatRunLog();
        Require(exported.Contains("执行：团队竞技场_点击团队赛事") && exported.Contains("未分类的引擎事件") &&
            exported.Contains("竞技值不足") && !exported.Contains("上一轮测试"),
            "The current-run export must retain hidden diagnostics but exclude the previous run.");
        if (directory is not null) Capture("tasks-progress-dark.png");
        BeginRunLog();

        CompletionGear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(editingCompletion && preferences.Enabled.Count == 4, "Completion settings must not change the task queue.");
        SetCompletion(new(CloseGame: true, CloseEmulator: true, CloseFrontend: true));
        Require(CompletionSummary.Text.Contains("退出模拟器"), "Completion summary must show selected actions.");
        var checkbox = TaskOptions.Children.OfType<DockPanel>().Single().Children.OfType<CheckBox>().Single();
        checkbox.IsChecked = true;
        checkbox.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        SetCompletion(new(ReturnHome: true));
        Require(oneTimeCompletion?.ReturnHome == true && preferences.Completion.CloseEmulator, "One-time actions must not modify persistent actions.");
        checkbox = TaskOptions.Children.OfType<DockPanel>().Single().Children.OfType<CheckBox>().Single();
        checkbox.IsChecked = false;
        checkbox.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Require(oneTimeCompletion is null && CurrentCompletion.CloseEmulator, "Turning off one-time mode must restore persistent actions.");
        if (directory is not null) Capture("completion-dark.png");
        SetCompletion(new());
        Require(CurrentCompletion.IsEmpty && CompletionSummary.Text == "无动作", "Clear must restore no action.");
        gear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!editingCompletion, "Task gear must switch back to task settings.");
        SettingsTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(SettingsPage.IsVisible || SettingsPage.Visibility == Visibility.Visible, "Settings tab must reveal global settings.");
        preferences.Mode = "light";
        LightTheme.IsChecked = true;
        ApplyTheme();
        AccentPicker.IsExpanded = true;
        var previousAccent = preferences.Accent;
        AccentHue.Value = 180;
        SetAccentPosition(1, 1);
        Require(AccentInput.Text == "#00FFFF" && ((SolidColorBrush)AccentSwatch.Background).Color == Colors.Cyan &&
            preferences.Accent == previousAccent, "The color picker must preview a draft without saving it.");
        ApplyAccentButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var applied = ((SolidColorBrush)Application.Current.Resources["Accent"]).Color;
        Require(preferences.Accent == "#00FFFF" && ThemeContrast.Ratio(applied, Colors.White) >= 4.5,
            "Applying the picked color must save its hex value and retain readable contrast.");
        AccentInput.Text = "#9469d6";
        var roundTrip = FromHsv(AccentHue.Value, accentSaturation, accentBrightness);
        Require(roundTrip == ParseColor("#9469D6") && ((SolidColorBrush)AccentSwatch.Background).Color == roundTrip,
            "Typing hex must update the swatch and picker position.");
        ApplyAccentButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (directory is not null)
        {
            Capture("settings-color-picker-light.png");
            AccentPicker.IsExpanded = false;
            Capture("settings-light.png");
            SettingsPage.ScrollToEnd();
            Capture("settings-resource-update.png");
            SettingsPage.ScrollToTop();
            ShowPage(false);
            Capture("tasks-light.png");
        }

        void Capture(string name)
        {
            if (Content is not FrameworkElement root) throw new InvalidOperationException("Missing UI root.");
            const int width = 1148, height = 716;
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            image.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(directory!, name));
            png.Save(file);
        }
    }
}
