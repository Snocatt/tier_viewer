using System.Windows;

namespace TierViewer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        PageDecoder.Mark("app startup");
        AppInfo.LeaveStartFolder(e.Args); // first: nothing may be looked up in the opened file's folder
        Crash.Install(this); // unexpected errors: crash.log and a dialog instead of a silent close
        Backups.WaitForPrevious(e.Args); // a restart after a restore waits for the old copy to close
        // The uninstaller runs "tierp --unregister" to take the default-player entries out of Windows.
        if (e.Args.Length == 1 && e.Args[0] == "--unregister")
        {
            try { FileAssociations.Unregister(); } catch { }
            try { ExplorerMenu.Unregister(); } catch { }
            Environment.Exit(0);
            return;
        }
        // The installers run "tierp --register-menu": the Explorer right-click menu, unless Preferences turned it off.
        if (e.Args.Length == 1 && e.Args[0] == "--register-menu")
        {
            AppInfo.MigrateData();
            try { if (Settings.Current.ExplorerMenu) ExplorerMenu.Register(); } catch { }
            Environment.Exit(0);
            return;
        }
        // Explorer's "Make AI subtitles": add the videos to the worker's list and start it; no player window.
        if (e.Args.Length > 1 && e.Args[0] == ExplorerMenu.SubtitlesSwitch)
        {
            AppInfo.MigrateData();
            int added = 0;
            try { added = ExplorerMenu.QueueSubtitles(e.Args.Skip(1)); } catch { }
            if (added == 0)
                MessageBox.Show(L.T("app.xaml.Nothing to add: the chosen videos already have t", "Nothing to add: the chosen videos already have their AI subtitles, or there are no videos."),
                    AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            Environment.Exit(0);
            return;
        }
        // The AI subtitle worker, without a window: "tierp --subtitles-worker" works through the list of waiting
        // videos; "tierp --subtitles <video>..." adds videos to it first.
        if (e.Args.Length > 0 && e.Args[0] is "--subtitles" or "--subtitles-worker")
        {
            AppInfo.MigrateData();
            if (e.Args[0] == "--subtitles" && e.Args.Length > 1)
                SubtitleQueue.Add(e.Args.Skip(1).Select(System.IO.Path.GetFullPath), Settings.Current.SubtitleLanguages.ToList());
            // shows an icon in the notification area while it works
            Environment.Exit(SubtitleTray.Run(announce: e.Args.Contains(SubtitleQueue.AnnounceSwitch)));
            return;
        }
#if DEBUG
        // Test aid: TIERP_TEST_CRASH=ui throws on the UI thread a few seconds after start, =bg on a background thread.
        if (Environment.GetEnvironmentVariable("TIERP_TEST_CRASH") is { Length: > 0 } crash)
            _ = Task.Delay(4000).ContinueWith(_ =>
            {
                if (crash == "bg") new Thread(() => throw new InvalidOperationException("Test crash (background)")).Start();
                else Dispatcher.BeginInvoke(new Action(() => throw new InvalidOperationException("Test crash (UI)")));
            });
        // Test aid: "tierp --shot-subtitles <png> [seconds]" draws the AI subtitle helper into a picture and leaves.
        if (e.Args.Length >= 2 && e.Args[0] == "--shot-subtitles")
        {
            var w = new SubtitleQueueWindow(null, new(), new(), standalone: true);
            w.Show();
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(e.Args.Length > 2 ? double.Parse(e.Args[2]) : 3) };
            timer.Tick += (_, _) => frame.Continue = false;
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            var root = (FrameworkElement)w.Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var back = new System.Windows.Media.DrawingVisual();
            using (var dc = back.RenderOpen()) dc.DrawRectangle(w.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            bmp.Render(back);
            bmp.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (var fs = System.IO.File.Create(e.Args[1])) enc.Save(fs);
            Environment.Exit(0);
            return;
        }
#endif
        // A second launch (e.g. a file double-clicked in Explorer) opens in the window already running.
        if (!SingleInstance.Claim(e.Args)) { Environment.Exit(0); return; }
        AppInfo.MigrateData(); // before anything reads settings or library.json
        // Privacy unless started with --personal or on something inside a trusted folder (Modes.cs).
        Modes.Decide(e.Args);
        Warm.Start(e.Args); // a head start on the files given, while the window is built
        Task.Run(ExplorerMenu.Sync); // the Explorer menu, when the preference is on and there is none yet (registry only)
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
