using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>Reader page actions (image viewer slice 11): right-click menu, copy the picture, show it in Explorer,
/// use it as the volume's cover.</summary>
public partial class MainWindow
{
    static readonly string[] ReaderMenuLayout =
    {
        "@rate", "addtag=Add tag…", "-",
        "view:copy=Copy the page", "view:savepage=Save the page as a file…", "view:copypath=Copy the path", "view:cover=Use the page as the cover", "-",
        "Rotate and zoom>", "view:rotate=Rotate 90° right", "view:rotateleft=Rotate 90° left", "view:mirror=Mirror", "-",
        "view:actual=Original size", "view:zoomfit=Zoom: fit", "view:zoomin=Zoom in", "view:zoomout=Zoom out", "<",
        "View>", "view:layout=1 page / 2 pages / vertical scroll", "view:direction=Right to left", "view:fit=Next fit mode",
        "view:background=Next background colour", "view:select=Select tool", "view:clickturn=Click to turn pages", "<", "-",
        "view:slideshow", "skim", "view:grid", "view:goto", "-",
        "view:explorer=Show in Explorer", "view:openwith=Open with…", "view:trashpage=Move the page to the Recycle Bin", "view:info=Image information", "-",
        "view:fullscreen",
    };

    void ShowReaderMenu()
    {
        if (!ReaderOpen || _reader == null) return;
        var cm = new ContextMenu { PlacementTarget = _reader, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        FillMenu(cm.Items, ReaderMenuLayout);
        cm.IsOpen = true;
    }

    /// <summary>The bytes of a page (archive entry or file), or null.</summary>
    byte[]? PageBytes(int index)
    {
        if (index < 0 || index >= _pages.Count) return null;
        try { return _book != null ? _book.Read(index) : File.ReadAllBytes(_pages[index]); }
        catch (Exception) { return null; }
    }

    /// <summary>Ctrl+C: the page's picture at its full size; a page that is a file goes along as the file too.</summary>
    async void CopyPage()
    {
        if (!ReaderReady || _pages.Count == 0) return;
        int page = _page;
        var name = Path.GetFileName(_pages[page]);
        var picture = await Task.Run(() => PageBytes(page) is { } b ? PageDecoder.Decode(b, name, 20000, 20000) : null);
        if (picture == null) { Osd(L.T("viewer.copyFailed", "Could not copy this page")); return; }
        try
        {
            var data = new DataObject();
            data.SetImage(picture);
            if (_book == null && File.Exists(_pages[page]))
                data.SetFileDropList(new System.Collections.Specialized.StringCollection { _pages[page] });
            Clipboard.SetDataObject(data, true);
            Osd(L.F("viewer.copied", "Copied page {0}", page + 1));
        }
        catch (Exception) { Osd(L.T("viewer.copyFailed", "Could not copy this page")); }
    }

    void ShowPageInExplorer()
    {
        if (!ReaderOpen || _readItem == null) return;
        // A page inside an archive: the archive itself.
        var target = _book == null && _page < _pages.Count ? _pages[_page] : _readItem.FullPath;
        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{target}\"");
    }

    void UsePageAsCover()
    {
        if (!ReaderReady || _readItem is not { } item || _library == null || _pages.Count == 0) return;
        if (item.IsPicture) return;
        _library.SetCover(item, _page);
        Osd(_page == 0 ? L.T("viewer.coverFirst", "The cover is the first page again")
            : L.F("viewer.coverSet", "Page {0} is the cover now", _page + 1));
    }
}
