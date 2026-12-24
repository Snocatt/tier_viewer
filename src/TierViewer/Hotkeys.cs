using System.Windows.Input;

namespace TierViewer;

/// <summary>
/// Shortcut commands and their keys. Keys use mpv's names ("f", "R", "Ctrl+r", "Shift+LEFT", "SPACE"),
/// so one name binds both inside the video (mpv) and in the rest of the window (WPF).
/// </summary>
public static class Hotkeys
{
    /// <summary>One command: its id, its name in Preferences and the shortcut list, its menu group (one of
    /// <see cref="MainWindow.Groups"/>), default keys, what it does, whether it needs a file, and its on/off state.</summary>
    /// <remarks>En is the English name; Name is the name in the UI language (key cmd.&lt;id&gt;, see <see cref="L"/>).</remarks>
    public sealed record Command(string Id, string En, string Group, string[] DefaultKeys,
        Action<MainWindow, MediaItem?>? Run = null, bool NeedsItem = false, Func<MainWindow, bool>? On = null)
    {
        public string Name => L.Cmd(Id, En);
    }

    /// <summary>All commands, in the order the Preferences window shows them.</summary>
    public static List<Command> All()
    {
        var list = new List<Command>(MainWindow.CommandTable);
        int at = list.FindIndex(c => c.Id == "rate:clear");
        list.InsertRange(at, Config.Tiers.Select(t =>
            new Command($"rate:{t.Stars}", t.Extra ? L.F("cmd.rate:extra", "Rate {0}", t.Label) : L.F("cmd.rate:n", "Rate {0} ({1} stars)", t.Label, t.Stars), MainWindow.Groups.Rate,
                t.Key is >= 1 and <= 9 ? new[] { t.Key.ToString(), "KP" + t.Key } : Array.Empty<string>())));
        list.AddRange(Config.TagKeys.Select(k => new Command("tag:" + k.Tag, L.F("cmd.tag:n", "Tag \"{0}\" on / off", k.Tag), MainWindow.Groups.Tag,
            k.Key == Config.NoKey ? Array.Empty<string>() : new[] { k.Key })));
        return list;
    }

    public static IReadOnlyList<string> KeysFor(Command c) =>
        Settings.Current.Hotkeys.TryGetValue(c.Id, out var keys) ? keys : c.DefaultKeys;

    /// <summary>The first key of a command for display ("" when it has none or there is no such command).</summary>
    public static string FirstKey(string id) =>
        All().FirstOrDefault(c => c.Id == id) is { } c && KeysFor(c).FirstOrDefault() is { } k ? Display(k) : "";

    /// <summary>Key -> command id, from the defaults and the user's changes.</summary>
    /// <remarks>Viewer commands are left out: their keys are a second layer, used while the comic reader is open
    /// (<see cref="Map(bool)"/> with viewer true), so they may reuse video keys.</remarks>
    public static Dictionary<string, string> Map(bool viewer = false)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in All().Where(c => (c.Group == MainWindow.Groups.Viewer) == viewer))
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

    /// <summary>A letter key the way a keyboard shows it: "t" -> "T", "T" -> "Shift+T", "Ctrl+l" -> "Ctrl+L".</summary>
    static string Letter(string key)
    {
        if (key.Length == 0 || !char.IsLetter(key[^1]) || (key.Length > 1 && key[^2] != '+')) return key;
        string mods = key[..^1];
        char c = key[^1];
        return char.IsUpper(c) && !mods.Contains("Shift+") ? mods + "Shift+" + c : mods + char.ToUpperInvariant(c);
    }

    /// <summary>A friendlier label for a key name ("Shift+LEFT" -> "Shift+←").</summary>
    public static string Display(string key) => Letter(key)
        .Replace("RCtrl+", "Right Ctrl+").Replace("KP_ENTER", "Num Enter").Replace("KP_ADD", "Num +").Replace("KP_SUBTRACT", "Num −")
        .Replace("KP_MULTIPLY", "Num *").Replace("KP_DIVIDE", "Num /").Replace("KP_DEC", "Num .").Replace("KP", "Num ")
        .Replace("PGUP", "PgUp").Replace("PGDWN", "PgDn")
        .Replace("LEFT", "←").Replace("RIGHT", "→").Replace("UP", "↑").Replace("DOWN", "↓")
        .Replace("SPACE", "Space").Replace("ESC", "Esc").Replace("ENTER", "Enter")
        .Replace("DEL", "Del").Replace("BS", "Backspace").Replace("HOME", "Home").Replace("END", "End");
}
