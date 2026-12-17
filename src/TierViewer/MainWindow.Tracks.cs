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


    const string LoudnormFilter = "@tvnorm:lavfi=[dynaudnorm=f=250:g=15]";
    bool LoudnormOn => (_mpv?.GetString("af") ?? "").Contains("tvnorm");

    /// <summary>Quiet and loud videos come out at a similar level (ffmpeg's dynaudnorm, which works while playing).</summary>
    void ToggleLoudnorm()
    {
        try { _mpv?.Command("af", "toggle", LoudnormFilter); } catch { }
        Osd(LoudnormOn ? L.T("main.tracks.Even out loudness: on", "Even out loudness: on") : L.T("main.tracks.Even out loudness: off", "Even out loudness: off"));
    }

    void StepChapter(int dir)
    {
        int count = int.TryParse(_mpv?.GetString("chapters"), out var c) ? c : 0;
        if (count == 0) { Osd(L.T("main.tracks.No chapters", "No chapters")); return; }
        try { _mpv?.Command("add", "chapter", dir.ToString()); } catch { }
        int now = int.TryParse(_mpv?.GetString("chapter"), out var n) ? n : 0;
        var title = _mpv?.GetString("chapter-metadata/title");
        Osd(L.F("main.tracks.Chapter {} of {}", "Chapter {0} of {1}", Math.Clamp(now + 1, 1, count), count) + (string.IsNullOrEmpty(title) ? "" : "  ·  " + title));
    }

    /// <summary>Cycle audio ("aid") or subtitle ("sid") tracks and say which one is on.</summary>
    void NextTrack(string prop, string what)
    {
        var type = prop == "aid" ? "audio" : "sub";
        var list = Tracks().Where(t => t.Type == type).ToList();
        if (list.Count == 0) { Osd(L.F("main.tracks.{}: none in this file", "{0}: none in this file", what)); return; }
        try { _mpv?.Command("cycle", prop); } catch { }
        var on = Tracks().FirstOrDefault(t => t.Type == type && t.Selected);
        Osd($"{what}: " + (on?.Label ?? "off"));
    }

    void ToggleSubtitles()
    {
        try { _mpv?.Command("cycle", "sub-visibility"); } catch { }
        Osd(_mpv?.GetString("sub-visibility") == "no" ? L.T("main.tracks.Subtitles: hidden", "Subtitles: hidden") : L.T("main.tracks.Subtitles: shown", "Subtitles: shown"));
    }

    static readonly (string Label, string Value)[] Aspects =
        { (L.T("main.tracks.Default", "Default"), "-1"), ("16:9", "16:9"), ("4:3", "4:3"), ("21:9", "2.33"), ("1:1", "1:1"), ("9:16", "9:16"), ("2.35:1", "2.35") };

    void NextAspect()
    {
        var now = _mpv?.GetString("video-aspect-override") ?? "-1";
        int i = Array.FindIndex(Aspects, a => SameAspect(now, a.Value));
        var next = Aspects[(i + 1) % Aspects.Length];
        TrySet("video-aspect-override", next.Value);
        Osd(L.T("main.tracks.Aspect ratio:", "Aspect ratio: ") + next.Label);
    }

    void ResetZoom()
    {
        TrySet("video-zoom", "0"); TrySet("panscan", "0"); TrySet("video-pan-x", "0"); TrySet("video-pan-y", "0");
        Osd(L.T("main.tracks.Zoom: reset", "Zoom: reset"));
    }

    void RotateBy(int deg)
    {
        int now = int.TryParse(_mpv?.GetString("video-rotate"), out var r) ? r : 0;
        var next = (now + deg) % 360;
        TrySet("video-rotate", next.ToString());
        Osd(L.F("main.tracks.Rotate: {}°", "Rotate: {0}°", next));
    }

    /// <summary>Brightness and contrast run from -100 to 100; 0 is the video as it is.</summary>
    void StepPicture(string prop, int step)
    {
        int now = int.TryParse(_mpv?.GetString(prop), out var v) ? v : 0;
        var next = Math.Clamp(now + step, -100, 100);
        TrySet(prop, next.ToString());
        Osd($"{(prop == "brightness" ? "Brightness" : "Contrast")}: {(next > 0 ? "+" : "")}{next}");
    }

    /// <summary>Display-only items (aspect, crop, zoom, rotate, flip, picture), shared by the Video
    /// menu and the right-click menu on the video.</summary>
    void AddPictureItems(ItemCollection items)
    {
        // Aspect ratio
        var aspectNow = _mpv?.GetString("video-aspect-override") ?? "-1";
        var aspect = new MenuItem { Header = L.T("main.tracks.Aspect ratio", "Aspect ratio") };
        foreach (var (label, value) in Aspects)
            aspect.Items.Add(Item(label, () => { TrySet("video-aspect-override", value); Osd(L.T("main.tracks.Aspect ratio:", "Aspect ratio: ") + label); },
                                  SameAspect(aspectNow, value)));
        aspect.Items.Add(new Separator());
        aspect.Items.Add(Item(L.T("main.tracks.Next aspect ratio", "Next aspect ratio"), NextAspect, key: "aspect"));
        items.Add(aspect);

        // Crop to a ratio, centred
        var crop = new MenuItem { Header = L.T("main.tracks.Crop", "Crop") };
        var cropNow = _mpv?.GetString("video-crop") ?? "";
        crop.Items.Add(Item(L.T("main.tracks.None", "None"), () => { TrySet("video-crop", ""); Osd(L.T("main.tracks.Crop: none", "Crop: none")); }, cropNow is "" or "0x0"));
        foreach (var (label, ratio) in new[] { ("16:9", 16.0 / 9), ("4:3", 4.0 / 3), ("21:9", 21.0 / 9), ("1:1", 1.0), ("9:16", 9.0 / 16) })
            crop.Items.Add(Item(label, () => CropTo(ratio, label), enabled: _videoW > 0 && _videoH > 0));
        items.Add(crop);

        // Zoom
        var zoom = new MenuItem { Header = L.T("main.tracks.Zoom", "Zoom") };
        zoom.Items.Add(Item(L.T("main.tracks.Zoom in", "Zoom in"), () => ZoomBy(+0.1), key: "zoom:in"));
        zoom.Items.Add(Item(L.T("main.tracks.Zoom out", "Zoom out"), () => ZoomBy(-0.1), key: "zoom:out"));
        zoom.Items.Add(Item(L.T("main.tracks.Fill the window (crop edges)", "Fill the window (crop edges)"), () => { TrySet("panscan", "1"); Osd(L.T("main.tracks.Fill the window", "Fill the window")); }));
        zoom.Items.Add(Item(L.T("main.tracks.Reset", "Reset"), ResetZoom, key: "zoom:reset"));
        items.Add(zoom);

        // Rotate
        var rotate = new MenuItem { Header = L.T("main.tracks.Rotate", "Rotate") };
        int rotNow = int.TryParse(_mpv?.GetString("video-rotate"), out var r) ? r : 0;
        foreach (var deg in new[] { 0, 90, 180, 270 })
            rotate.Items.Add(Item(deg == 0 ? L.T("main.tracks.None", "None") : $"{deg}°", () => { TrySet("video-rotate", deg.ToString()); Osd(L.F("main.tracks.Rotate: {}°", "Rotate: {0}°", deg)); },
                                  rotNow == deg));
        rotate.Items.Add(new Separator());
        rotate.Items.Add(Item(L.T("main.tracks.Rotate 90°", "Rotate 90°"), () => RunCommand("rotate"), key: "rotate"));
        items.Add(rotate);

        // Flip (mpv video filters; Ctrl+R clears them)
        var vf = _mpv?.GetString("vf") ?? "";
        var flip = new MenuItem { Header = L.T("main.tracks.Flip", "Flip") };
        flip.Items.Add(Item(L.T("main.tracks.Mirror (left ↔ right)", "Mirror (left ↔ right)"), () => ToggleFlip("hflip", L.T("main.tracks.Mirror", "Mirror")), vf.Contains("hflip")));
        flip.Items.Add(Item(L.T("main.tracks.Upside down", "Upside down"), () => ToggleFlip("vflip", L.T("main.tracks.Upside down", "Upside down")), vf.Contains("vflip")));
        items.Add(flip);

        // Picture: brightness and contrast (YUV video; mpv skips RGB sources)
        var picture = new MenuItem { Header = L.T("main.tracks.Brightness and contrast", "Brightness and contrast") };
        picture.Items.Add(Item(L.T("main.tracks.Brighter", "Brighter"), () => RunCommand("brightness:up"), key: "brightness:up"));
        picture.Items.Add(Item(L.T("main.tracks.Darker", "Darker"), () => RunCommand("brightness:down"), key: "brightness:down"));
        picture.Items.Add(Item(L.T("main.tracks.More contrast", "More contrast"), () => RunCommand("contrast:up"), key: "contrast:up"));
        picture.Items.Add(Item(L.T("main.tracks.Less contrast", "Less contrast"), () => RunCommand("contrast:down"), key: "contrast:down"));
        picture.Items.Add(Item(L.T("main.tracks.Reset", "Reset"), () => RunCommand("picture:reset"), key: "picture:reset"));
        items.Add(picture);
    }

    void ToggleFlip(string filter, string label)
    {
        try { _mpv?.Command("vf", "toggle", filter); } catch { }
        Osd(label + ((_mpv?.GetString("vf") ?? "").Contains(filter) ? L.T("main.tracks.: on", ": on") : L.T("main.tracks.: off", ": off")));
    }

    /// <summary>Right-click on the video: display-only settings. mpv draws local and online videos
    /// alike, so this works for streaming too.</summary>
    void ShowVideoContextMenu()
    {
        var cm = new ContextMenu { PlacementTarget = VideoHost, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        // The same skeleton as the list menus: rate and tag first, then player things, resetting last.
        FillMenu(cm.Items, VideoMenuLayout);
        cm.Items.Insert(cm.Items.Count - 2, Item(_fullscreen ? L.T("main.tracks.Exit fullscreen", "Exit fullscreen") : L.T("main.tracks.Fullscreen", "Fullscreen"), () => RunCommand("fullscreen"), key: "fullscreen"));
        if (_current is { IsOnline: false } item)
            cm.Items.Insert(cm.Items.Count - 2, Item(L.T("main.tracks.Show in Explorer", "Show in Explorer"), () =>
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{item.FullPath}\"")));
        cm.IsOpen = true;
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
        Osd(L.T("main.tracks.Crop:", "Crop: ") + label);
    }

    void ZoomBy(double step)
    {
        double now = double.TryParse(_mpv?.GetString("video-zoom"), NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ? z : 0;
        var next = Math.Round(now + step, 2);
        TrySet("video-zoom", next.ToString(CultureInfo.InvariantCulture));
        Osd(L.F("main.tracks.Zoom: {}%", "Zoom: {0:0}%", Math.Pow(2, next) * 100)); // video-zoom is log2 of the scale
    }

    void LoadSubtitle()
    {
        if (_current == null) return;
        var dialog = new OpenFileDialog
        {
            Title = L.T("main.tracks.Load a subtitle file", "Load a subtitle file"),
            InitialDirectory = System.IO.Path.GetDirectoryName(_current.FullPath),
            Filter = "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sub;*.idx;*.sup|All files|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;
        try { _mpv?.Command("sub-add", dialog.FileName, "select"); Osd(L.T("main.tracks.Subtitle:", "Subtitle: ") + System.IO.Path.GetFileName(dialog.FileName)); }
        catch (Exception ex) { Osd(L.T("main.tracks.Could not load the subtitle:", "Could not load the subtitle: ") + ex.Message); }
    }
}
