namespace TierViewer;

/// <summary>Comic series (image viewer slice 7): keys on a selected series line, and the "one line" switch.</summary>
public partial class MainWindow
{
    /// <summary>A series line is selected in the focused list: rating and tag keys act on the series. True when handled.</summary>
    bool SeriesCommand(string cmd)
    {
        // While reading, the keys always rate the open volume (spec), even with the series line still selected.
        if (_library == null || ReaderOpen || Playlist.FocusedSeries is not { } s) return false;
        if (cmd == "rate:clear") _library.RateSeries(s, null);
        else if (cmd.StartsWith("rate:") && int.TryParse(cmd[5..], out var stars)) _library.RateSeries(s, stars);
        else if (cmd is "rate:up" or "rate:down")
        {
            var order = Config.Tiers.Select(t => t.Stars).OrderBy(x => x).ToList();
            int at = s.Stars is { } cur ? order.IndexOf(cur) : -1;
            int next = at < 0 ? (cmd == "rate:up" ? 0 : order.Count - 1) : Math.Clamp(at + (cmd == "rate:up" ? 1 : -1), 0, order.Count - 1);
            _library.RateSeries(s, order[next]);
        }
        // After the key's own text input, or the "t" would land in the new box.
        else if (cmd == "addtag") Dispatcher.BeginInvoke(() => Playlist.AskSeriesTag(s), System.Windows.Threading.DispatcherPriority.Background);
        else if (cmd.StartsWith("tag:")) _library.ToggleSeriesTag(s, cmd[4..]);
        else return false;
        return true;
    }

    void ToggleSeriesLines()
    {
        Settings.Current.SeriesCollapse = !Settings.Current.SeriesCollapse;
        Settings.Current.Save();
        Playlist.Rebuild();
        Osd(Settings.Current.SeriesCollapse ? L.T("series.linesOn", "Comic series: one line each (tiers view)")
                                            : L.T("series.linesOff", "Comic series: every volume in its own tier"));
    }
}
