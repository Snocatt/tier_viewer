using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Threading;

namespace TierViewer;

/// <summary>Hover preview for Insight cover cards: after 0.3 s over a card, a muted 4-second loop plays in its cover
/// (from a favourite moment, else a random point at 20-80 %). One shared small mpv player; local files only.</summary>
public sealed class CardPreview
{
    const double Delay = 0.3, Length = 4, ShortClip = 6;
    readonly WindowsFormsHost _host;
    readonly System.Windows.Forms.Panel _panel = new() { BackColor = System.Drawing.Color.Black };
    readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromSeconds(Delay) };
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(120) };
    Mpv? _mpv;
    bool _failed;
    FrameworkElement? _pending, _card;
    Grid? _cover;
    MediaItem? _item, _pendingItem;
    Grid? _pendingCover;

    Action? _click, _pendingClick;

    public CardPreview()
    {
        _host = new WindowsFormsHost { Child = _panel };
        _wait.Tick += (_, _) => { _wait.Stop(); if (_pending != null) { _click = _pendingClick; Start(_pending, _pendingCover!, _pendingItem!); }; };
        _watch.Tick += (_, _) => { if (_card != null && !MouseOver(_card)) Stop(); };
        _panel.MouseClick += (_, _) => { _click?.Invoke(); };
    }

    public static bool Enabled => Settings.Current.InsightPreview && Settings.Current.InsightThumbnails;

    /// <param name="click">What a click on the playing preview does (the video window takes the mouse from the card).</param>
    public void Enter(FrameworkElement card, Grid cover, MediaItem item, Action click)
    {
        if (!Enabled || _failed || item.IsOnline || card == _card) return;
        _pending = card; _pendingCover = cover; _pendingItem = item; _pendingClick = click;
        _wait.Stop();
        _wait.Start();
    }

    public void Leave(FrameworkElement card)
    {
        if (_pending == card) { _wait.Stop(); _pending = null; }
        // A playing preview stops from the watch timer: the video window itself takes the mouse, so WPF says "left".
    }

    static bool MouseOver(FrameworkElement e)
    {
        if (!e.IsVisible || PresentationSource.FromVisual(e) == null) return false;
        var p = System.Windows.Forms.Cursor.Position;
        var tl = e.PointToScreen(new Point(0, 0));
        var br = e.PointToScreen(new Point(e.ActualWidth, e.ActualHeight));
        return p.X >= tl.X && p.X < br.X && p.Y >= tl.Y && p.Y < br.Y;
    }

    void Start(FrameworkElement card, Grid cover, MediaItem item)
    {
        if (!MouseOver(card)) return;
        var click = _click;
        Stop();
        _click = click;
        _card = card; _cover = cover; _item = item;
        _host.Width = cover.ActualWidth;
        _host.Height = cover.ActualHeight;
        cover.Children.Add(_host);
        _watch.Start();
        if (_mpv == null)
        {
            try
            {
                _mpv = new Mpv(_panel.Handle, m =>
                {
                    m.SetOption("input-default-bindings", "no");
                    m.SetOption("input-vo-keyboard", "no");
                    m.SetOption("osd-level", "0");
                    m.SetOption("mute", "yes");
                    m.SetOption("aid", "no");
                    m.SetOption("sid", "no");
                    m.SetOption("ytdl", "no");
                    m.SetOption("hwdec", "auto-safe");
                    m.SetOption("vd-lavc-skiploopfilter", "all");
                    m.SetOption("vd-lavc-fast", "yes");
                    m.SetOption("cursor-autohide", "no");
                });
                _mpv.BindKey("MBTN_LEFT", "tv preview-click");
                _mpv.ScriptMessage += args =>
                {
                    if (args.Length > 1 && args[1] == "preview-click")
                        _host.Dispatcher.BeginInvoke(() => { _click?.Invoke(); });
                };
            }
            catch { _failed = true; Stop(); return; }
        }
        try
        {
            var d = item.Duration?.TotalSeconds;
            string opts;
            if (d is not { } len) opts = "start=25%,loop-file=inf";
            else if (len <= ShortClip) opts = "loop-file=inf";
            else
            {
                var moments = CentralDb.Current.MomentsOf(item).Where(t => t >= 0 && t < len - 1).ToList();
                double at = moments.Count > 0 ? moments[Random.Shared.Next(moments.Count)] : len * (0.2 + 0.6 * Random.Shared.NextDouble());
                at = Math.Max(0, Math.Min(at, len - Length));
                string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
                opts = $"start={F(at)},ab-loop-a={F(at)},ab-loop-b={F(at + Length)},loop-file=no";
            }
            _mpv.Command("loadfile", item.FullPath, "replace", "-1", opts);
        }
        catch { Stop(); }
    }

    public void Stop()
    {
        _wait.Stop();
        _watch.Stop();
        _pending = null;
        if (_card == null) return;
        try { _mpv?.Command("stop"); } catch { }
        (_host.Parent as Panel)?.Children.Remove(_host);
        _card = null; _cover = null; _item = null; _click = null;
    }
}
