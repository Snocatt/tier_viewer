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
        new("pause", "Play / pause", new[] { "SPACE", "KP0" }),
        new("stop", "Stop (clear the screen)", new[] { "q" }),
        new("panic", "Emergency: stop, mute and minimize", new[] { "b" }),
        new("mute", "Mute on / off", new[] { "m" }),
        new("seek:back", "Seek back (short)", new[] { "LEFT" }),
        new("seek:fwd", "Seek forward (short)", new[] { "RIGHT" }),
        new("seek:back-long", "Seek back (long)", new[] { "Shift+LEFT" }),
        new("seek:fwd-long", "Seek forward (long)", new[] { "Shift+RIGHT" }),
        new("seek:back-huge", "Seek back (very long)", new[] { "RCtrl+LEFT" }),
        new("seek:fwd-huge", "Seek forward (very long)", new[] { "RCtrl+RIGHT" }),
        new("volume:up", "Volume up", new[] { "UP", "KP_ADD" }),
        new("volume:down", "Volume down", new[] { "DOWN", "KP_SUBTRACT" }),
        new("speed:down", "Slower", new[] { "[" }),
        new("speed:up", "Faster", new[] { "]" }),
        new("speed:reset", "Normal speed", new[] { "BS" }),
        new("frame:prev", "Previous frame (pauses)", new[] { "," }),
        new("frame:next", "Next frame (pauses)", new[] { "." }),
        new("chapter:prev", "Previous chapter", new[] { "Shift+PGUP" }),
        new("chapter:next", "Next chapter", new[] { "Shift+PGDWN" }),
        new("audio:next", "Next audio track", new[] { "y" }),
        new("loudnorm", "Even out loudness on / off", new[] { "N" }),
        new("sub:next", "Next subtitle track", new[] { "x" }),
        new("sub:toggle", "Subtitles on / off", new[] { "X" }),
        new("sub:bigger", "Bigger subtitles", new[] { "Z" }),
        new("sub:smaller", "Smaller subtitles", new[] { "z" }),
        new("aspect", "Next aspect ratio", new[] { "A" }),
        new("zoom:in", "Zoom in", new[] { "Ctrl+=" }),
        new("zoom:out", "Zoom out", new[] { "Ctrl+-" }),
        new("zoom:reset", "Reset zoom", new[] { "Ctrl+0" }),
        new("rotate", "Rotate 90°", new[] { "Ctrl+t" }),
        new("contrast:down", "Less contrast", new[] { "Ctrl+1" }),
        new("contrast:up", "More contrast", new[] { "Ctrl+2" }),
        new("brightness:down", "Darker", new[] { "Ctrl+3" }),
        new("brightness:up", "Brighter", new[] { "Ctrl+4" }),
        new("picture:reset", "Reset brightness and contrast", new[] { "Ctrl+5" }),
        new("next", "Next item", new[] { "n", ">", "PGDWN", "KP_ENTER" }),
        new("prev", "Previous item", new[] { "p", "<", "PGUP", "KP_DEC" }),
        new("group:first", "First file of this group", new[] { "HOME" }),
        new("group:last", "Last file of this group", new[] { "END" }),
        new("rate:up", "One tier up", new[] { "Shift+UP" }),
        new("rate:down", "One tier down", new[] { "Shift+DOWN" }),
        new("unrated", "Unrated only on / off (rating advances to the next)", new[] { "U" }),
        new("skim", "Quick skim on / off", new[] { "k" }),
        new("random", "Random mode on / off", new[] { "r" }),
        new("repeat", "Repeat: off / all / group / one file", new[] { "l" }),
        new("fullscreen", "Fullscreen on / off", new[] { "f" }),
        new("exitfs", "Leave fullscreen", new[] { "ESC" }),
        new("rate:clear", "Clear rating", new[] { "0", "`" }),
        new("moment", "Mark a favourite moment (again within 2 s of one: remove it)", new[] { "c", "KP_MULTIPLY" }),
        new("moment:remove", "Remove the nearest favourite moment", new[] { "C" }),
        new("addtag", "Add a tag…", new[] { "t" }),
        new("tagsearch", "Tag search (online database)…", new[] { "e" }),
        new("tierhistory", "Tier history of the file…", new[] { "H" }),
        new("undo", "Undo", new[] { "u" }),
        new("redo", "Redo", new[] { "Ctrl+y" }),
        new("tournament", "Tournament (pick the better of two)…", new[] { "T" }),
        new("history", "Recent changes…", new[] { "Ctrl+h" }),
        new("remove", "Remove from the list (file stays)", new[] { "DEL" }),
        new("trash", "Move the file to the Recycle Bin", new[] { "Shift+DEL" }),
        new("view", "Switch list view (tiers / folders / tags)", new[] { "v" }),
        new("search", "Search the list", new[] { "/" }),
        new("selectall", "Select everything in the list", new[] { "Ctrl+a" }),
        new("filters", "Filters and clean-up menu", new[] { "F" }),
        new("home", "Insight home screen on / off", new[] { "i" }),
        new("collections", "Collections (saved filters)…", new[] { "w" }),
        new("trophy", "Trophy Room: Hall of Fame…", new[] { "O" }),
        new("trophy:tags", "Trophy Room: tags of the week / month…", Array.Empty<string>()),
        new("trophy:moves", "Trophy Room: promotions and demotions…", Array.Empty<string>()),
        new("dashboard", "Dashboard: tiers, favourite tags, clean-up candidates", new[] { "D" }),
        new("tagpick", "Quick tag: the 9 most used tags, then 1-9", new[] { "KP_DIVIDE" }),
        new("import", "Folder names to tags", new[] { "I" }),
        new("reorganize", "Reorganize folders by tags…", new[] { "R" }),
        new("openurl", "Open a YouTube / Dailymotion address…", new[] { "Ctrl+l" }),
        new("paste", "Open the address on the clipboard", new[] { "Ctrl+v" }),
        new("streaming", "Streaming Center…", new[] { "V" }),
        new("reset", "Reset player settings", new[] { "Ctrl+r" }),
        new("prefs", "Preferences…", new[] { "Ctrl+," }),
        new("shortcuts", "Keyboard shortcuts…", new[] { "F1" }),
    };

    /// <summary>All commands, in the order the Preferences window shows them.</summary>
    public static List<Command> All()
    {
        var list = new List<Command>(Fixed);
        int at = Array.FindIndex(Fixed, c => c.Id == "rate:clear");
        list.InsertRange(at, Config.Tiers.Select(t =>
            new Command($"rate:{t.Stars}", t.Extra ? $"Rate {t.Label}" : $"Rate {t.Label} ({t.Stars} stars)",
                t.Key is >= 1 and <= 9 ? new[] { t.Key.ToString(), "KP" + t.Key } : Array.Empty<string>())));
        list.AddRange(Config.TagKeys.Select(k => new Command("tag:" + k.Tag, $"Tag \"{k.Tag}\" on / off", new[] { k.Key })));
        return list;
    }

    public static IReadOnlyList<string> KeysFor(Command c) =>
        Settings.Current.Hotkeys.TryGetValue(c.Id, out var keys) ? keys : c.DefaultKeys;

    /// <summary>The first key of a command for display ("" when it has none or there is no such command).</summary>
    public static string FirstKey(string id) =>
        All().FirstOrDefault(c => c.Id == id) is { } c && KeysFor(c).FirstOrDefault() is { } k ? Display(k) : "";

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
            Key.Oem3 => shift ? "~" : "`",
            Key.Oem2 => shift ? "?" : "/",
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
            >= Key.NumPad0 and <= Key.NumPad9 => "KP" + (key - Key.NumPad0),
            Key.Divide => "KP_DIVIDE", Key.Multiply => "KP_MULTIPLY", Key.Subtract => "KP_SUBTRACT", Key.Add => "KP_ADD",
            Key.Decimal => "KP_DEC",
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

    /// <summary>
    /// Names for a key event, most specific first: right Ctrl ("RCtrl+LEFT") and number-pad keys ("KP1", "KP_ENTER")
    /// have their own names, and fall back to the plain ones ("Ctrl+LEFT", "1", "ENTER") when those aren't bound.
    /// </summary>
    public static List<string> Names(KeyEventArgs e)
    {
        var list = new List<string>();
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        var mods = Keyboard.Modifiers;
        // On a Korean keyboard layout right Ctrl is the Hanja key: held down, it acts as right Ctrl.
        bool hanja = (mods & ModifierKeys.Control) == 0 && HanjaDown();
        if (hanja) mods |= ModifierKeys.Control;
        var name = Name(key, mods);
        if (name == null) return list;
        if (key == Key.Enter && IsExtended(e)) name = name.Replace("ENTER", "KP_ENTER");
        if (hanja) list.Add("R" + name);
        else if (name.StartsWith("Ctrl+") && Keyboard.IsKeyDown(Key.RightCtrl) && !Keyboard.IsKeyDown(Key.LeftCtrl)) list.Add("R" + name);
        list.Add(name);
        var plain = name.Replace("KP_ENTER", "ENTER").Replace("KP_DIVIDE", "/").Replace("KP_MULTIPLY", "*")
                        .Replace("KP_SUBTRACT", "-").Replace("KP_ADD", "+").Replace("KP_DEC", ".");
        if (plain.Contains("KP")) plain = System.Text.RegularExpressions.Regex.Replace(plain, @"KP(\d)", "$1");
        if (plain != name) list.Add(plain);
        return list;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    const int VK_HANJA = 0x19;
    static bool HanjaDown() => Keyboard.IsKeyDown(Key.HanjaMode) || (GetAsyncKeyState(VK_HANJA) & 0x8000) != 0;

    /// <summary>Number-pad Enter is an "extended" key; WPF only exposes that internally.</summary>
    static bool IsExtended(KeyEventArgs e) =>
        typeof(KeyEventArgs).GetProperty("IsExtendedKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.GetValue(e) is true;

    /// <summary>A friendlier label for a key name ("Shift+LEFT" -> "Shift+←").</summary>
    public static string Display(string key) => key
        .Replace("RCtrl+", "Right Ctrl+").Replace("KP_ENTER", "Num Enter").Replace("KP_ADD", "Num +").Replace("KP_SUBTRACT", "Num −")
        .Replace("KP_MULTIPLY", "Num *").Replace("KP_DIVIDE", "Num /").Replace("KP_DEC", "Num .").Replace("KP", "Num ")
        .Replace("PGUP", "PgUp").Replace("PGDWN", "PgDn")
        .Replace("LEFT", "←").Replace("RIGHT", "→").Replace("UP", "↑").Replace("DOWN", "↓")
        .Replace("SPACE", "Space").Replace("ESC", "Esc").Replace("ENTER", "Enter")
        .Replace("DEL", "Del").Replace("BS", "Backspace").Replace("HOME", "Home").Replace("END", "End");
}
