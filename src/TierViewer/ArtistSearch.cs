using System.Windows.Controls;

namespace TierViewer;

/// <summary>
/// "Find the artist online": opens a site's own artist / people search in the browser for an artist or circle tag of a
/// volume or series. Nothing is fetched by the app. Adult sites are listed only when adult sources are turned on
/// (Preferences › Tags), and the menu itself has a neutral name.
/// </summary>
public static class ArtistSearch
{
    sealed record Site(string Label, string Url, bool Adult, bool Lower = false);

    // {0} = the name, URL-encoded. Each address is the site's own search page.
    static readonly Site[] Sites =
    {
        new("AniList", "https://anilist.co/search/staff?search={0}", false),
        new("MyAnimeList", "https://myanimelist.net/people.php?q={0}", false),
        new("pixiv", "https://www.pixiv.net/en/tags/{0}", false),
        new("X (Twitter)", "https://x.com/search?q={0}&f=user", false),
        new("E-Hentai", "https://e-hentai.org/?f_search=artist%3A%22{0}%24%22", true, Lower: true),
        new("nhentai", "https://nhentai.net/search/?q=artist%3A%22{0}%22", true, Lower: true),
        new("hitomi.la", "https://hitomi.la/artist/{0}-all.html", true, Lower: true),
        new("Danbooru", "https://danbooru.donmai.us/artists?search%5Bany_name_matches%5D={0}", true, Lower: true),
    };

    /// <summary>Artist and circle names among the tags (category Artist / Circle, or an "artist:" prefix), cleaned for searching.</summary>
    public static List<string> Names(IEnumerable<string> tags) =>
        tags.Select(t =>
            {
                var cat = TagStyle.CategoryOf(t);
                bool artist = string.Equals(cat, "Artist", StringComparison.OrdinalIgnoreCase) || string.Equals(cat, "Circle", StringComparison.OrdinalIgnoreCase);
                if (t.StartsWith("artist:", StringComparison.OrdinalIgnoreCase)) { artist = true; t = t[7..]; }
                return artist ? t.Replace('_', ' ').Trim() : "";
            })
            .Where(n => n != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The "Find the artist online" submenu, or null when there is no artist tag.</summary>
    public static MenuItem? Menu(IEnumerable<string> tags)
    {
        var names = Names(tags);
        if (names.Count == 0) return null;
        var menu = new MenuItem { Header = L.T("artist.find", "Find the artist online") };
        bool adult = Settings.Current.ShowAdultSources;
        foreach (var name in names.Take(6))
        {
            var parent = names.Count == 1 ? menu : new MenuItem { Header = name };
            foreach (var site in Sites.Where(s => adult || !s.Adult))
                parent.Items.Add(Menus.Item(L.F("artist.on", "{0} on {1}", name, site.Label), () => Open(site, name)));
            if (parent != menu) menu.Items.Add(parent);
        }
        return menu;
    }

    static void Open(Site site, string name)
    {
        var q = Uri.EscapeDataString(site.Lower ? name.ToLowerInvariant() : name);
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(string.Format(site.Url, q)) { UseShellExecute = true }); }
        catch (Exception) { }
    }
}
