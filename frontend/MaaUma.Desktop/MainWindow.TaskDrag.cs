using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MaaUma.Desktop;

public partial class MainWindow
{
    private const string TaskDragFormat = "MaaUma.Desktop.TaskOrder";
    private TaskDefinition? draggedTask;
    private int? droppedSlot;
    private Point? dropPointer;
    private DispatcherTimer? taskDragScrollTimer;

    private static Border CreateTaskGrip(bool enabled)
    {
        var grip = new Border { Background = Brushes.Transparent };
        var dots = new TextBlock { Text = "⠿", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        dots.SetResourceReference(ForegroundProperty, "Muted");
        grip.Child = dots;
        grip.Opacity = enabled ? 1 : 0.35;
        grip.Cursor = enabled ? Cursors.SizeNS : Cursors.Arrow;
        grip.ToolTip = enabled ? "按住任务名称或拖动把手调整顺序" : null;
        return grip;
    }

    private void EnableTaskDrag(Border row, CheckBox check, Border grip, TaskDefinition task)
    {
        Point? pressedAt = null;
        row.PreviewMouseLeftButtonDown += (_, e) =>
        {
            pressedAt = null;
            var position = e.GetPosition(check);
            // The checkbox square stays click-only, while names can be clicked or dragged.
            var onLabel = check.Content is TextBlock label &&
                position.X >= label.TranslatePoint(new Point(), check).X && position.X < check.ActualWidth;
            if (e.ClickCount == 1 && (onLabel || grip.IsMouseOver))
            {
                pressedAt = e.GetPosition(TaskDropSurface);
                if (grip.IsMouseOver) grip.CaptureMouse();
            }
        };
        row.PreviewMouseLeftButtonUp += (_, _) =>
        {
            pressedAt = null;
            if (grip.IsMouseCaptured) grip.ReleaseMouseCapture();
        };
        row.LostMouseCapture += (_, _) => pressedAt = null;
        row.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { pressedAt = null; return; }
            if (pressedAt is not { } start || operation is not null || draggedTask is not null) return;
            var delta = e.GetPosition(TaskDropSurface) - start;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

            pressedAt = null;
            if (check.IsMouseCaptured) check.ReleaseMouseCapture();
            if (grip.IsMouseCaptured) grip.ReleaseMouseCapture();
            e.Handled = true;
            draggedTask = task;
            droppedSlot = null;
            try
            {
                var data = new DataObject();
                data.SetData(TaskDragFormat, task.Name, autoConvert: false);
                var result = DragDrop.DoDragDrop(row, data, DragDropEffects.Move);
                if (result == DragDropEffects.Move && droppedSlot is { } slot)
                    ReorderTask(task, slot);
            }
            finally
            {
                draggedTask = null;
                droppedSlot = null;
                HideTaskDrop();
            }
        };
    }

    private bool IsTaskDrop(DragEventArgs e) => operation is null && draggedTask is { } task &&
        e.AllowedEffects.HasFlag(DragDropEffects.Move) &&
        e.Data.GetDataPresent(TaskDragFormat, autoConvert: false) &&
        e.Data.GetData(TaskDragFormat, autoConvert: false) is string name && name == task.Name;

    private bool IsInsideTaskViewport(Point point) => point.X >= 0 && point.Y >= 0 &&
        point.X < TaskListScroll.ViewportWidth && point.Y < TaskListScroll.ViewportHeight;

    private void PreviewTaskDragOver(object sender, DragEventArgs e)
    {
        var point = e.GetPosition(TaskDropSurface);
        if (!IsTaskDrop(e) || !IsInsideTaskViewport(point))
        {
            HideTaskDrop();
            e.Effects = DragDropEffects.None;
        }
        else
        {
            dropPointer = point;
            DrawTaskDropLine(point);
            taskDragScrollTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(65), DispatcherPriority.Input,
                (_, _) => ScrollTaskDrag(), Dispatcher);
            taskDragScrollTimer.Start();
            e.Effects = DragDropEffects.Move;
        }
        e.Handled = true;
    }

    private void PreviewTaskDragLeave(object sender, DragEventArgs e) => HideTaskDrop();

    private void PreviewTaskDrop(object sender, DragEventArgs e)
    {
        var point = e.GetPosition(TaskDropSurface);
        if (IsTaskDrop(e) && IsInsideTaskViewport(point))
        {
            droppedSlot = FindTaskInsertion(point).Slot;
            e.Effects = DragDropEffects.Move;
        }
        else e.Effects = DragDropEffects.None;
        HideTaskDrop();
        e.Handled = true;
    }

    private (int Slot, double Y) FindTaskInsertion(Point point)
    {
        var index = 0;
        var bottom = 0d;
        foreach (Border row in TaskRows.Children)
        {
            var top = row.TranslatePoint(new Point(), TaskDropSurface).Y;
            if (point.Y < top + row.ActualHeight / 2) return (index, top);
            bottom = top + row.ActualHeight + 1;
            index++;
        }
        return (index, bottom);
    }

    private void DrawTaskDropLine(Point point)
    {
        var (_, y) = FindTaskInsertion(point);
        Canvas.SetLeft(TaskDropLine, 2);
        Canvas.SetTop(TaskDropLine, Math.Clamp(y - 1, 0, Math.Max(0, TaskListScroll.ViewportHeight - 2)));
        TaskDropLine.Width = Math.Max(0, TaskListScroll.ViewportWidth - 4);
        TaskDropLine.Visibility = Visibility.Visible;
    }

    private void ScrollTaskDrag()
    {
        if (dropPointer is not { } point || !IsInsideTaskViewport(point)) return;
        var height = TaskListScroll.ViewportHeight;
        var margin = Math.Min(26, height / 3);
        var step = point.Y < margin ? -12 : point.Y > height - margin ? 12 : 0;
        var next = Math.Clamp(TaskListScroll.VerticalOffset + step, 0, TaskListScroll.ScrollableHeight);
        if (next == TaskListScroll.VerticalOffset) return;
        TaskListScroll.ScrollToVerticalOffset(next);
        TaskListScroll.UpdateLayout();
        DrawTaskDropLine(point);
    }

    private void HideTaskDrop()
    {
        taskDragScrollTimer?.Stop();
        dropPointer = null;
        TaskDropLine.Visibility = Visibility.Collapsed;
    }
}
