using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TierViewer;

/// <summary>One subtitle line with its timing.</summary>
public sealed class Cue
{
    public TimeSpan Start { get; set; }
    public TimeSpan End { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>Read and write SubRip (.srt) files.</summary>
public static class Srt
{
    static readonly Regex Timing = new(@"(\d+):(\d+):(\d+)[,.](\d+)\s*-->\s*(\d+):(\d+):(\d+)[,.](\d+)");

    public static List<Cue> Read(string path)
    {
        var cues = new List<Cue>();
        var blocks = Regex.Split(File.ReadAllText(path).Replace("\r\n", "\n").Trim('﻿', '\n', ' '), @"\n\s*\n");
        foreach (var block in blocks)
        {
            var lines = block.Split('\n');
            int at = Array.FindIndex(lines, l => Timing.IsMatch(l));
            if (at < 0) continue;
            var m = Timing.Match(lines[at]);
            cues.Add(new Cue
            {
                Start = Time(m, 1), End = Time(m, 5),
                Text = string.Join("\n", lines.Skip(at + 1)).Trim(),
            });
        }
        return cues.Where(c => c.Text != "").ToList();
    }

    static TimeSpan Time(Match m, int g) => new(0,
        int.Parse(m.Groups[g].Value), int.Parse(m.Groups[g + 1].Value), int.Parse(m.Groups[g + 2].Value),
        int.Parse(m.Groups[g + 3].Value.PadRight(3, '0')[..3]));

    public static void Write(string path, IReadOnlyList<Cue> cues)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < cues.Count; i++)
            sb.Append(i + 1).Append('\n')
              .Append(Stamp(cues[i].Start)).Append(" --> ").Append(Stamp(cues[i].End)).Append('\n')
              .Append(cues[i].Text).Append("\n\n");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    static string Stamp(TimeSpan t) =>
        string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}", (int)t.TotalHours, t.Minutes, t.Seconds, t.Milliseconds);

    /// <summary>"clip.mp4" → "clip.ko.srt" beside it (mpv loads it by itself and names the track by the language).</summary>
    public static string PathFor(string video, string lang) =>
        Path.Combine(Path.GetDirectoryName(video) ?? "", Path.GetFileNameWithoutExtension(video) + "." + lang + ".srt");
}

/// <summary>
/// Translates Japanese subtitle lines one by one into one target language (Korean and English are separate
/// runs straight from the Japanese, no pivot language). Lines go to the AI in small numbered batches (driven by the caller, so lines show while the rest is still being made) so each
/// line keeps its own timing; a line that comes back missing, blocked or still Japanese is retried alone, and
/// if that fails too it keeps the Japanese original.
/// </summary>
public static class SubtitleTranslator
{
    public static readonly Dictionary<string, string> Languages = new()
    {
        ["ko"] = "Korean", ["en"] = "English",
    };

    /// <summary>Starts the error of a request that never reached the AI server.</summary>
    public const string Unreachable = "AI not reachable: ";
    public static bool IsUnreachable(string? error) => error != null && error.StartsWith(Unreachable, StringComparison.Ordinal);

    public const int BatchSize = 20;
    const int Context = 3;

    /// <summary>One batch: lines [from, from+count) of <paramref name="source"/>. Returns the translations by
    /// index (lines that failed even alone are left out: they keep the Japanese) and the last error.</summary>
    public static async Task<(Dictionary<int, string> Lines, string? Error)> TranslateBatchAsync(IReadOnlyList<Cue> source,
        int from, int count, string lang, AiClient client, CancellationToken ct)
    {
        var name = Languages.GetValueOrDefault(lang, lang);
        // A line said again word for word in the same batch is translated once and the answer used for all of them.
        var firstOf = new Dictionary<string, int>();
        var twins = new Dictionary<int, int>();
        var ids = new List<int>();
        foreach (var i in Enumerable.Range(from, count))
        {
            var key = Tidy(source[i].Text);
            if (firstOf.TryGetValue(key, out var first)) twins[i] = first;
            else { firstOf[key] = i; ids.Add(i); }
        }
        var got = await Ask(source, ids, name, client, ct);
        var done = new Dictionary<int, string>();
        foreach (var i in ids)
            if (got.Lines.TryGetValue(i, out var t) && Good(t, source[i].Text)) done[i] = t;
        // The AI server did not answer at all (not running, wrong address): don't retry line by line.
        // Any other error (a refusal, "token repeat limit reached" on a line of あああ…) is about these lines:
        // they are tried one by one below, and a line that still fails keeps the Japanese.
        if (done.Count == 0 && IsUnreachable(got.Error)) return (done, got.Error);
        string? error = got.Error;
        foreach (var i in ids.Where(i => !done.ContainsKey(i)).ToList())
        {
            ct.ThrowIfCancellationRequested();
            var one = await Ask(source, new() { i }, name, client, ct);
            if (one.Lines.TryGetValue(i, out var t) && Good(t, source[i].Text)) done[i] = t;
            else error = one.Error ?? error ?? "no usable answer";
            // The server went away in the middle: stop here, the caller goes on from this batch next time.
            if (IsUnreachable(one.Error)) return (new(), one.Error);
        }
        foreach (var (i, first) in twins)
            if (done.TryGetValue(first, out var t)) done[i] = t;
        return (done, error);
    }

    /// <summary>A translation is usable when it is not empty and holds no kana (kana means it stayed Japanese).</summary>
    static bool Good(string text, string original) =>
        !string.IsNullOrWhiteSpace(text) && (!HasKana(text) || !HasKana(original)) && !Ai.LooksBlocked(text);

    static bool HasKana(string s) => s.Any(c => c is >= '぀' and <= 'ヿ');

    static async Task<(Dictionary<int, string> Lines, string? Error)> Ask(IReadOnlyList<Cue> source, List<int> ids,
        string language, AiClient client, CancellationToken ct)
    {
        var system =
            $"You translate Japanese video subtitles into natural spoken {language}. Translate every numbered line on its own: " +
            "keep it as short as the original, keep names, keep the meaning and tone (casual, rude or sexual lines stay as they are), " +
            "and never merge, split, skip or explain lines. Lines under \"context\" are earlier lines for reference only. " +
            "Answer with JSON: {\"lines\":[{\"id\":<number>,\"text\":\"<translation>\"}]} with one entry per numbered line.";
        var user = new StringBuilder();
        int first = ids[0];
        if (first > 0)
        {
            user.Append("context:\n");
            for (int i = Math.Max(0, first - Context); i < first; i++) user.Append(Flat(source[i].Text)).Append('\n');
            user.Append('\n');
        }
        user.Append("lines:\n");
        foreach (var i in ids) user.Append(i).Append(": ").Append(Flat(source[i].Text)).Append('\n');
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["lines"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject { ["id"] = new JsonObject { ["type"] = "integer" }, ["text"] = new JsonObject { ["type"] = "string" } },
                        ["required"] = new JsonArray("id", "text"),
                    },
                },
            },
            ["required"] = new JsonArray("lines"),
        };
        var result = new Dictionary<int, string>();
        AiReply reply;
        try { reply = await client.ChatAsync(system, user.ToString(), schema, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return (result, Unreachable + ex.Message); }
        if (reply.Text == null) return (result, reply.Blocked ? "blocked" : reply.Error);
        if (Ai.ParseJson(reply.Text)?["lines"] is JsonArray arr)
            foreach (var n in arr)
                if (int.TryParse(n?["id"]?.ToString(), out var id) && ids.Contains(id) && n!["text"] is JsonValue v && v.TryGetValue<string>(out var t))
                    result[id] = t.Trim().Replace(" / ", "\n");
        return (result, null);
    }

    static string Flat(string s) => Tidy(s).Replace("\n", " / ");

    static readonly Regex SameLetter = new(@"(\p{L})\1{4,}"), SamePhrase = new(@"(.{2,8}?)\1{3,}"),
        GapInJapanese = new(@"(?<=[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}、。!?!?])[ 　]+(?=[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}])");

    static readonly Regex Filler = new(@"[\s\p{P}\p{S}…]"),
        OnlySounds = new(@"^(?:[あぁいぃうぅえぇおぉんっー〜アァイィウゥエェオォンッ]|は[ぁあっ]|ふ[ぅうっ]|ひ[ぃっ]|ハ[ァアッ]|フ[ゥウッ])+$");
    /// <summary>Real words that are spelled with the same few letters as moans.</summary>
    static readonly HashSet<string> ShortWords = new() { "いい", "いいえ", "いえ", "ええ", "おい", "おおい", "うん", "ううん", "おう", "あう", "いう", "うえ", "あい", "えい", "いいん", "おん" };

    /// <summary>A line with no words in it: a moan, a breath, a held vowel ("ああああ…", "んっ", "はぁはぁ", "♪").
    /// Such lines are not sent to the translation model and are left out of the translated subtitles
    /// (<see cref="Settings.SubtitleSkipSounds"/>); the Japanese file keeps them.</summary>
    public static bool IsSound(string text)
    {
        var bare = Filler.Replace(Tidy(text), "");
        return bare.Length == 0 || (OnlySounds.IsMatch(bare) && !ShortWords.Contains(bare));
    }

    /// <summary>Clean a line Whisper heard: a letter held for a long time ("ああああああああ", often 50 and more) becomes
    /// four of it and "…", a short sound repeated over and over ("はぁはぁはぁはぁはぁ") three times and "…", and stray
    /// blanks inside Japanese words go ("早 く" → "早く"). Long runs made the translation model repeat itself until the
    /// server stopped it ("token repeat limit reached"), which held up every line after them.</summary>
    public static string Tidy(string text)
    {
        text = GapInJapanese.Replace(text, "");
        text = SameLetter.Replace(text, m => new string(m.Groups[1].Value[0], 4) + "…");
        text = SamePhrase.Replace(text, m => m.Groups[1].Value + m.Groups[1].Value + m.Groups[1].Value + "…");
        return text.Replace("……", "…");
    }
}
