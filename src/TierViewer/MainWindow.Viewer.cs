namespace TierViewer;

/// <summary>Comic volumes in the main window. The reader itself comes next (docs/image-viewer, slice 2); until then
/// a volume becomes the current item (so rating and tag keys act on it) and the video stops.</summary>
public partial class MainWindow
{
    void ShowVolume(MediaItem item)
    {
        Stop(); // a playing video stops; shows the home screen
        _current = item;
        _stopped = true;
        if (!_homeVisible) ShowHome(true);
        Playlist.ShowCurrent(item);
        Title = PlayingTitle(item);
        UpdateInfo();
        Osd(item.Pages is { } p
            ? L.F("viewer.notYet", "Comic volume, {0} pages. The reader comes in a later update", p)
            : L.T("viewer.notYetNoPages", "Comic volume. The reader comes in a later update"));
    }
}
