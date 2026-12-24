using System.Reflection;
using System.Text.Json;
using System.Windows.Markup;

namespace TierViewer;

/// <summary>
/// UI text in the chosen language. English is the source: it is written in the code next to each key, so a key
/// missing from a language file (or a missing file) simply shows the English. Language files are flat JSON
/// (key → text) in <c>Lang/&lt;code&gt;.json</c>, embedded in the exe. The language is read once, at the first
/// lookup, from <see cref="Settings.Language"/>; a change applies on the next start.
/// </summary>
/// <remarks>
/// Keys: <c>cmd.&lt;command id&gt;</c> for command names, <c>menu.&lt;id&gt;</c> for a menu's own label of a command,
/// <c>menu.&lt;Text&gt;</c> for menu titles, headings and submenus, and <c>&lt;area&gt;.&lt;what&gt;</c> for the rest
/// (e.g. <c>prefs.language</c>). Text may hold {0} {1} placeholders (string.Format).
/// </remarks>
public static class L
{
    /// <summary>UI languages offered in Preferences: code and name in that language.</summary>
    public static readonly (string Code, string Name)[] Languages = { ("en", "English"), ("ko", "한국어"), ("ja", "日本語") };

    static Dictionary<string, string>? _texts;

    /// <summary>The text for a key, or <paramref name="en"/> when the language has none.</summary>
    public static string T(string key, string en) =>
        Texts.TryGetValue(key, out var t) && t.Length > 0 ? t : en;

    /// <summary>Whether the UI language has its own text for a key.</summary>
    public static bool Has(string key) => Texts.TryGetValue(key, out var t) && t.Length > 0;

    /// <summary>T with string.Format arguments.</summary>
    public static string F(string key, string en, params object?[] args)
    {
        try { return string.Format(T(key, en), args); }
        catch (FormatException) { return string.Format(en, args); } // a broken translation never breaks the UI
    }

    /// <summary>True when the UI language writes dates year first (Korean, Japanese).</summary>
    static bool YearFirst => Settings.Current.Language is "ko" or "ja";

    /// <summary>A date for lists: "Dec 24, 2026", or 2026-12-24 in Korean and Japanese.</summary>
    public static string Date(DateTime t) =>
        YearFirst ? t.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : t.ToString("MMM dd, yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A month for group names: "December 2026", or 2026-12.</summary>
    public static string Month(DateTime t) =>
        YearFirst ? t.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) : t.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A day without the year: "Dec 24", or 12-24.</summary>
    public static string Day(DateTime t) =>
        YearFirst ? t.ToString("MM-dd", System.Globalization.CultureInfo.InvariantCulture) : t.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A command's name (key <c>cmd.&lt;id&gt;</c>).</summary>
    public static string Cmd(string id, string en) => T("cmd." + id, en);

    static Dictionary<string, string> Texts => _texts ??= Load(Settings.Current.Language);

    static Dictionary<string, string> Load(string? code)
    {
        if (string.IsNullOrEmpty(code) || code == "en") return new();
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"TierViewer.Lang.{code}.json");
            if (s == null) return new();
            return JsonSerializer.Deserialize<Dictionary<string, string>>(s, new JsonSerializerOptions
                { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) ?? new();
        }
        catch (Exception) { return new(); } // a bad file means English, never a crash
    }
}

/// <summary>XAML: <c>Text="{local:T key, En='English text'}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) => Key = key;
    public string Key { get; set; } = "";
    public string En { get; set; } = "";
    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Key, En);
}
