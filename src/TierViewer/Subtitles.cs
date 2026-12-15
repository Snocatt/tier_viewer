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
/// runs straight from the Japanese, no pivot language). Lines go to the AI in small numbered batches so each
/// line keeps its own timing; a line that comes back missing, blocked or still Japanese is retried alone, and
/// if that fails too it keeps the Japanese original.
/// </summary>
public static class SubtitleTranslator
{
    public static readonly Dictionary<string, string> Languages = new()
    {
        ["ko"] = "Korean", ["en"] = "English",
    };

    const int BatchSize = 20, Context = 3;

    public sealed record Result(List<Cue> Cues, int Kept, string? Error);

    public static async Task<Result> TranslateAsync(IReadOnlyList<Cue> source, string lang, AiClient client,
        IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        var name = Languages.GetValueOrDefault(lang, lang);
        var output = source.Select(c => new Cue { Start = c.Start, End = c.End, Text = c.Text }).ToList();
        var failed = new List<int>();
        string? lastError = null;
        int okLines = 0;
        for (int start = 0; start < source.Count; start += BatchSize)
        {
            ct.ThrowIfCancellationRequested();
            var ids = Enumerable.Range(start, Math.Min(BatchSize, source.Count - start)).ToList();
            var got = await Ask(source, ids, name, client, ct);
            if (got.Error != null) lastError = got.Error;
            foreach (var i in ids)
                if (got.Lines.TryGetValue(i, out var t) && Good(t, source[i].Text)) { output[i].Text = t; okLines++; }
                else failed.Add(i);
            progress?.Report((start + ids.Count, source.Count));
            // Nothing at all came back from the first batch: the AI is not reachable, stop early.
            if (start == 0 && okLines == 0 && got.Error != null) return new Result(output, source.Count, got.Error);
        }
        int kept = 0;
        foreach (var i in failed)
        {
            ct.ThrowIfCancellationRequested();
            var got = await Ask(source, new() { i }, name, client, ct);
            if (got.Lines.TryGetValue(i, out var t) && Good(t, source[i].Text)) output[i].Text = t;
            else kept++;
        }
        return new Result(output, kept, kept > 0 ? lastError : null);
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
        catch (Exception ex) { return (result, ex.Message); }
        if (reply.Text == null) return (result, reply.Blocked ? "blocked" : reply.Error);
        if (Ai.ParseJson(reply.Text)?["lines"] is JsonArray arr)
            foreach (var n in arr)
                if (int.TryParse(n?["id"]?.ToString(), out var id) && ids.Contains(id) && n!["text"] is JsonValue v && v.TryGetValue<string>(out var t))
                    result[id] = t.Trim().Replace(" / ", "\n");
        return (result, null);
    }

    static string Flat(string s) => s.Replace("\n", " / ");
}
