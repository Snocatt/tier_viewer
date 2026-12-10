using System.Windows;

namespace TierViewer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Every window (main, detached playlist, dialogs) gets the dark title bar and the app icon.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                var w = (Window)s;
                Theme.UseDarkTitleBar(w);
                if (w.Icon == null && MainWindow?.Icon is { } icon) w.Icon = icon;
            }));
        base.OnStartup(e);
    }
}
