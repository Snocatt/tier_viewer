using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// Unexpected errors: written to %APPDATA%\TierPlayer\crash.log (for bug reports) and shown in a plain dialog
/// instead of the window just vanishing. <see cref="Log"/> also records errors that are handled but worth
/// knowing about, such as a failed save or file move.
/// </summary>
public static class Crash
{
    public static string LogPath => Path.Combine(AppInfo.DataDir, "crash.log");
    static readonly object Gate = new();
    static bool _showing;
    static readonly Queue<DateTime> Recent = new();
    static readonly string Version = typeof(Crash).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public static void Install(Application app)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            Write("CRASH (UI)", e.Exception);
            e.Handled = true;
            Show(e.Exception, canContinue: true);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            // A background thread: the process ends after this, whatever we do.
            var ex = e.ExceptionObject as Exception;
            Write("CRASH (background)", ex);
            if (e.IsTerminating) Show(ex, canContinue: false);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write("Unobserved task error", e.Exception);
            e.SetObserved(); // logged only: nothing the user can act on
        };
    }

    /// <summary>A handled error: one line of context and the exception, no dialog.</summary>
    public static void Log(string what, Exception? ex = null) => Write("ERROR " + what, ex);

    static void Write(string what, Exception? ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppInfo.DataDir);
                // Kept small: the old half goes to crash.old.log.
                if (new FileInfo(LogPath) is { Exists: true, Length: > 1_000_000 })
                    File.Move(LogPath, Path.Combine(AppInfo.DataDir, "crash.old.log"), overwrite: true);
                var sb = new StringBuilder();
                sb.Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {AppInfo.Name} {Version} | {Environment.OSVersion.VersionString} | {what}\n");
                if (ex != null) sb.Append(ex).Append('\n');
                sb.Append('\n');
                File.AppendAllText(LogPath, sb.ToString(), new UTF8Encoding(false));
            }
        }
        catch (Exception) { /* nowhere left to report it */ }
    }

    static void Show(Exception? ex, bool canContinue)
    {
        try
        {
            if (Application.Current?.Dispatcher is not { } d) return;
            if (!d.CheckAccess()) { d.Invoke(() => Show(ex, canContinue)); return; }
            if (_showing) return; // one dialog at a time; the rest are in the log
            // The same error over and over (e.g. while drawing): stop instead of showing dialogs forever.
            var now = DateTime.Now;
            Recent.Enqueue(now);
            while (Recent.Count > 0 && now - Recent.Peek() > TimeSpan.FromSeconds(10)) Recent.Dequeue();
            if (Recent.Count >= 4) canContinue = false;

            _showing = true;
            var msg = L.T("crash.message", "Sorry, Tier Player ran into an unexpected problem.") + "\n\n"
                + (ex?.Message ?? "") + "\n\n"
                + L.F("crash.saved", "The details were saved to:\n{0}\nYou can report it from Help › Send feedback. Read this file before sharing it: it can contain file names.", LogPath);
            if (canContinue)
            {
                msg += "\n\n" + L.T("crash.ask", "Keep using Tier Player? (Yes: keep going, No: close it)");
                var r = MessageBox.Show(msg, AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Error);
                _showing = false;
                if (r == MessageBoxResult.Yes) return;
            }
            else MessageBox.Show(msg, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            // Close normally so the library and settings are saved; if even that fails, just end.
            try { Application.Current.Shutdown(1); return; } catch (Exception) { }
            Environment.Exit(1);
        }
        catch (Exception) { _showing = false; }
    }
}
