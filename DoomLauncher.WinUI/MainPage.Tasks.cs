using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private readonly List<LauncherActivity> _tasks = [];
    private readonly StackPanel _taskList = new() { Spacing = 16 };
    private Flyout? _taskFlyout;

    private void ShellNavigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer != TasksNavigationItem) return;
        _taskFlyout ??= new Flyout
        {
            Placement = FlyoutPlacementMode.RightEdgeAlignedBottom,
            Content = new ScrollViewer { Content = _taskList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        };
        var scroll = (ScrollViewer)_taskFlyout.Content;
        scroll.MaxHeight = Math.Min(500, XamlRoot.Size.Height * .65);
        scroll.Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 320);
        scroll.RequestedTheme = EffectiveDialogTheme;
        RefreshTasks();
        _taskFlyout.ShowAt(TasksNavigationItem);
    }

    private LauncherActivity StartActivity(string name, string detail, CancellationTokenSource? cancellation = null)
    {
        var item = new LauncherActivity(this, name, detail, cancellation);
        _tasks.Insert(0, item);
        RefreshTasks();
        return item;
    }

    private void RefreshTasks()
    {
        var count = _tasks.Count(t => t.Active);
        TaskCountBadge.Value = count;
        TaskCountBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var old in _tasks.Where(t => !t.Active).Skip(12).ToArray()) _tasks.Remove(old);
        _taskList.Children.Clear();
        _taskList.Children.Add(new TextBlock { Text = Strings[_tasks.Count == 0 ? "UxNoTasks" : "UxTasks"], FontSize = 18, TextWrapping = TextWrapping.Wrap });
        foreach (var task in _tasks.OrderByDescending(t => t.Active)) _taskList.Children.Add(task.Row);
        if (_tasks.Count > count)
        {
            var clear = new Button { Content = Strings["UxClear"] };
            clear.Click += (_, _) => { _tasks.RemoveAll(t => !t.Active); RefreshTasks(); };
            _taskList.Children.Add(clear);
        }
    }

    private sealed class LauncherActivity
    {
        private readonly MainPage page;
        private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        private readonly ProgressBar bar = new() { IsIndeterminate = true, Maximum = 100 };
        private CancellationTokenSource? source;
        internal Button Stop { get; } = new();
        internal StackPanel Row { get; } = new() { Spacing = 5 };
        internal bool Active { get; private set; } = true;
        internal bool Finishing { get; private set; }
        internal bool CanCancel => Active && source is { IsCancellationRequested: false } && !Finishing;

        internal LauncherActivity(MainPage owner, string title, string detail, CancellationTokenSource? cancellation)
        {
            page = owner;
            source = cancellation;
            Row.Children.Add(new TextBlock { Text = $"{DateTime.Now:t} · {title}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            Row.Children.Add(status);
            Row.Children.Add(bar);
            Stop.Content = page.Strings["Cancel"];
            Stop.Visibility = CanCancel ? Visibility.Visible : Visibility.Collapsed;
            Stop.Click += (_, _) => Cancel();
            Row.Children.Add(Stop);
            Report(null, detail);
        }

        internal void Cancel()
        {
            if (!CanCancel) return;
            Stop.IsEnabled = false;
            status.Text = page.Strings["UxStopping"];
            source!.Cancel();
        }

        internal void BeginCommit()
        {
            if (!Active || Finishing) return;
            Finishing = true;
            Stop.IsEnabled = false;
            status.Text = page.Strings["UxCommit"];
        }

        internal void Report(double? value, string text)
        {
            if (!Active || Finishing || source?.IsCancellationRequested == true) return;
            bar.IsIndeterminate = !value.HasValue;
            if (value is double percent) bar.Value = Math.Clamp(percent, 0, 100);
            status.Text = value.HasValue ? $"{bar.Value:0}% · {text}" : text;
        }

        internal void Finish(string key, string? detail = null)
        {
            if (!Active) return;
            Active = false;
            source = null;
            Stop.Visibility = bar.Visibility = Visibility.Collapsed;
            bar.IsIndeterminate = false;
            status.Text = string.IsNullOrWhiteSpace(detail) ? page.Strings[key] : $"{page.Strings[key]} · {detail}";
            page.RefreshTasks();
        }
    }
}
