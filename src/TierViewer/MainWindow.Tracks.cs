using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace TierViewer;

/// <summary>Audio and Video menus: tracks, subtitles, aspect ratio, crop, zoom, rotation.</summary>
public partial class MainWindow
{
    sealed record Track(string Id, string Type, string Label, bool Selected);

    List<Track> Tracks()
    {
        var list = new List<Track>();
        if (_mpv == null) return list;
        int count = int.TryParse(_mpv.GetString("track-list/count"), out var c) ? c : 0;
        for (int i = 0; i < count; i++)
        {
            string P(string name) => _mpv.GetString($"track-list/{i}/{name}") ?? "";
            var parts = new List<string>();
            if (P("title") is { Length: > 0 } title) parts.Add(title);
            if (P("lang") is { Length: > 0 } lang) parts.Add(lang);
            if (P("codec") is { Length: > 0 } codec) parts.Add(codec);
            if (P("external") == "yes") parts.Add("external");
            var id = P("id");
            list.Add(new Track(id, P("type"), $"#{id}  " + (parts.Count > 0 ? string.Join(" · ", parts) : "track"),
                               P("selected") == "yes"));
        }
        return list;
    }

    static MenuItem Item(string header, Action click, bool isChecked = false, bool enabled = true)
    {
        var mi = new MenuItem { Header = header.Replace("_", "__"), IsChecked = isChecked, IsEnabled = enabled };
        mi.Click += (_, _) => click();
        return mi;
    }

    void AudioMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != sender) return;
        var menu = (MenuItem)sender;
        menu.Items.Clear();
        var audio = Tracks().Where(t => t.Type == "audio").ToList();
        if (audio.Count == 0) { menu.Items.Add(Item("(no audio tracks)", () => { }, enabled: false)); return; }
        foreach (var t in audio) menu.Items.Add(Item(t.Label, () => TrySet("aid", t.Id), t.Selected));
        menu.Items.Add(Item("No audio", () => TrySet("aid", "no"), !audio.Any(t => t.Selected)));
    }

    void VideoMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource != sender) return;
        var menu = (MenuItem)sender;
        menu.Items.Clear();

        // Subtitles
        var subs = new MenuItem { Header = "Subtitles" };
        var subTracks = Tracks().Where(t => t.Type == "sub").ToList();
        foreach (var t in subTracks) subs.Items.Add(Item(t.Label, () => TrySet("sid", t.Id), t.Selected));
        subs.Items.Add(Item("Off", () => TrySet("sid", "no"), !subTracks.Any(t => t.Selected)));
        subs.Items.Add(new Separator());
        subs.Items.Add(Item("Load a subtitle file…", LoadSubtitle, enabled: _current != null));
        menu.Items.Add(subs);
        menu.Items.Add(new Separator());

        // Aspect ratio
        var aspectNow = _mpv?.GetString("video-aspect-override") ?? "-1";
        var aspect = new MenuItem { Header = "Aspect ratio" };
        foreach (var (label, value) in new[] { ("Default", "-1"), ("16:9", "16:9"), ("4:3", "4:3"), ("21:9", "2.33"),
                                               ("1:1", "1:1"), ("9:16", "9:16"), ("2.35:1", "2.35") })
            aspect.Items.Add(Item(label, () => { TrySet("video-aspect-override", value); Osd("Aspect ratio: " + label); },
                                  SameAspect(aspectNow, value)));
        menu.Items.Add(aspect);

        // Crop to a ratio, centred
        var crop = new MenuItem { Header = "Crop" };
        var cropNow = _mpv?.GetString("video-crop") ?? "";
        crop.Items.Add(Item("None", () => { TrySet("video-crop", ""); Osd("Crop: none"); }, cropNow is "" or "0x0"));
        foreach (var (label, ratio) in new[] { ("16:9", 16.0 / 9), ("4:3", 4.0 / 3), ("21:9", 21.0 / 9), ("1:1", 1.0), ("9:16", 9.0 / 16) })
            crop.Items.Add(Item(label, () => CropTo(ratio, label), enabled: _videoW > 0 && _videoH > 0));
        menu.Items.Add(crop);

        // Zoom
        var zoom = new MenuItem { Header = "Zoom" };
        zoom.Items.Add(Item("Zoom in", () => ZoomBy(+0.1)));
        zoom.Items.Add(Item("Zoom out", () => ZoomBy(-0.1)));
        zoom.Items.Add(Item("Fill the window (crop edges)", () => { TrySet("panscan", "1"); Osd("Fill the window"); }));
        zoom.Items.Add(Item("Reset", () =>
        {
            TrySet("video-zoom", "0"); TrySet("panscan", "0"); TrySet("video-pan-x", "0"); TrySet("video-pan-y", "0");
            Osd("Zoom: reset");
        }));
        menu.Items.Add(zoom);

        // Rotate
        var rotate = new MenuItem { Header = "Rotate" };
        int rotNow = int.TryParse(_mpv?.GetString("video-rotate"), out var r) ? r : 0;
        foreach (var deg in new[] { 0, 90, 180, 270 })
            rotate.Items.Add(Item(deg == 0 ? "None" : $"{deg}°", () => { TrySet("video-rotate", deg.ToString()); Osd($"Rotate: {deg}°"); },
                                  rotNow == deg));
        menu.Items.Add(rotate);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Reset video settings (Ctrl+R)", () => RunCommand("reset")));
    }

    static bool SameAspect(string now, string value)
    {
        if (value == "-1") return now is "-1" or "" or "no";
        static double? Ratio(string s)
        {
            var p = s.Split(':');
            if (p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b != 0) return a / b;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
        return Ratio(now) is { } x && Ratio(value) is { } y && Math.Abs(x - y) < 0.01;
    }

    void CropTo(double ratio, string label)
    {
        if (_videoW is not { } w || _videoH is not { } h || w <= 0 || h <= 0) return;
        double cw = w, ch = h;
        if (w / h > ratio) cw = Math.Round(h * ratio); else ch = Math.Round(w / ratio);
        var x = Math.Round((w - cw) / 2);
        var y = Math.Round((h - ch) / 2);
        TrySet("video-crop", $"{cw:0}x{ch:0}+{x:0}+{y:0}");
        Osd("Crop: " + label);
    }

    void ZoomBy(double step)
    {
        double now = double.TryParse(_mpv?.GetString("video-zoom"), NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ? z : 0;
        var next = Math.Round(now + step, 2);
        TrySet("video-zoom", next.ToString(CultureInfo.InvariantCulture));
        Osd($"Zoom: {Math.Pow(2, next) * 100:0}%"); // video-zoom is log2 of the scale
    }

    void LoadSubtitle()
    {
        if (_current == null) return;
        var dialog = new OpenFileDialog
        {
            Title = "Load a subtitle file",
            InitialDirectory = System.IO.Path.GetDirectoryName(_current.FullPath),
            Filter = "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sub;*.idx;*.sup|All files|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;
        try { _mpv?.Command("sub-add", dialog.FileName, "select"); Osd("Subtitle: " + System.IO.Path.GetFileName(dialog.FileName)); }
        catch (Exception ex) { Osd("Could not load the subtitle: " + ex.Message); }
    }
}
