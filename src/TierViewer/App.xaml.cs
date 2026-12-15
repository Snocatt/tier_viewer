using System.Windows;

namespace TierViewer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // The uninstaller runs "tierp --unregister" to take the default-player entries out of Windows.
        if (e.Args.Length == 1 && e.Args[0] == "--unregister")
        {
            try { FileAssociations.Unregister(); } catch { }
            Environment.Exit(0);
            return;
        }
        // The AI subtitle worker, without a window: "tierp --subtitles-worker" works through the list of waiting
        // videos; "tierp --subtitles <video>..." adds videos to it first.
        if (e.Args.Length > 0 && e.Args[0] is "--subtitles" or "--subtitles-worker")
        {
            AppInfo.MigrateData();
            if (e.Args.Length > 1) SubtitleQueue.Add(e.Args.Skip(1).Select(System.IO.Path.GetFullPath), Settings.Current.SubtitleLanguages.ToList());
            int code = System.Threading.Tasks.Task.Run(SubtitleQueue.RunWorker).GetAwaiter().GetResult();
            Environment.Exit(code);
            return;
        }
        // A second launch (e.g. a file double-clicked in Explorer) opens in the window already running.
        if (!SingleInstance.Claim(e.Args)) { Environment.Exit(0); return; }
        AppInfo.MigrateData(); // before anything reads settings or library.json
        SingleInstance.Listen(paths => Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.OpenFromShell(paths)));

        // Every window (main, detached playlist, dialogs) gets the dark title bar and the app icon.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                var w = (Window)s;
                Theme.UseDarkTitleBar(w);
                if (w.Icon == null && MainWindow?.Icon is { } icon) w.Icon = icon;
            }));
        // Korean (and other) IMEs swallow letter keys as "ImeProcessed" and turn right Ctrl into a Hanja key.
        // Turn the IME off everywhere except text boxes, so hotkeys work without switching input language.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => System.Windows.Input.InputMethod.SetIsInputMethodEnabled((Window)s, false)));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.TextBoxBase), UIElement.PreviewGotKeyboardFocusEvent,
            new System.Windows.Input.KeyboardFocusChangedEventHandler((s, _) => System.Windows.Input.InputMethod.SetIsInputMethodEnabled((DependencyObject)s, true)));
        base.OnStartup(e);
    }
}
