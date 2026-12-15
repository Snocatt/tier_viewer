using System.Text.Json.Nodes;

namespace TierViewer;

/// <summary>
/// AI half of the tag clean-up: asks the "tags" AI provider which tags mean the same thing although they are
/// spelled differently (translations between Korean, Japanese and English, abbreviations, romanizations,
/// synonyms). Its answers become extra <see cref="TagClusters.Cluster"/>s, offered unticked; nothing is merged
/// without the user. Pairs marked "Not the same" are never offered.
/// </summary>
public static class TagCleanupAi
{
    /// <summary>Tags per question; num_ctx is 8192 for Ollama, and the answer needs room too.</summary>
    const int BatchSize = 200;

    public sealed record Result(List<TagClusters.Cluster> Clusters, int Blocked, int Failed, string? Error);

    public static async Task<Result> FindAsync(Library library, AiClient client, IEnumerable<TagClusters.Cluster> already,
        Action<int, int> progress, CancellationToken ct)
    {
        var counts = library.TagCounts();
        var global = library.GlobalTagCounts();
        var byLower = counts.GroupBy(c => TagDb.AsciiLower(c.Tag)).ToDictionary(g => g.Key, g => g.First());
        int Total(string t) => Math.Max(global.GetValueOrDefault(TagDb.AsciiLower(t)), byLower.GetValueOrDefault(TagDb.AsciiLower(t)).Count);

        // Tags already together in a rule-based group don't need a second group.
        var groupOf = new Dictionary<string, int>(StringComparer.Ordinal);
        int gi = 0;
        foreach (var c in already)
        {
            gi++;
            groupOf[TagDb.AsciiLower(c.Target)] = gi;
            foreach (var o in c.Others) groupOf[TagDb.AsciiLower(o.Tag)] = gi;
        }

        // Most used first, so the tags that matter are in the first questions.
        var tags = counts.OrderByDescending(c => c.Count).Select(c => c.Tag).ToList();
        var found = new List<List<string>>();
        int blocked = 0, failed = 0;
        string? error = null;
        for (int i = 0; i < tags.Count; i += BatchSize)
        {
            ct.ThrowIfCancellationRequested();
            var batch = tags.Skip(i).Take(BatchSize).ToList();
            progress(i, tags.Count);
            AiReply reply;
            try { reply = await client.ChatAsync(System, string.Join("\n", batch), Schema, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { reply = new AiReply(null, Error: ex.Message); }
            if (!reply.Ok)
            {
                if (reply.Blocked) blocked++; else { failed++; error = reply.Error; }
                continue;
            }
            if (Ai.ParseJson(reply.Text)?["groups"] is not JsonArray groups)
            {
                if (Ai.LooksBlocked(reply.Text)) blocked++; else { failed++; error = L.T("tagcleanup.ai.badAnswer", "The answer was not in the expected form."); }
                continue;
            }
            foreach (var g in groups)
            {
                if (g?["tags"] is not JsonArray arr) continue;
                // Only real tags, each once; the AI sometimes invents or retypes one.
                var real = arr.Select(t => t?.ToString().Trim().TrimStart('#') ?? "")
                    .Select(t => byLower.TryGetValue(TagDb.AsciiLower(t), out var c) ? c.Tag : null)
                    .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (real.Count > 1) found.Add(real);
            }
        }
        progress(tags.Count, tags.Count);

        var clusters = new List<TagClusters.Cluster>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in found)
        {
            // Drop a tag the user said is not the same as another one here, and tags already offered.
            var keep = new List<string>();
            foreach (var t in group.OrderByDescending(Total))
                if (!used.Contains(TagDb.AsciiLower(t)) && keep.All(k => !TagClusters.IsIgnored(k, t))) keep.Add(t);
            if (keep.Count < 2) continue;
            var ids = keep.Select(t => groupOf.GetValueOrDefault(TagDb.AsciiLower(t))).ToList();
            if (ids[0] != 0 && ids.All(x => x == ids[0])) continue;
            foreach (var t in keep) used.Add(TagDb.AsciiLower(t));
            clusters.Add(new TagClusters.Cluster(keep[0], Total(keep[0]),
                keep.Skip(1).Select(t => new TagClusters.Member(t, Total(t), library.TagCount(t), TagClusters.Why.Ai)).ToList()));
        }
        return new Result(clusters, blocked, failed, error);
    }

    const string System =
        "You tidy the tags of a personal video library (some content is adult; handle it plainly). " +
        "The input is one tag per line. Find tags that mean the same thing but are written differently: " +
        "translations between Korean, Japanese and English (e.g. 액션 / アクション / action), abbreviations (e.g. bj / blowjob), " +
        "romanizations (e.g. 東京 / tokyo), and true synonyms. " +
        "Do not group tags that are only related, a part of each other, or one more specific than the other " +
        "(e.g. not cat / animal, not red_dress / dress, not japan / tokyo). " +
        "Every tag in a group must be copied exactly as written in the input. Leave out tags with no match. " +
        "Answer with the groups only; an empty list is fine.";

    static readonly JsonObject Schema = new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["groups"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["tags"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                    },
                    ["required"] = new JsonArray("tags"),
                },
            },
        },
        ["required"] = new JsonArray("groups"),
    };
}
