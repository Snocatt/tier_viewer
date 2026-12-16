namespace TierViewer;

/// <summary>Folder rating units (image viewer slice 11): pictures one by one, or sub-folders joined into one volume.</summary>
public partial class MainWindow
{
    bool _quietReopen;

    void ChangeUnit(string dir, string? unit)
    {
        if (_library is not { IsStreaming: false } lib) return;
        if (ReaderOpen) CloseReader();
        Stop();
        lib.SetUnit(dir, unit);
        var fresh = Library.Open(lib.Opened.Count > 0 ? lib.Opened : [lib.Root]);
        if (fresh == null) return;
        _quietReopen = true;
        try { UseLibrary(fresh, fresh.Root, play: false); } finally { _quietReopen = false; }
        var name = System.IO.Path.GetFileName(dir);
        Osd(unit switch
        {
            FolderUnits.Images => L.F("unit.doneImages", "{0}: each picture is rated on its own now", name),
            FolderUnits.Merged => L.F("unit.doneMerged", "{0}: read as one volume now", name),
            _ => L.F("unit.doneNormal", "{0}: back to normal volumes", name),
        });
    }
}
