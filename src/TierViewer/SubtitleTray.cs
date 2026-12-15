using System.Diagnostics;
using System.IO;
using WinForms = System.Windows.Forms;

namespace TierViewer;

/// <summary>
/// The AI subtitle worker's face: an icon in the notification area for as long as the worker runs, since it
/// goes on after the player is closed. Hovering shows what it is doing; the menu pauses it, opens the player,
/// or stops everything and quits (what was made stays saved; "Start again" in the helper goes on from there).
/// </summary>
public static class SubtitleTray
{
    public static int Run()
    {
        SubtitleQueue.KeepAwake();
        var work = Task.Run(SubtitleQueue.RunWorker);
        using var icon = new WinForms.NotifyIcon { Text = "Tier Player: AI subtitles", Visible = true };
        try { icon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!); }
        catch (Exception) { icon.Icon = System.Drawing.SystemIcons.Application; }

        var status = new WinForms.ToolStripMenuItem("Starting") { Enabled = false };
        var pause = new WinForms.ToolStripMenuItem("Pause");
        var open = new WinForms.ToolStripMenuItem("Open Tier Player");
        var quit = new WinForms.ToolStripMenuItem("Stop the subtitle work and quit");
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.AddRange(new WinForms.ToolStripItem[] { status, new WinForms.ToolStripSeparator(), pause, open, new WinForms.ToolStripSeparator(), quit });
        icon.ContextMenuStrip = menu;

        bool paused = false;
        DateTime? leaving = null;
        void Look()
        {
            var q = SubtitleQueue.Read();
            paused = q.Paused;
            pause.Text = paused ? "Go on" : "Pause";
            var working = q.Items.FirstOrDefault(i => i.State == "working");
            int waiting = q.Items.Count(i => i.State == "waiting");
            var text = working == null ? "Starting"
                : Path.GetFileName(working.Video) + ": " + (SubtitleQueue.Status()?.Text ?? "starting") + (waiting > 0 ? $" ({waiting} waiting)" : "");
            status.Text = text.Length > 110 ? text[..110] : text;
            var tip = "AI subtitles: " + text.Split(" · ")[0];
            icon.Text = tip.Length > 120 ? tip[..120] : tip;
        }
        void OpenPlayer()
        {
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false }); }
            catch (Exception) { }
        }
        pause.Click += (_, _) => { SubtitleQueue.SetPaused(!paused); Look(); };
        open.Click += (_, _) => OpenPlayer();
        icon.DoubleClick += (_, _) => OpenPlayer();
        quit.Click += (_, _) => SubtitleQueue.Change(q =>
        {
            foreach (var i in q.Items.Where(i => i.State is "waiting" or "working")) { i.State = "stopped"; i.Message = "stopped"; }
            return 0;
        });

        var started = DateTime.UtcNow;
        var timer = new WinForms.Timer { Interval = 1000 };
        timer.Tick += (_, _) =>
        {
            if (!work.IsCompleted) { Look(); return; }
            // All done: say so, leave the icon up a few seconds for the message, then go.
            if (leaving == null)
            {
                leaving = DateTime.UtcNow;
                var since = SubtitleQueue.Read().Items.Where(i => i.Finished >= started).ToList();
                int done = since.Count(i => i.State == "done"), failed = since.Count(i => i.State == "failed");
                if (done + failed == 0) { WinForms.Application.ExitThread(); return; }
                icon.Text = "AI subtitles: finished";
                icon.ShowBalloonTip(5000, "Tier Player", $"AI subtitles finished: {done} done" + (failed > 0 ? $", {failed} not finished" : ""), WinForms.ToolTipIcon.Info);
            }
            else if ((DateTime.UtcNow - leaving.Value).TotalSeconds > 6) WinForms.Application.ExitThread();
        };
        timer.Start();
        WinForms.Application.Run();
        timer.Stop();
        icon.Visible = false;
        return work.IsCompletedSuccessfully ? work.Result : 1;
    }
}
