using System.Globalization;
using System.IO;

namespace TierViewer;

/// <summary>Player basics: subtitle and audio timing, screenshots, A-B loop.</summary>
public partial class MainWindow
{
    /// <summary>Shift the subtitles ("sub-delay") or the sound ("audio-delay") by a step; a positive delay shows or plays it later.</summary>
    void StepDelay(string property, double step)
    {
        if (_mpv == null || _current == null || _stopped) { Osd(L.T("main.commands.Play something first", "Play something first")); return; }
        double now = double.TryParse(_mpv.GetString(property), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
        SetDelay(property, Math.Round(now + step, 1));
    }

    void SetDelay(string property, double seconds)
    {
        TrySet(property, seconds.ToString("0.0", CultureInfo.InvariantCulture));
        string what = property == "sub-delay" ? L.T("basics.subtitles", "Subtitles") : L.T("basics.sound", "Sound");
        Osd(seconds == 0 ? L.F("basics.inTime", "{0}: in time", what)
            : seconds > 0 ? L.F("basics.later", "{0}: {1:0.0} s later", what, seconds)
            : L.F("basics.earlier", "{0}: {1:0.0} s earlier", what, -seconds));
    }

    /// <summary>
    /// The folder screenshots go to: Pictures\Tier Player. Windows can refuse that (controlled folder access keeps
    /// unknown programs out of Pictures); then they go to a Screenshots folder beside the settings.
    /// </summary>
    static string ScreenshotDir()
    {
        foreach (var dir in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), AppInfo.Name), Path.Combine(AppInfo.DataDir, "Screenshots") })
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".write-test");
                File.WriteAllBytes(probe, []);
                File.Delete(probe);
                return dir;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        throw new IOException("No folder to save screenshots in");
    }

    /// <summary>Save the picture on screen as a PNG (the video frame at its own size, without subtitles or messages).</summary>
    void Screenshot()
    {
        if (_mpv == null || _current is not { } item || _stopped) { Osd(L.T("main.commands.Play something first", "Play something first")); return; }
        try
        {
            string dir = ScreenshotDir();
            string name = string.Concat(Path.GetFileNameWithoutExtension(item.Name).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            if (name.Length > 80) name = name[..80];
            var at = TimeSpan.FromSeconds(Math.Max(0, _timePos));
            string file = Path.Combine(dir, $"{name} {(int)at.TotalHours:00}-{at.Minutes:00}-{at.Seconds:00}.{at.Milliseconds:000}.png");
            _mpv.Command("screenshot-to-file", file, "video");
            Osd(L.F("basics.shotSaved", "Screenshot saved in {0}: {1}", dir, Path.GetFileName(file)));
        }
        catch (Exception ex)
        {
            Crash.Log("screenshot", ex);
            Osd(L.T("basics.shotFailed", "Could not save the screenshot"));
        }
    }

    /// <summary>A-B loop: the first press marks the start, the second the end (and the part repeats), the third ends it.</summary>
    void AbLoop()
    {
        if (_mpv == null || _current == null || _stopped) { Osd(L.T("main.commands.Play something first", "Play something first")); return; }
        MpvCommand("ab-loop");
        double? a = LoopPoint("ab-loop-a"), b = LoopPoint("ab-loop-b");
        double total = Math.Max(a ?? 0, b ?? 0);
        Osd(a == null ? L.T("basics.loopOff", "A-B loop: off")
            : b == null ? L.F("basics.loopA", "A-B loop: starts at {0}. Press again at the end.", FormatTime(a.Value, total))
            : L.F("basics.loopOn", "A-B loop: {0} to {1}", FormatTime(a.Value, total), FormatTime(b.Value, total)));
    }

    bool AbLoopOn => _mpv != null && LoopPoint("ab-loop-a") != null;

    double? LoopPoint(string property) =>
        double.TryParse(_mpv?.GetString(property), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}
