using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace MaaUma.Desktop;

internal sealed class TaskChoiceList : Expander
{
    private readonly Choice[] choices;
    private readonly Choice selected;
    private readonly ListBox items;
    private readonly TextBox? search;
    private readonly TextBlock empty = new() { Text = "没有匹配选项", Margin = new(9, 5, 9, 9), Visibility = Visibility.Collapsed };
    internal event Action<Choice>? Picked;

    internal TaskChoiceList(string title, IEnumerable<Choice> choices, Choice selected)
    {
        this.choices = choices.ToArray();
        this.selected = selected;
        Header = selected.Title;
        SetResourceReference(StyleProperty, "TaskChoiceList");
        AutomationProperties.SetName(this, title);
        items = new() { DisplayMemberPath = nameof(Choice.Title), MaxHeight = 200, BorderThickness = new(0) };
        AutomationProperties.SetName(items, title + "选项");
        var panel = new DockPanel();
        if (this.choices.Length > 10)
        {
            search = new TextBox { Margin = new(5) };
            search.ToolTip = "输入关键词筛选";
            AutomationProperties.SetName(search, "搜索" + title);
            search.TextChanged += (_, _) => Populate();
            DockPanel.SetDock(search, Dock.Top);
            panel.Children.Add(search);
        }
        empty.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        DockPanel.SetDock(empty, Dock.Top);
        panel.Children.Add(empty);
        panel.Children.Add(items);
        var frame = new Border { Child = panel, BorderThickness = new(1), CornerRadius = new(4) };
        frame.SetResourceReference(Border.BackgroundProperty, "Canvas");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        Content = frame;
        Populate();

        Expanded += (_, _) =>
        {
            if (search is not null && search.Text.Length != 0) search.Clear();
            else Populate();
            if (search is not null) search.Focus();
            else FocusHighlighted();
        };
        items.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is not DependencyObject origin ||
                ItemsControl.ContainerFromElement(items, origin) is not ListBoxItem { Content: Choice choice }) return;
            Commit(choice);
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (!IsExpanded) return;
            if (e.Key == Key.Escape)
            {
                IsExpanded = false;
                FocusHeader();
            }
            else if (e.Key == Key.Enter && (items.IsKeyboardFocusWithin || search?.IsKeyboardFocusWithin == true) &&
                     items.SelectedItem is Choice choice)
                Commit(choice);
            else if (e.Key == Key.Down && search?.IsKeyboardFocusWithin == true)
                FocusHighlighted();
            else return;
            e.Handled = true;
        };
    }

    private void Populate()
    {
        var query = search?.Text.Trim() ?? "";
        var visible = choices.Where(choice => choice.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        empty.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        items.ItemsSource = visible;
        items.SelectedItem = visible.FirstOrDefault(choice => choice == selected) ?? visible.FirstOrDefault();
        if (items.SelectedItem is { } item) items.ScrollIntoView(item);
    }

    private void FocusHighlighted()
    {
        if (items.SelectedItem is not { } item) return;
        items.ScrollIntoView(item);
        items.UpdateLayout();
        if (items.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row) row.Focus();
    }

    internal void FocusHeader()
    {
        ApplyTemplate();
        (GetTemplateChild("ChoiceToggle") as ToggleButton)?.Focus();
    }

    internal void Commit(Choice choice)
    {
        IsExpanded = false;
        if (choice != selected) Picked?.Invoke(choice);
        else FocusHeader();
    }
}
