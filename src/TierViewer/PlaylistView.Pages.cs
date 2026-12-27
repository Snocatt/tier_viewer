using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TierViewer;

/// <summary>One picture file of a folder volume, as listed under it.</summary>
public sealed record PageFile(string Path, int Number, long Size, DateTime Modified, DateTime Created)
{
    /// <summary>Its text in a list column ("" where a picture has nothing to say).</summary>
    public string Cell(string id) => id switch
    {
        "number" => Number.ToString("00"),
        "name" => System.IO.Path.GetFileName(Path),
        "size" => Size < 1 << 20 ? L.F("list.kb", "{0} KB", Math.Max(1, Size / 1024)) : MediaItem.SizeOf(Size),
        "modified" => PlaylistColumns.Date(Modified),
        "created" => PlaylistColumns.Date(Created),
        "ext" => System.IO.Path.GetExtension(Path).TrimStart('.').ToLowerInvariant(),
        "path" or "tip:path" => Path,
        "tip:created" => Created.ToString("g"),
        _ => "",
    };

    /// <summary>What a list column sorts it by; null where a picture has no value of its own (then reading order stays).</summary>
    public IComparable? SortValue(string id) => id switch
    {
        "number" or "name" or "folder" or "path" => Number, // reading order = by folder, then by name, numbers as numbers
        "size" => Size,
        "modified" => Modified,
        "created" => Created,
        "ext" => Cell("ext"),
        _ => null,
    };
}

/// <summary>
/// The pictures of a folder volume in the list: the arrow on its row (or → / ←) lists them under it, in
/// the order the list is sorted by (the reader itself always turns pages in reading order).
/// A double-click or Enter opens the volume at that picture; the one being shown is marked. The folder stays one item:
/// ratings and tags belong to it, not to its pictures.
/// </summary>
public partial class PlaylistView
{
    readonly HashSet<MediaItem> _pagesOpen = new();
    readonly Dictionary<MediaItem, List<PageFile>> _pageFiles = new();
    (MediaItem Volume, string Path)? _shownPage;

    /// <summary>A picture row was opened (its volume, the file).</summary>
    public event Action<MediaItem, string>? PageRequested;
    /// <summary>Picture files to move to the Recycle Bin.</summary>
    public event Action<IReadOnlyList<string>>? PagesTrashRequested;

    void ForgetPages()
    {
        _pagesOpen.Clear();
        _pageFiles.Clear();
        _shownPage = null;
    }

    static List<PageFile> ToPages(IEnumerable<FileInfo> files) =>
        files.Select((f, i) => new PageFile(f.FullName, i + 1, f.Length, f.LastWriteTime, f.CreationTime)).ToList();

    /// <summary>The pictures in the list's order: the clicked column and its direction, ties in reading order.</summary>
    IEnumerable<PageFile> SortedPages(List<PageFile> pages)
    {
        if (pages.Count == 0 || pages[0].SortValue(_sortKey) == null) return pages;
        return _sortDescending ? pages.OrderByDescending(p => p.SortValue(_sortKey)).ThenBy(p => p.Number)
                               : pages.OrderBy(p => p.SortValue(_sortKey)).ThenBy(p => p.Number);
    }

    /// <summary>An item's row and, for a volume whose pictures are listed, theirs.</summary>
    void AddItemRow(List<Row> rows, Row row)
    {
        rows.Add(row);
        if (!row.PagesOpen || row.Item is not { IsFolder: true } volume) return;
        if (!_pageFiles.TryGetValue(volume, out var pages)) _pageFiles[volume] = pages = ToPages(Volumes.FolderPages(volume.FullPath));
        foreach (var p in SortedPages(pages))
            rows.Add(new Row
            {
                Page = p, Volume = volume, GroupId = row.GroupId, Dim = row.Dim, InSeries = row.InSeries,
                IsShown = _shownPage is { } s && s.Volume == volume && string.Equals(s.Path, p.Path, StringComparison.OrdinalIgnoreCase),
            });
    }

    /// <summary>The pictures of a volume as they are now. True when its listed rows need a <see cref="Rebuild"/>.</summary>
    public bool PagesChanged(MediaItem volume, IEnumerable<FileInfo> files)
    {
        var pages = ToPages(files);
        bool differ = !_pageFiles.TryGetValue(volume, out var old) || !old.SequenceEqual(pages);
        _pageFiles[volume] = pages;
        return differ && _pagesOpen.Contains(volume);
    }

    /// <summary>List the pictures of a folder volume under its row.</summary>
    public void OpenPages(MediaItem volume)
    {
        if (volume.IsFolder && _pagesOpen.Add(volume)) Rebuild();
    }

    void TogglePages(MediaItem volume)
    {
        if (!_pagesOpen.Remove(volume)) _pagesOpen.Add(volume);
        Rebuild();
        if ((List.ItemsSource as List<Row>)?.FirstOrDefault(r => r.Item == volume) is { } row) SelectAndFocus(row);
    }

    /// <summary>The reader shows this picture now: mark its row and keep it in sight.</summary>
    public void MarkPage(MediaItem volume, string path)
    {
        _shownPage = (volume, path);
        if (List.ItemsSource is not List<Row> rows) return;
        Row? shown = null;
        foreach (var r in rows)
        {
            if (r.Page == null) continue;
            r.IsShown = r.Volume == volume && string.Equals(r.Page.Path, path, StringComparison.OrdinalIgnoreCase);
            if (r.IsShown) shown ??= r;
        }
        if (shown == null || List.SelectedItems.Count > 1) return;
        // The selection goes along unless the user picked something else in the list.
        if (List.SelectedItem is Row sel && sel.Item != volume && sel.Volume != volume) return;
        if (List.SelectedItem == shown) return;
        List.SelectedItem = shown;
        List.ScrollIntoView(shown);
    }

    /// <summary>The selected pictures, when the focused list's selection holds nothing else.</summary>
    public List<string> FocusedPages()
    {
        if (!List.IsKeyboardFocusWithin) return new();
        var rows = List.SelectedItems.Cast<Row>().ToList();
        return rows.Count > 0 && rows.All(r => r.Page != null) ? rows.Select(r => r.Page!.Path).Distinct().ToList() : new();
    }

    /// <summary>The focused list has one picture selected, and it is not the one being shown.</summary>
    public bool OtherPagePicked =>
        List.IsKeyboardFocusWithin && List.SelectedItems.Count == 1 && List.SelectedItem is Row { Page: not null, IsShown: false };

    /// <summary>A click on the arrow of a folder volume. True when handled.</summary>
    bool PagesMouseDown(MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not TextBlock { Tag: "fold" } || RowAt(e.OriginalSource) is not { CanOpen: true, Item: { } volume }) return false;
        _press = null;
        TogglePages(volume);
        return true;
    }

    /// <summary>→ / ← on a folder volume lists or hides its pictures; ← on a picture goes to its folder. True when handled.</summary>
    bool PagesKey(Row row, Key key)
    {
        if (row.Page != null)
        {
            if (key == Key.Left && ((List<Row>)List.ItemsSource).FirstOrDefault(r => r.Item == row.Volume && r.GroupId == row.GroupId) is { } line) SelectAndFocus(line);
            return true;
        }
        if (!row.CanOpen || row.PagesOpen == (key == Key.Right)) return false;
        TogglePages(row.Item!);
        return true;
    }

    /// <summary>Right-click menu of a picture row (or several selected ones).</summary>
    void BuildPageMenu(ContextMenu menu, Row row)
    {
        var picked = List.SelectedItems.Cast<Row>().Where(r => r.Page != null).Select(r => r.Page!.Path).Distinct().ToList();
        if (!picked.Contains(row.Page!.Path) || picked.Count < 2) { List.SelectedItem = row; picked = [row.Page.Path]; }
        menu.Items.Add(Title(picked.Count > 1 ? L.F("playlistview.menus.{} files selected", "{0} files selected", picked.Count) : row.Page.Cell("name")));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem(L.T("list.pageOpen", "View this picture"), () => PageRequested?.Invoke(row.Volume!, row.Page.Path), Glyph.Play, "Enter"));
        menu.Items.Add(MenuItem(L.T("list.pagesHide", "Hide the pictures in this folder"), () => TogglePages(row.Volume!), Glyph.Up));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem(picked.Count > 1 ? L.T("playlistview.menus.Copy paths", "Copy paths") : L.T("playlistview.menus.Copy path", "Copy path"), () =>
        {
            try { Clipboard.SetText(string.Join(Environment.NewLine, picked)); } catch { }
        }, Glyph.Copy));
        menu.Items.Add(MenuItem(L.T("playlistview.menus.Show in Explorer", "Show in Explorer"), () =>
            Process.Start("explorer.exe", $"/select,\"{row.Page.Path}\""), Glyph.OpenFolder));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem(L.T("playlistview.menus.Move to the Recycle Bin", "Move to the Recycle Bin"), () => PagesTrashRequested?.Invoke(picked), Glyph.Delete, KeyOf("trash")));
    }
}
