using System.IO;

namespace TierViewer;

/// <summary>How pages are laid out: one at a time, two side by side (a spread), or all pages joined top to bottom
/// (vertical scroll, for webtoons).</summary>
public enum ReaderLayout { Single, Spread, Strip }

/// <summary>How a page is sized to the window: all of it, its width, its height, or its own pixels.</summary>
public enum ReaderFit { Whole, Width, Height, Original }

/// <summary>
/// The comic reader's view settings (docs/image-viewer, slice 4). Each value may be unset (null) so that a volume's
/// own settings, then its series' (parent folder), then what the pages suggest, then the global default fill in.
/// Stored as short text: "layout=spread;fit=width;dir=rtl;shift=1".
/// </summary>
public sealed class ReaderPrefs
{
    public ReaderLayout? Layout { get; set; }
    public ReaderFit? Fit { get; set; }
    public bool? RightToLeft { get; set; }
    /// <summary>Spreads: the cover is paired too (pairs move by one page). Kept per volume only.</summary>
    public bool? Shift { get; set; }

    public static ReaderPrefs Parse(string? text)
    {
        var p = new ReaderPrefs();
        if (string.IsNullOrWhiteSpace(text)) return p;
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2) continue;
            var v = kv[1].Trim();
            switch (kv[0].Trim())
            {
                case "layout": if (Enum.TryParse<ReaderLayout>(v, true, out var l)) p.Layout = l; break;
                case "fit": if (Enum.TryParse<ReaderFit>(v, true, out var f)) p.Fit = f; break;
                case "dir": p.RightToLeft = v == "rtl"; break;
                case "shift": p.Shift = v == "1"; break;
            }
        }
        return p;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Layout != null) parts.Add("layout=" + Layout.Value.ToString().ToLowerInvariant());
        if (Fit != null) parts.Add("fit=" + Fit.Value.ToString().ToLowerInvariant());
        if (RightToLeft != null) parts.Add("dir=" + (RightToLeft.Value ? "rtl" : "ltr"));
        if (Shift != null) parts.Add("shift=" + (Shift.Value ? "1" : "0"));
        return string.Join(";", parts);
    }

    /// <summary>Fill the unset values from <paramref name="fallback"/>.</summary>
    public ReaderPrefs Or(ReaderPrefs? fallback) => fallback == null ? this : new ReaderPrefs
    {
        Layout = Layout ?? fallback.Layout,
        Fit = Fit ?? fallback.Fit,
        RightToLeft = RightToLeft ?? fallback.RightToLeft,
        Shift = Shift ?? fallback.Shift,
    };
}

/// <summary>Page layout helpers for the reader: spreads, the webtoon guess and ComicInfo's reading direction.</summary>
public static class ReaderLayouts
{
    /// <summary>The spreads of a volume as (first page, page count). The cover stands alone (unless
    /// <paramref name="shift"/>), a wide page stands alone (it is already a spread), and the rest pair up.
    /// <paramref name="wide"/> says whether a page is wider than tall (false while not yet known).</summary>
    public static List<(int First, int Count)> Spreads(int pages, Func<int, bool> wide, bool shift)
    {
        // Shift moves every run of pairs by one: the cover pairs with page 2, and after a wide page the next page
        // stands alone, so a pair that was off anywhere in the book can be put right.
        var list = new List<(int, int)>();
        int i = 0;
        bool alone = !shift; // the next page of a new run stands alone
        while (i < pages)
        {
            if (alone || wide(i) || i + 1 >= pages || wide(i + 1)) { list.Add((i, 1)); i++; }
            else { list.Add((i, 2)); i += 2; }
            alone = shift && i < pages && i > 0 && wide(i - 1) && !wide(i);
        }
        return list;
    }

    /// <summary>Webtoon: most of the measured pages are at least twice as tall as wide.</summary>
    public static bool LooksLikeStrip(IEnumerable<(int W, int H)> sizes)
    {
        var known = sizes.Where(s => s.W > 0 && s.H > 0).ToList();
        return known.Count > 0 && known.Count(s => s.H >= 2 * s.W) * 2 > known.Count;
    }

    /// <summary>ComicInfo.xml says the book reads right to left (Manga = YesAndRightToLeft).</summary>
    public static bool ComicInfoRightToLeft(string? xml) =>
        xml != null && xml.Contains("<Manga>YesAndRightToLeft</Manga>", StringComparison.OrdinalIgnoreCase);

    /// <summary>A folder volume's ComicInfo.xml, or null.</summary>
    public static string? FolderComicInfo(string folder)
    {
        try
        {
            var path = Path.Combine(folder, "ComicInfo.xml");
            return File.Exists(path) && new FileInfo(path).Length < 1_000_000 ? File.ReadAllText(path) : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Tags that suggest a Japanese book (read right to left).</summary>
    public static bool JapaneseTags(IEnumerable<string> tags) =>
        tags.Any(t => t is "japanese" or "language:japanese" or "lang:japanese" or "lang:ja");
}
