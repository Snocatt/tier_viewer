using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>Reading a folder's contents off the UI thread: a big folder or a slow drive no longer freezes the window.
/// After a moment a small window shows how many files were looked at, with Cancel (Esc).</summary>
public partial class MainWindow
{
    CancellationTokenSource? _scan;

    /// <summary>Runs <paramref name="work"/> on a background thread; null when cancelled or when it failed
    /// (the failure is logged and shown in the status line). A newer scan cancels an older one.</summary>
    async Task<T?> ScanAsync<T>(IReadOnlyList<string> paths, Func<Action, CancellationToken, T> work) where T : class
    {
        _scan?.Cancel();
        var cts = _scan = new CancellationTokenSource();
        int seen = 0;
        var task = Task.Run(() => work(() => Interlocked.Increment(ref seen), cts.Token), cts.Token);
        Window? box = null;
        TextBlock? count = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) =>
        {
            if (box == null)
            {
                (box, count) = ScanBox(paths, cts);
                box.Show();
            }
            count!.Text = L.F("scan.count", "{0:N0} files and folders checked", Volatile.Read(ref seen));
        };
        timer.Start();
        try { return await task; }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex)
        {
            Crash.Log("reading folder " + string.Join(" | ", paths), ex);
            StatusText.Text = L.F("scan.failed", "Could not read the folder: {0}", ex.Message);
            return null;
        }
        finally
        {
            timer.Stop();
            box?.Close();
            if (_scan == cts) _scan = null;
        }
    }

    (Window, TextBlock) ScanBox(IReadOnlyList<string> paths, CancellationTokenSource cts)
    {
        var count = new TextBlock { Margin = new Thickness(0, 6, 0, 0), Foreground = Ui.MutedBrush };
        var name = paths.Count == 1 ? System.IO.Path.GetFileName(paths[0].TrimEnd('\\', '/')) : L.F("scan.items", "{0} items", paths.Count);
        if (name == "") name = paths[0];
        var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
        panel.Children.Add(new TextBlock { Text = L.F("scan.reading", "Reading {0}…", name), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 380 });
        panel.Children.Add(count);
        panel.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 10, 0, 0) });
        panel.Children.Add(Ui.Buttons(Ui.Btn(L.T("scan.cancel", "Cancel"), cts.Cancel)));
        var w = new Window
        {
            Title = AppInfo.Name, Content = panel, Owner = this, SizeToContent = SizeToContent.WidthAndHeight,
            MinWidth = 320, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        Ui.Dress(w);
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) cts.Cancel(); };
        w.Closing += (_, _) => cts.Cancel(); // closing it with X means stop
        return (w, count);
    }
}
