using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace TierViewer;

/// <summary>Player state read from mpv properties.</summary>
public partial class MainWindow
{
    // ---------------- player state (mpv properties) ----------------

    /// <summary>Count the subtitle tracks inside the playing file (not sidecars) for the Subs column and the nosubs filter.</summary>
    void RememberEmbeddedSubs()
    {
        if (_current is not { IsOnline: false } item || _mpv == null) return;
        int count = int.TryParse(_mpv.GetString("track-list/count"), out var c) ? c : 0, subs = 0;
        for (int i = 0; i < count; i++)
            if (_mpv.GetString($"track-list/{i}/type") == "sub" && _mpv.GetString($"track-list/{i}/external") != "yes") subs++;
        CentralDb.Current.SetSubs(item, subs);
    }

    /// <summary>Runs on mpv's event thread.</summary>
    void OnMpvProperty(string name, object? value)
    {
        switch (name)
        {
            case "time-pos": _timePos = value as double? ?? 0; return;
            case "duration":
                if (value is double d)
                {
                    _duration = d;
                    Dispatcher.BeginInvoke(() =>
                    {
                        DrawMoments();
                        if (d > 0) ShowWorkSubtitles(true);
                        if (d > 0) RememberEmbeddedSubs();
                        // An online video's length is known once it plays.
                        if (_current is { IsOnline: true, Duration: null } it && d > 0) { it.Duration = TimeSpan.FromSeconds(d); _library?.CacheSeconds(it, d); _library?.SaveMetaIfChanged(); }
                    });
                }
                return;
        }
        Dispatcher.BeginInvoke(() =>
        {
            switch (name)
            {
                case "pause":
                    _paused = value is true;
                    PlayPauseButton.Content = value is true || _current == null ? "" : "";
                    return;
                case "volume" when value is double v:
                    _volumeFromMpv = true;
                    VolumeSlider.Value = Math.Min(v, VolumeSlider.Maximum);
                    _volumeFromMpv = false;
                    return;
                case "speed" when value is double sp:
                    SpeedButton.Content = sp.ToString("0.##", CultureInfo.InvariantCulture) + "\u00D7";
                    SpeedButton.Visibility = Math.Abs(sp - 1) < 0.001 ? Visibility.Collapsed : Visibility.Visible;
                    return;
                case "mute":
                    VolumeIcon.Text = value is true ? "" : "";
                    return;
                case "width": _videoW = value as double?; break;
                case "height": _videoH = value as double?; break;
                case "container-fps": _fps = value as double?; break;
                case "video-format": _codec = value as string; break;
                case "audio-params/hr-channels": _channels = value as string; break;
            }
            UpdateMediaText();
        });
    }

    void UpdateTime()
    {
        if (_seeking && Mouse.LeftButton == MouseButtonState.Released) EndSeek(); // missed button-up
        if (ReaderOpen) { UpdatePageSlider(); return; }
        double duration = _duration, pos = _timePos;
        if (!_seeking)
        {
            SeekSlider.Maximum = Math.Max(duration, 0.001);
            SeekSlider.Value = Math.Clamp(pos, 0, SeekSlider.Maximum);
        }
        TimeText.Text = _current == null ? "" :
            Settings.Current.ShowRemaining && duration > 0
                ? $"-{FormatTime(duration - (_seeking ? SeekSlider.Value : pos), duration)} / {FormatTime(duration, duration)}"
                : $"{FormatTime(_seeking ? SeekSlider.Value : pos, duration)} / {FormatTime(duration, duration)}";
    }

    static string FormatTime(double seconds, double total)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return total >= 3600 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
    }

    void EndSeek()
    {
        if (!_seeking) return;
        _seeking = false;
        Seek(SeekSlider.Value, exact: true);
    }

    void Seek(double seconds, bool exact)
    {
        if (_current == null) return;
        if (ReaderOpen) { int p = (int)Math.Round(seconds); if (p != _page) ShowPage(p); return; } // the page slider
        try { _mpv?.Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), exact ? "absolute+exact" : "absolute"); }
        catch (InvalidOperationException) { } // nothing loaded yet
    }

    void TrySet(string property, string value)
    {
        try { _mpv?.SetString(property, value); } catch (InvalidOperationException) { }
    }

    // Ctrl+R: undo stray player hotkeys (zoom, pan, speed, delays, loops, colours...) by putting these
    // back to their values when mpv started. Volume and fullscreen are left alone.
    static readonly string[] ResetProps =
    {
        "speed", "mute", "video-zoom", "video-pan-x", "video-pan-y", "video-rotate",
        "video-aspect-override", "video-crop", "video-unscaled", "panscan", "brightness", "contrast", "gamma",
        "saturation", "hue", "deband", "deinterlace", "sub-visibility", "sub-delay", "sub-scale",
        "sub-pos", "audio-delay", "loop-file", "loop-playlist", "ab-loop-a", "ab-loop-b", "osd-level", "af", "vf",
    };

    void ResetSettings()
    {
        if (_mpv == null) return;
        var changed = new List<string>();
        foreach (var (prop, value) in _startupValues)
        {
            if (value == null || _mpv.GetString(prop) == value) continue;
            TrySet(prop, value);
            changed.Add(prop);
        }
        Osd(changed.Count == 0 ? L.T("main.player.Settings: nothing to reset", "Settings: nothing to reset") : L.T("main.player.Reset:", "Reset: ") + string.Join(", ", changed));
    }

    void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        _fullscreen = on;
        MenuBarPanel.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (_playlistWindow == null) SetPanelVisible(!on && PlaylistToggle.IsChecked == true);
        if (on)
        {
            _stateBeforeFullscreen = WindowState;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Normal; // so Maximized covers the taskbar too
            WindowState = WindowState.Maximized;
            MovePanelsToOverlay();
            _lastCursor = WinForms.Cursor.Position;
            _overlayTimer.Start();
            Dispatcher.BeginInvoke(ShowOverlay, DispatcherPriority.Loaded);
        }
        else
        {
            _overlayTimer.Stop();
            SetVideoCursorHidden(false);
            MovePanelsBack();
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _stateBeforeFullscreen;
        }
    }

}
