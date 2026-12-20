using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MaaUma.Desktop;

internal sealed class Picker<T> : Window where T : class
{
    private readonly ListBox items = new();
    private readonly TextBox search = new();
    private readonly Button accept = new() { Content = "确定", MinWidth = 75, IsDefault = true };
    private readonly T[] choices;
    private readonly Func<T, string> label;
    private sealed record Row(T Value, string Title);
    public T? Value { get; private set; }

    public Picker(Window owner, string title, IEnumerable<T> choices, Func<T, string> label, T? selected = null)
    {
        this.choices = choices.ToArray();
        this.label = label;
        Owner = owner;
        Title = title;
        Width = 470;
        Height = 440;
        MinWidth = 350;
        MinHeight = 280;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = owner.FontFamily;
        FontSize = owner.FontSize;
        SetResourceReference(BackgroundProperty, "Canvas");
        SetResourceReference(ForegroundProperty, "Text");
        var root = new DockPanel { Margin = new(17) };
        var header = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 10) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        search.Margin = new(0, 0, 0, 9);
        System.Windows.Automation.AutomationProperties.SetName(search, "搜索选项");
        search.ToolTip = "输入关键词筛选";
        DockPanel.SetDock(search, Dock.Top);
        root.Children.Add(search);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 10, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        footer.Children.Add(new Button { Content = "取消", IsCancel = true, Margin = new(0, 0, 7, 0) });
        accept.SetResourceReference(StyleProperty, "Primary");
        footer.Children.Add(accept);
        root.Children.Add(footer);
        items.DisplayMemberPath = nameof(Row.Title);
        root.Children.Add(items);
        Content = root;
        search.TextChanged += (_, _) => Populate();
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Down || items.SelectedItem is null) return;
            items.Focus();
            if (items.ItemContainerGenerator.ContainerFromItem(items.SelectedItem) is ListBoxItem item) item.Focus();
            e.Handled = true;
        };
        items.SelectionChanged += (_, _) => accept.IsEnabled = items.SelectedItem is Row;
        items.MouseDoubleClick += (_, e) => { if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(items, d) is not null) Finish(); };
        accept.Click += (_, _) => Finish();
        Populate(selected);
        Loaded += (_, _) => search.Focus();
    }

    private void Populate(T? selected = null)
    {
        var query = search.Text.Trim();
        var visible = choices.Select(c => new Row(c, label(c)))
            .Where(row => row.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        items.ItemsSource = visible;
        items.SelectedItem = visible.FirstOrDefault(row => ReferenceEquals(row.Value, selected)) ?? visible.FirstOrDefault();
        if (items.SelectedItem is { } row) items.ScrollIntoView(row);
        accept.IsEnabled = items.SelectedItem is not null;
    }

    private void Finish()
    {
        if (items.SelectedItem is not Row row) return;
        Value = row.Value;
        DialogResult = true;
    }
}
