using System.Windows.Input;

namespace TierViewer;

/// <summary>
/// Shortcut commands and their keys. Keys use mpv's names ("f", "R", "Ctrl+r", "Shift+LEFT", "SPACE"),
/// so one name binds both inside the video (mpv) and in the rest of the window (WPF).
/// </summary>
public static class Hotkeys
{
    public sealed record Command(string Id, string Name, string[] DefaultKeys);

    /// <summary>Fixed commands. Rating and quick-tag commands are added from the tier / tag settings.</summary>
    static readonly Command[] Fixed =
    {
        new("pause", "Play / pause", new[] { "SPACE" }),
        new("seek:back", "Seek back (short)", new[] { "LEFT" }),
        new("seek:fwd", "Seek forward (short)", new[] { "RIGHT" }),
        new("seek:back-long", "Seek back (long)", new[] { "Shift+LEFT" }),
        new("seek:fwd-long", "Seek forward (long)", new[] { "Shift+RIGHT" }),
        new("speed:down", "Slower", new[] { "[" }),
        new("speed:up", "Faster", new[] { "]" }),
        new("speed:reset", "Normal speed", new[] { "BS" }),
        new("frame:prev", "Previous frame (pauses)", new[] { "," }),
        new("frame:next", "Next frame (pauses)", new[] { "." }),
        new("next", "Next item", new[] { "n", ">" }),
        new("prev", "Previous item", new[] { "p", "<" }),
        new("unrated", "Unrated only on / off (rating advances to the next)", new[] { "U" }),
        new("skim", "Quick skim on / off", new[] { "k" }),
        new("random", "Random mode on / off", new[] { "r" }),
        new("repeat", "Repeat: off / all / group / one file", new[] { "l" }),
        new("fullscreen", "Fullscreen on / off", new[] { "f" }),
        new("exitfs", "Leave fullscreen", new[] { "ESC" }),
        new("rate:clear", "Clear rating", new[] { "0", "`" }),
        new("moment", "Mark a favourite moment", new[] { "c" }),
        new("moment:remove", "Remove the nearest favourite moment", new[] { "C" }),
        new("addtag", "Add a tag…", new[] { "t" }),
        new("undo", "Undo", new[] { "u" }),
        new("redo", "Redo", new[] { "Ctrl+y" }),
        new("tournament", "Tournament (pick the better of two)…", new[] { "T" }),
        new("history", "Recent changes…", new[] { "Ctrl+h" }),
        new("remove", "Remove from the list (file stays)", new[] { "DEL" }),
        new("trash", "Move the file to the Recycle Bin", new[] { "Shift+DEL" }),
        new("view", "Switch list view (tiers / folders / tags)", new[] { "v" }),
        new("search", "Search the list", new[] { "/" }),
        new("reorganize", "Reorganize into tier folders…", new[] { "R" }),
        new("move", "Auto-move after rating on / off", new[] { "M" }),
        new("import", "Folder names to tags", new[] { "I" }),
        new("reset", "Reset player settings", new[] { "Ctrl+r" }),
        new("prefs", "Preferences…", new[] { "Ctrl+," }),
    };

    /// <summary>All commands, in the order the Preferences window shows them.</summary>
    public static List<Command> All()
    {
        var list = new List<Command>(Fixed);
        int at = Array.FindIndex(Fixed, c => c.Id == "rate:clear");
        list.InsertRange(at, Config.Tiers.Select(t =>
            new Command($"rate:{t.Stars}", $"Rate {t.Label} ({t.Stars} stars)", new[] { t.Stars.ToString() })));
        list.AddRange(Config.TagKeys.Select(k => new Command("tag:" + k.Tag, $"Tag \"{k.Tag}\" on / off", new[] { k.Key })));
        return list;
    }

    public static IReadOnlyList<string> KeysFor(Command c) =>
        Settings.Current.Hotkeys.TryGetValue(c.Id, out var keys) ? keys : c.DefaultKeys;

    /// <summary>Key -> command id, from the defaults and the user's changes.</summary>
    public static Dictionary<string, string> Map()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in All())
            foreach (var k in KeysFor(c))
                map.TryAdd(k, c.Id);
        return map;
    }

    /// <summary>mpv's name for a key press, or null for a lone modifier or an unnamed key.</summary>
    public static string? Name(Key key, ModifierKeys mods)
    {
        if (key == Key.System) return null;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin) return null;
        bool shift = mods.HasFlag(ModifierKeys.Shift);

        // Characters: Shift picks the shifted character instead of a "Shift+" prefix (as mpv does).
        string? ch = key switch
        {
            >= Key.A and <= Key.Z => ((char)((shift ? 'A' : 'a') + (key - Key.A))).ToString(),
            >= Key.D0 and <= Key.D9 when !shift => ((char)('0' + (key - Key.D0))).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
            Key.Oem3 => shift ? "~" : "`",
            Key.Oem2 => shift ? "?" : "/",
            Key.Divide => "/",
            Key.Multiply => "*",
            Key.Subtract => "-",
            Key.Add => "+",
            Key.OemPeriod => shift ? ">" : ".",
            Key.OemComma => shift ? "<" : ",",
            Key.OemMinus => shift ? "_" : "-",
            Key.OemPlus => shift ? "+" : "=",
            Key.Oem1 => shift ? ":" : ";",
            Key.Oem7 => shift ? "\"" : "'",
            Key.OemOpenBrackets => shift ? "{" : "[",
            Key.Oem6 => shift ? "}" : "]",
            Key.Oem5 => shift ? "|" : "\\",
            _ => null,
        };
        string? named = ch != null ? null : key switch
        {
            Key.Left => "LEFT", Key.Right => "RIGHT", Key.Up => "UP", Key.Down => "DOWN",
            Key.Space => "SPACE", Key.Enter => "ENTER", Key.Tab => "TAB", Key.Back => "BS",
            Key.Delete => "DEL", Key.Insert => "INS", Key.Home => "HOME", Key.End => "END",
            Key.PageUp => "PGUP", Key.PageDown => "PGDWN", Key.Escape => "ESC",
            >= Key.F1 and <= Key.F12 => "F" + (key - Key.F1 + 1),
            >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(), // with Shift
            _ => null,
        };
        var name = ch ?? named;
        if (name == null) return null;

        var prefix = "";
        if (mods.HasFlag(ModifierKeys.Control)) prefix += "Ctrl+";
        if (mods.HasFlag(ModifierKeys.Alt)) prefix += "Alt+";
        if (shift && named != null) prefix += "Shift+";
        // Ctrl/Alt with a letter: mpv writes the letter lowercase plus "Shift+" if shifted.
        if (ch != null && prefix != "" && key is >= Key.A and <= Key.Z)
            name = (shift ? "Shift+" : "") + name.ToLowerInvariant();
        return prefix + name;
    }

    /// <summary>A friendlier label for a key name ("Shift+LEFT" -> "Shift+←").</summary>
    public static string Display(string key) => key
        .Replace("PGUP", "PgUp").Replace("PGDWN", "PgDn")
        .Replace("LEFT", "←").Replace("RIGHT", "→").Replace("UP", "↑").Replace("DOWN", "↓")
        .Replace("SPACE", "Space").Replace("ESC", "Esc").Replace("ENTER", "Enter")
        .Replace("DEL", "Del").Replace("BS", "Backspace").Replace("HOME", "Home").Replace("END", "End");
}
