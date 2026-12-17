using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace TierViewer;

/// <summary>
/// The AI subtitle worker's face: an icon in the notification area for as long as the worker runs, since it
/// goes on after the player is closed. Hovering shows what it is doing; a double-click opens the AI subtitle
/// helper (in this program, the player is not needed); the menu pauses, opens the helper or the player, or
/// stops everything and quits (what was made stays saved; "Start again" in the helper goes on from there).
/// The program leaves when the list is finished and the helper is closed.
/// </summary>
public static class SubtitleTray
{
    /// <param name="announce">Say how many videos wait already at the start (started from Explorer's menu);
    /// videos added later are always announced.</param>
    public static int Run(bool announce = false)
    {
        SubtitleQueue.IsWorkerProcess = true;
        SubtitleQueue.KeepAwake();
        // The helper window may open and close many times: closing it must not end this program.
        System.Windows.Application.Current.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        var work = Task.Run(SubtitleQueue.RunWorker);
        using var icon = new WinForms.NotifyIcon { Text = L.T("subtitletray.Tier Player: AI subtitles", "Tier Player: AI subtitles"), Visible = true };
        try { icon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!); }
        catch (Exception) { icon.Icon = System.Drawing.SystemIcons.Application; }

        var status = new WinForms.ToolStripMenuItem(L.T("subtitletray.Starting", "Starting")) { Enabled = false };
        var helper = new WinForms.ToolStripMenuItem(L.T("subtitletray.Open the AI subtitle helper", "Open the AI subtitle helper"));
        helper.Font = new System.Drawing.Font(helper.Font, System.Drawing.FontStyle.Bold);
        var pause = new WinForms.ToolStripMenuItem(L.T("subtitletray.Pause", "Pause"));
        var open = new WinForms.ToolStripMenuItem(L.T("subtitletray.Open Tier Player", "Open Tier Player"));
        var quit = new WinForms.ToolStripMenuItem(L.T("subtitletray.Stop the subtitle work and quit", "Stop the subtitle work and quit"));
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.AddRange(new WinForms.ToolStripItem[] { status, new WinForms.ToolStripSeparator(), helper, pause, open, new WinForms.ToolStripSeparator(), quit });
        icon.ContextMenuStrip = menu;

        var frame = new DispatcherFrame();
        SubtitleQueueWindow? window = null;
        bool paused = false, quitting = false;
        DateTime? leaving = null;
        var started = DateTime.UtcNow;
        // Newly waiting videos (Explorer's menu starts one launch per file): one message once they stop coming.
        HashSet<string>? seen = announce ? new(StringComparer.OrdinalIgnoreCase) : null;
        int added = 0;
        DateTime addedAt = default;

        void Look()
        {
            var q = SubtitleQueue.Read();
            var open = q.Items.Where(i => i.State is "waiting" or "working").Select(i => i.Video).ToList();
            if (seen == null) seen = new(open, StringComparer.OrdinalIgnoreCase);
            else foreach (var v in open) if (seen.Add(v)) { added++; addedAt = DateTime.UtcNow; }
            if (added > 0 && (DateTime.UtcNow - addedAt).TotalSeconds >= 2)
            {
                icon.ShowBalloonTip(4000, L.T("subtitletray.Tier Player", "Tier Player"), L.F("subtitletray.AI subtitles: {} video{} added to the list", "AI subtitles: {0} video{1} added to the list", added, (added == 1 ? "" : "s")), WinForms.ToolTipIcon.Info);
                added = 0;
            }
            paused = q.Paused;
            pause.Text = paused ? L.T("subtitletray.Go on", "Go on") : L.T("subtitletray.Pause", "Pause");
            var working = q.Items.FirstOrDefault(i => i.State == "working");
            int waiting = q.Items.Count(i => i.State == "waiting");
            var text = working == null ? (work.IsCompleted ? L.T("subtitletray.Nothing to do", "Nothing to do") : L.T("subtitletray.Starting", "Starting"))
                : Path.GetFileName(working.Video) + ": " + (SubtitleQueue.Status()?.Text ?? "starting") + (waiting > 0 ? L.F("subtitletray.({} waiting)", " ({0} waiting)", waiting) : "");
            status.Text = text.Length > 110 ? text[..110] : text;
            var tip = L.T("subtitletray.AI subtitles:", "AI subtitles: ") + text.Split(" · ")[0];
            icon.Text = tip.Length > 120 ? tip[..120] : tip;
        }
        void OpenHelper()
        {
            if (window != null) { if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal; window.Activate(); return; }
            window = new SubtitleQueueWindow(null, new(), new(), standalone: true);
            window.Closed += (_, _) => window = null;
            window.Show();
            window.Activate();
        }
        void OpenPlayer()
        {
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false }); }
            catch (Exception) { }
        }
        helper.Click += (_, _) => OpenHelper();
        icon.DoubleClick += (_, _) => OpenHelper();
        icon.BalloonTipClicked += (_, _) => OpenHelper();
        pause.Click += (_, _) => { SubtitleQueue.SetPaused(!paused); Look(); };
        open.Click += (_, _) => OpenPlayer();
        quit.Click += (_, _) =>
        {
            quitting = true;
            SubtitleQueue.Change(q =>
            {
                foreach (var i in q.Items.Where(i => i.State is "waiting" or "working")) { i.State = "stopped"; i.Message = "stopped"; }
                return 0;
            });
            window?.Close();
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            Look();
            if (!work.IsCompleted) { leaving = null; return; }
            // Another worker is at it already: this one has nothing to do and must not show a second icon.
            if (work.IsCompletedSuccessfully && work.Result == SubtitleQueue.AlreadyRunning) { frame.Continue = false; return; }
            // The list is finished. Something was added since (from the helper here or the player): work again.
            if (!quitting && SubtitleQueue.Read().Items.Any(i => i.State == "waiting"))
            {
                started = DateTime.UtcNow;
                leaving = null;
                work = Task.Run(SubtitleQueue.RunWorker);
                return;
            }
            if (leaving == null)
            {
                // Say so once; with the helper closed, leave a few seconds later (the message needs the icon).
                leaving = DateTime.UtcNow;
                var since = SubtitleQueue.Read().Items.Where(i => i.Finished >= started).ToList();
                int done = since.Count(i => i.State == "done"), failed = since.Count(i => i.State == "failed");
                if (done + failed > 0)
                    icon.ShowBalloonTip(5000, L.T("subtitletray.Tier Player", "Tier Player"), L.F("subtitletray.AI subtitles finished: {} done", "AI subtitles finished: {0} done", done) + (failed > 0 ? L.F("subtitletray., {} not finished", ", {0} not finished", failed) : ""), WinForms.ToolTipIcon.Info);
                else if (window == null) frame.Continue = false;
            }
            else if (window == null && (DateTime.UtcNow - leaving.Value).TotalSeconds > 6) frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        icon.Visible = false;
        return work.IsCompletedSuccessfully ? Math.Max(0, work.Result) : 1;
    }
}
