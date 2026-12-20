using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace MaaUma.Desktop;

public partial class MainWindow : Window
{
    private readonly EngineProcess engine = new();
    private readonly List<LogLine> logs = [];
    private DateTime? runStarted;
    private readonly Preferences preferences;
    private readonly List<TaskDefinition> tasks;
    private ProjectInterface project;
    private readonly bool keepOriginalConfig;
    private TaskDefinition? current;
    private bool editingCompletion;
    private bool darkTheme;
    private CompletionActions? oneTimeCompletion;
    private CompletionActions CurrentCompletion => oneTimeCompletion ?? preferences.Completion ?? new();
    private string? operation;
    private bool loading = true, stopping, closeAfterStop, writingDevice, smokeCheck;
    private static readonly (string Name, string Color)[] Palette =
        [("蓝色", "#3989DF"), ("紫色", "#9469D6"), ("青绿", "#168672"), ("橙色", "#C66B2A"), ("玫红", "#C45B88")];

    internal MainWindow(ProjectInterface project)
    {
        this.project = project;
        InitializeComponent();
        var saved = Storage.LoadPreferences();
        preferences = saved.Preferences;
        keepOriginalConfig = saved.Warning is not null;
        tasks = ResolveVisibleTasks(project.Task, preferences);
        current = tasks.FirstOrDefault();
        UpdateResourceVersion();
        var selectedMode = preferences.Mode switch { "dark" => DarkTheme, "light" => LightTheme, _ => SystemTheme };
        selectedMode.IsChecked = true;
        AccentInput.Text = ValidHex(preferences.Accent) ? preferences.Accent : Palette[0].Color;
        InitializeAccentPicker();
        foreach (var (name, hex) in Palette)
        {
            var button = new Button { Tag = hex, Margin = new(0, 0, 6, 5) };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Border { Background = new SolidColorBrush(ParseColor(hex)), CornerRadius = new(6), Width = 12, Height = 12, Margin = new(0, 0, 7, 0) });
            row.Children.Add(new TextBlock { Text = name });
            button.Content = row;
            AutomationProperties.SetName(button, name + "强调色");
            button.Click += ChangeAccent;
            AccentButtons.Children.Add(button);
        }
        ApplyTheme();
        SourceInitialized += (_, _) => NativeCaption.Apply(this, darkTheme);
        Activated += (_, _) => { if (preferences.Mode == "system") ApplyTheme(); };
        AdbPath.LostKeyboardFocus += (_, _) => Save();
        AdbAddress.LostKeyboardFocus += (_, _) => Save();
        SetDevice(preferences.Device);
        loading = false;
        RenderTasks();
        RenderOptions();
        if (saved.Warning is { } warning)
        {
            Status.Text = warning;
            ConnectionResult.Text = warning;
        }
    }

    private static List<TaskDefinition> ResolveVisibleTasks(IEnumerable<TaskDefinition> catalog, Preferences settings)
    {
        var visible = catalog.Where(task => !task.IsTest).ToList();
        var byName = visible.ToDictionary(task => task.Name);
        settings.Enabled.IntersectWith(byName.Keys);
        return settings.Order.Concat(visible.Select(task => task.Name)).Where(byName.ContainsKey)
            .Distinct().Select(name => byName[name]).ToList();
    }

    private void Navigate(object sender, RoutedEventArgs e) => ShowPage(sender == SettingsTab);

    private void ShowPage(bool settings)
    {
        TasksTab.IsChecked = !settings;
        SettingsTab.IsChecked = settings;
        TasksPage.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        SettingsPage.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderTasks()
    {
        TaskRows.Children.Clear();
        foreach (var task in tasks)
        {
            var row = new Border { Background = Brushes.Transparent, CornerRadius = new(4), Margin = new(0, 0, 0, 2), BorderThickness = new(2, 0, 0, 0) };
            if (task == current && !editingCompletion)
            {
                row.SetResourceReference(Border.BorderBrushProperty, "Accent");
                row.SetResourceReference(Border.BackgroundProperty, "Hover");
            }
            var columns = new Grid { Margin = new(5, 0, 1, 0) };
            columns.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new() { Width = new(32) });
            columns.ColumnDefinitions.Insert(1, new() { Width = new(19) });
            var check = new CheckBox { Content = new TextBlock { Text = task.Title }, IsChecked = preferences.Enabled.Contains(task.Name), IsEnabled = operation is null };
            AutomationProperties.SetName(check, task.Title);
            check.Click += (_, _) =>
            {
                if (check.IsChecked == true) preferences.Enabled.Add(task.Name);
                else preferences.Enabled.Remove(task.Name);
                UpdateButtons();
                Save();
            };
            columns.Children.Add(check);
            var gear = new Button { Content = "\uE713", FontFamily = new("Segoe MDL2 Assets"), BorderThickness = new(0),
                Padding = new(0), FontSize = 16, ToolTip = task.Title + "设置" };
            gear.SetResourceReference(ForegroundProperty, task == current && !editingCompletion ? "Accent" : "Muted");
            AutomationProperties.SetName(gear, "编辑" + task.Title + "设置");
            gear.Click += (_, _) =>
            {
                current = task;
                editingCompletion = false;
                RenderTasks();
                RenderOptions();
                OptionsScroll.ScrollToTop();
            };
            Grid.SetColumn(gear, 2);
            columns.Children.Add(gear);
            var grip = CreateTaskGrip(operation is null);
            Grid.SetColumn(grip, 1);
            columns.Children.Add(grip);
            row.Child = columns;
            if (operation is null) EnableTaskDrag(row, check, grip, task);
            TaskRows.Children.Add(row);
        }
        UpdateButtons();
    }

    private void SelectAllTasks(object sender, RoutedEventArgs e)
    {
        preferences.Enabled.UnionWith(tasks.Select(task => task.Name));
        RenderTasks();
        Save();
    }

    private void ClearTasks(object sender, RoutedEventArgs e)
    {
        preferences.Enabled.Clear();
        RenderTasks();
        Save();
    }

    // insertionSlot identifies a gap in the original list, including before the first/after the last row.
    private bool ReorderTask(TaskDefinition task, int insertionSlot)
    {
        if (operation is not null || insertionSlot < 0 || insertionSlot > tasks.Count) return false;
        var from = tasks.IndexOf(task);
        if (from < 0) return false;
        var to = insertionSlot > from ? insertionSlot - 1 : insertionSlot;
        if (from == to) return false;
        tasks.RemoveAt(from);
        tasks.Insert(to, task);
        preferences.Order = tasks.Select(task => task.Name).ToList();
        RenderTasks();
        Save();
        return true;
    }

    private void RenderOptions()
    {
        TaskOptions.Children.Clear();
        if (editingCompletion) { RenderCompletion(); return; }
        if (current is not { } task) return;
        TaskOptions.Children.Add(new TextBlock { Text = task.Title, FontSize = 21, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 6) });
        if (task.Description is { Length: > 0 } description) TaskOptions.Children.Add(Description(description));
        if (task.Option is not { Count: > 0 } options)
        {
            TaskOptions.Children.Add(Description("此任务没有需要配置的选项。"));
            return;
        }
        if (!preferences.Options.TryGetValue(task.Name, out var values))
            preferences.Options[task.Name] = values = [];
        var visited = new HashSet<string>();
        foreach (var key in options) RenderOption(key, values, 0, visited);
    }

    private void RenderOption(string key, Dictionary<string, string> values, int depth, HashSet<string> visited)
    {
        if (!visited.Add(key) || !project.Option.TryGetValue(key, out var option)) return;
        var title = option.Label ?? key;
        var panel = new StackPanel { Margin = new(Math.Min(depth, 4) * 15, 10, 0, 2) };
        if (option.Type == "input")
        {
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
            var input = new TextBox { Text = values.GetValueOrDefault(key) ?? "", IsEnabled = operation is null };
            AutomationProperties.SetName(input, title);
            input.TextChanged += (_, _) => values[key] = input.Text;
            input.LostKeyboardFocus += (_, _) => Save();
            panel.Children.Add(input);
            panel.Tag = key;
            TaskOptions.Children.Add(panel);
            return;
        }
        var selected = option.Choose(values.GetValueOrDefault(key));
        if (option.Type == "switch" && option.Cases.Count == 2 && option.Cases.Any(c => c.Name == "Yes") && option.Cases.Any(c => c.Name == "No"))
        {
            var toggle = new CheckBox { Content = new TextBlock { Text = title }, IsChecked = selected.Name == "Yes",
                FontWeight = FontWeights.SemiBold, IsEnabled = operation is null };
            AutomationProperties.SetName(toggle, title);
            toggle.Click += (_, _) => ChangeOption(key, toggle.IsChecked == true ? "Yes" : "No", values, toggle.IsKeyboardFocusWithin);
            panel.Children.Add(toggle);
        }
        else
        {
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 6) });
            var picker = new TaskChoiceList(title, option.Cases, selected) { IsEnabled = operation is null };
            picker.Picked += choice => ChangeOption(key, choice.Name, values, true);
            picker.Expanded += (_, _) =>
            {
                foreach (var other in TaskOptions.Children.OfType<StackPanel>()
                             .SelectMany(section => section.Children.OfType<TaskChoiceList>()))
                    if (other != picker && other.IsExpanded) other.IsExpanded = false;
            };
            panel.Children.Add(picker);
        }
        if (option.Description is { Length: > 0 } description)
            panel.Children.Add(Description(description));
        panel.Tag = key;
        TaskOptions.Children.Add(panel);
        if (selected.Option is { } children)
            foreach (var child in children) RenderOption(child, values, depth + 1, visited);
    }

    private void ChangeOption(string key, string value, Dictionary<string, string> values, bool restoreFocus)
    {
        values[key] = value;
        var offset = OptionsScroll.VerticalOffset;
        RenderOptions();
        OptionsScroll.ScrollToVerticalOffset(offset);
        if (restoreFocus && TaskOptions.Children.OfType<StackPanel>().FirstOrDefault(panel => Equals(panel.Tag, key)) is { } row)
        {
            var control = row.Children.OfType<Control>().FirstOrDefault();
            if (control is TaskChoiceList choices) choices.FocusHeader();
            else control?.Focus();
        }
        Save();
    }

    private static TextBlock Description(string text)
    {
        var block = new TextBlock { Text = text, FontSize = 12, LineHeight = 19, Margin = new(0, 5, 0, 4) };
        block.SetResourceReference(StyleProperty, "MutedText");
        return block;
    }

    private async void StartOrStop(object sender, RoutedEventArgs e)
    {
        if (operation == "run") { await RequestStop(); return; }
        if (operation is not null || resourceRecoveryRequired) return;
        if (preferences.Device is not { } device || !Complete(device))
        {
            ShowPage(true);
            AdbPath.Focus();
            ConnectionResult.Text = "请先选择模拟器，或填写 ADB 路径和地址。";
            return;
        }
        var selected = tasks.Where(task => preferences.Enabled.Contains(task.Name)).Select(task => new TaskSelection(task.Name,
            preferences.Options.TryGetValue(task.Name, out var values) ? new(values) : [])).ToArray();
        if (selected.Length == 0) return;
        var completion = CurrentCompletion;
        if (oneTimeCompletion is not null)
        {
            oneTimeCompletion = null;
            UpdateCompletionSummary();
        }
        var result = await Execute(new("run", device, Tasks: selected, Completion: completion), "正在运行任务…");
        if (result.Status == "ok" && completion.CloseFrontend && !closeAfterStop)
        {
            AddLog("完成后：退出 MaaUma。", "success");
            Close();
        }
    }

    private async void DetectDevices(object sender, RoutedEventArgs e)
    {
        if (operation is not null || resourceRecoveryRequired) return;
        var path = AdbPath.Text.Trim().Trim('"');
        var result = await Execute(new("detect", AdbPath: File.Exists(path) ? path : null), "正在检测模拟器…");
        if (result.Status != "ok" || closeAfterStop) return;
        var devices = result.Devices ?? [];
        if (devices.Length == 0)
        {
            ConnectionResult.Text = "没有检测到模拟器。可手动填写 ADB 路径和地址，再测试连接。";
            return;
        }
        Device? device = devices[0];
        if (devices.Length > 1)
        {
            var picker = new Picker<Device>(this, "选择模拟器", devices, item => $"{item.Name} · {item.Address}  ({Path.GetFileName(item.AdbPath)})");
            device = picker.ShowDialog() == true ? picker.Value : null;
        }
        if (device is not null)
        {
            SetDevice(device);
            Save();
        }
        ConnectionResult.Text = device is null ? $"发现 {devices.Length} 个模拟器，未更改当前设备。" : "已选择模拟器，可点击「测试连接」确认。";
    }

    private async void TestDevice(object sender, RoutedEventArgs e)
    {
        if (operation is not null || resourceRecoveryRequired || preferences.Device is not { } device || !Complete(device)) return;
        await Execute(new("test", device), "正在测试连接…");
    }

    private async Task<EngineResult> Execute(Request request, string caption)
    {
        operation = request.Operation;
        stopping = false;
        Status.Text = caption;
        var isRun = operation == "run";
        if (isRun)
        {
            BeginRunLog();
            AddLog(caption);
            if (request.Completion is { IsEmpty: false } completion)
                AddLog("本次完成后：" + completion.Summary, showInProgress: false);
        }
        else ConnectionResult.Text = caption;
        RenderTasks();
        RenderOptions();
        EngineResult result;
        try
        {
            result = await engine.Execute(request, entry =>
            {
                if (isRun) RecordRunEvent(entry);
                else ConnectionResult.Text = entry.Message;
            });
        }
        catch (Exception ex) { result = new("error", "无法完成操作：" + ex.Message, null); }
        if (request.Operation == "run" && stopping && result.Status == "ok") result = new("stopped", null, null);
        var summary = result.Status switch
        {
            "ok" when request.Operation == "run" => "已完成全部勾选任务。",
            "ok" when request.Operation == "test" => "连接与截图测试通过。运行任务时会重新连接。",
            "ok" => $"检测完成：发现 {result.Devices?.Length ?? 0} 个模拟器。",
            "stopped" => "已停止。",
            _ => result.Message ?? "操作失败，请查看运行日志。",
        };
        if (isRun) AddLog(summary, result.Status switch { "ok" => "success", "stopped" => "info", _ => "error" });
        else ConnectionResult.Text = summary;
        Status.Text = result.Status == "error" ? (isRun ? "本轮任务未完成 · 详情可导出日志" : "连接操作失败 · 请查看设置") : summary;
        operation = null;
        stopping = false;
        RenderTasks();
        RenderOptions();
        if (closeAfterStop) _ = Dispatcher.BeginInvoke(new Action(Close));
        return result;
    }

    private async Task RequestStop()
    {
        if (stopping) return;
        stopping = true;
        Status.Text = "正在停止 · 等待当前操作安全退出…";
        if (operation == "run") AddLog("已请求停止，等待当前操作安全退出…");
        UpdateButtons();
        await engine.Stop();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (operation is not null)
        {
            e.Cancel = true;
            if (operation == "update") Status.Text = "资源更新进行中，请等待完成后关闭。";
            else if (!closeAfterStop && MessageBox.Show(this, "当前操作尚未结束。要停止后关闭吗？", "MaaUma", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                closeAfterStop = true;
                _ = RequestStop();
            }
        }
        else Save();
        base.OnClosing(e);
    }

    private void BrowseAdb(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "选择模拟器自带的 ADB", Filter = "可执行文件 (*.exe)|*.exe", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
        {
            AdbPath.Text = dialog.FileName;
            Save();
        }
    }

    private void SetDevice(Device? device)
    {
        writingDevice = true;
        preferences.Device = device;
        AdbPath.Text = device?.AdbPath ?? "";
        AdbAddress.Text = device?.Address ?? "";
        writingDevice = false;
        UpdateButtons();
    }

    private void ConnectionEdited(object sender, TextChangedEventArgs e)
    {
        if (loading || writingDevice) return;
        var adb = AdbPath.Text.Trim().Trim('"');
        var address = AdbAddress.Text.Trim();
        if (preferences.Device?.AdbPath != adb || preferences.Device?.Address != address)
        {
            preferences.Device = new(null, adb, address);
            ConnectionResult.Text = "连接设置已修改，建议重新测试。";
        }
        UpdateButtons();
    }

    private static bool Complete(Device device) => !string.IsNullOrWhiteSpace(device.AdbPath) && !string.IsNullOrWhiteSpace(device.Address);

    private void UpdateButtons()
    {
        var count = preferences.Enabled.Count;
        CountLabel.Text = $"已选 {count} / {tasks.Count}";
        var idle = operation is null;
        SelectAllButton.IsEnabled = ClearTasksButton.IsEnabled = idle && tasks.Count > 0;
        DetectButton.IsEnabled = idle && !resourceRecoveryRequired;
        BrowseAdbButton.IsEnabled = idle;
        AdbPath.IsReadOnly = AdbAddress.IsReadOnly = !idle;
        var deviceReady = preferences.Device is { } device && Complete(device);
        TestButton.IsEnabled = idle && deviceReady && !resourceRecoveryRequired;
        DeviceLabel.Text = deviceReady ? "模拟器 · " + preferences.Device!.Address : "未选择模拟器";
        UpdateCompletionSummary();
        StartButton.Content = operation == "run" ? (stopping ? "停止中…" : "停止任务") : "开始任务";
        StartButton.IsEnabled = !resourceRecoveryRequired && ((idle && count > 0) || (operation == "run" && !stopping));
        CheckResourceButton.IsEnabled = ImportResourceButton.IsEnabled = idle && !resourceRecoveryRequired;
    }

    private void RecordRunEvent(EngineLog entry) => AddLog(entry.Message, entry.Level, entry.ShowInProgress);

    private void AddLog(string message, string level = "info", bool showInProgress = true)
    {
        var now = DateTime.Now;
        var entry = new LogLine(now.ToString("HH:mm:ss"), message, level);
        if (!smokeCheck && !loading)
        {
            try
            {
                var folder = Path.Combine(Storage.Root, "debug");
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "maauma-frontend.log"), $"{now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* UI log remains available. */ }
        }
        logs.Add(entry);
        ExportLogButton.IsEnabled = true;
        if (!showInProgress) return;
        var follow = LogScroll.ScrollableHeight - LogScroll.VerticalOffset <= 20;
        var row = new Border { Margin = new(0, 0, 0, 4), Padding = new(8, 5, 8, 5) };
        row.SetResourceReference(StyleProperty, "Outline");
        var columns = new DockPanel();
        var time = Description(entry.Time);
        time.FontFamily = new("Consolas");
        time.Margin = new(0, 2, 8, 0);
        DockPanel.SetDock(time, Dock.Left);
        columns.Children.Add(time);
        var text = new TextBlock { Text = message, FontSize = 13 };
        text.SetResourceReference(ForegroundProperty, level switch { "success" => "Success", "error" => "Error", _ => "Text" });
        columns.Children.Add(text);
        row.Child = columns;
        LogRows.Children.Add(row);
        if (LogRows.Children.Count > 500) LogRows.Children.RemoveAt(0);
        if (follow) LogScroll.ScrollToEnd();
    }

    private void BeginRunLog()
    {
        runStarted = DateTime.Now;
        logs.Clear();
        LogRows.Children.Clear();
        LogScroll.ScrollToTop();
        ExportLogButton.IsEnabled = false;
    }

    private string FormatRunLog() => string.Join(Environment.NewLine,
        logs.Select(line => $"{line.Time} [{line.Level}] {line.Message}")) + Environment.NewLine;

    private void ExportLog(object sender, RoutedEventArgs e)
    {
        if (logs.Count == 0) return;
        var dialog = new SaveFileDialog
        {
            Title = "导出本次任务日志", Filter = "文本文件 (*.txt)|*.txt", DefaultExt = ".txt", AddExtension = true,
            FileName = $"MaaUma-{runStarted ?? DateTime.Now:yyyyMMdd-HHmmss}.txt",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, FormatRunLog(), System.Text.Encoding.UTF8);
            Status.Text = "已导出本次任务日志。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"无法保存日志。\n{ex.Message}", "导出日志", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenFolder(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(Storage.Root) { UseShellExecute = true }); }
        catch (Win32Exception) { Status.Text = "无法打开运行目录。"; }
    }

    private void Save()
    {
        if (loading || keepOriginalConfig || smokeCheck) return;
        try { Storage.Save(preferences); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status.Text = "无法保存设置，请检查运行目录是否可写。"; }
    }

    private void ChangeMode(object sender, RoutedEventArgs e)
    {
        preferences.Mode = (string)((RadioButton)sender).Tag;
        ApplyTheme();
        Save();
    }

    private void ChangeAccent(object sender, RoutedEventArgs e)
    {
        var value = ((Button)sender).Tag as string ?? AccentInput.Text.Trim();
        if (!ValidHex(value))
        {
            AccentHint.Text = "格式不正确，请输入 #RRGGBB，例如 #3989DF。";
            return;
        }
        preferences.Accent = AccentInput.Text = value.ToUpperInvariant();
        AccentHint.Text = "已应用。界面会调整过浅或过深的颜色以保持可读。";
        ApplyTheme();
        Save();
    }

    private static bool ValidHex(string? text) => text is not null && Regex.IsMatch(text, "^#[0-9a-fA-F]{6}$");
    private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private void ApplyTheme()
    {
        var dark = preferences.Mode == "dark" || preferences.Mode != "light" &&
            (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) as int? ?? 0) == 0;
        darkTheme = dark;
        var resources = Application.Current.Resources;
        void Brush(string key, Color color) => resources[key] = new SolidColorBrush(color);
        void Tone(string key, string light, string night) => Brush(key, ParseColor(dark ? night : light));
        var canvas = ParseColor(dark ? "#1C1C1C" : "#F7F7F7");
        var panel = ParseColor(dark ? "#222222" : "#FFFFFF");
        Brush("Canvas", canvas);
        Brush("Panel", panel);
        Tone("Text", "#242424", "#F1F1F1");
        Tone("Muted", "#595959", "#B2B2B2");
        Tone("Line", "#D4D4D4", "#414141");
        Tone("Hover", "#EDEDED", "#2D2D2D");
        Tone("Success", "#27653D", "#80CB9F");
        Tone("Error", "#A52C2C", "#FF9B9B");
        var accent = ParseColor(ValidHex(preferences.Accent) ? preferences.Accent : Palette[0].Color);
        var target = dark ? Colors.White : Colors.Black;
        while (ThemeContrast.Ratio(accent, canvas) < 4.5 || ThemeContrast.Ratio(accent, panel) < 4.5)
            accent = ThemeContrast.Blend(accent, target);
        Brush("Accent", accent);
        Brush("OnAccent", ThemeContrast.Ratio(accent, Colors.White) >= 4.5 ? Colors.White : Colors.Black);
        NativeCaption.Apply(this, darkTheme);
    }
}

internal static class ThemeContrast
{
    private static double Light(Color color)
    {
        static double Channel(byte value) { var x = value / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }
    internal static double Ratio(Color a, Color b)
    {
        var x = Light(a) + 0.05; var y = Light(b) + 0.05;
        return Math.Max(x, y) / Math.Min(x, y);
    }
    internal static Color Blend(Color input, Color toward)
    {
        static byte Step(byte a, byte b) => (byte)(a + Math.Sign(b - a) * Math.Ceiling(Math.Abs(b - a) * 0.09));
        return Color.FromRgb(Step(input.R, toward.R), Step(input.G, toward.G), Step(input.B, toward.B));
    }
}
