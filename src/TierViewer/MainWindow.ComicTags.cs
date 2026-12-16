using System.Windows;

namespace TierViewer;

/// <summary>Tags from comic names and info files (image viewer slice 10): e on a volume, the Tag menu for all, and a one-time offer on opening.</summary>
public partial class MainWindow
{
    /// <summary>e on a volume, first step: what its name and info files say is added at once (no guessing involved).</summary>
    async Task ReadComicTags(MediaItem item)
    {
        if (_library is not { } lib) return;
        var plan = await Task.Run(() => lib.PlanComicTags(new[] { item }));
        if (_library != lib) return;
        if (plan.Count == 0) { Osd(L.T("comictags.none", "Nothing new in its name or info files")); return; }
        lib.ApplyComicTags(plan, L.T("comictags.oneWhat", "Tags from the name and info files"));
        Osd(L.F("comictags.one", "Tags from the name and info files: {0}",
            string.Join(", ", plan.Volumes.SelectMany(v => v.Tags).Concat(plan.Series.SelectMany(s => s.Tags)).Select(f => f.Tag).Distinct())));
    }

    /// <summary>Every volume in the list: preview, then add (Tag menu, and once when a library with comics opens).</summary>
    async void OfferComicTags(bool auto)
    {
        if (_library is not { } lib) return;
        var vols = lib.Items.Where(i => i.IsVolume).ToList();
        if (vols.Count == 0) { if (!auto) Osd(L.T("comictags.noVolumes", "No comics in this list")); return; }
        if (auto) lib.ComicTagsOffered = true;
        var plan = await Task.Run(() => lib.PlanComicTags(vols));
        if (_library != lib) return;
        if (plan.Count == 0) { if (!auto) Osd(L.T("comictags.nothing", "No new tags in the comic names or info files")); return; }
        string Line(string name, List<ComicTags.Found> tags) =>
            $"{name}:  " + string.Join(", ", tags.Select(f => f.Category != null ? $"{f.Tag} ({f.Category})" : f.Tag));
        var lines = plan.Series.Select(s => Line("▸ " + s.Node.Path, s.Tags)).Concat(plan.Volumes.Select(v => Line(v.Item.Name, v.Tags))).ToList();
        var preview = string.Join("\n", lines.Take(18)) + (lines.Count > 18 ? "\n" + L.F("comictags.more", "… and {0} more", lines.Count - 18) : "");
        var text = L.F("comictags.ask", "The comic names and info files carry {0} tags not added yet:\n\n{1}\n\nAdd them? Series folder tags go to the series (its volumes inherit them). U undoes the volume tags.",
            plan.Count, preview);
        if (MessageBox.Show(this, text, L.T("comictags.title", "Tags from comic names"), MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            lib.ApplyComicTags(plan, L.T("comictags.allWhat", "Tags from comic names"));
    }

    /// <summary>e on a volume: its name and info files first (added at once), then the online search for what is still missing.</summary>
    async void ComicTagSearch(MediaItem item)
    {
        await ReadComicTags(item);
        if (_current != item) return;
        LookUpTags(item, 0, 0, null);
    }
}
