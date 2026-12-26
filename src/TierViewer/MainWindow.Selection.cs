using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TierViewer;

/// <summary>Image viewer basics: click-to-turn as an option, dragging out a part of a page (copy, save, use as the
/// cover, zoom to it), and page file actions (save, copy path, open with, Recycle Bin, information).</summary>
public partial class MainWindow
{
    void InitSelection()
    {
        _reader!.Selected += () => _reader.SetSelectionActions(new (string, string, Action)[]
        {
            (L.T("viewer.sel.copy", "Copy"), L.T("viewer.sel.copyTip", "Copy this part to the clipboard (Ctrl+C)"), CopySelection),
            (L.T("viewer.sel.save", "Save…"), L.T("viewer.sel.saveTip", "Save this part as a picture file"), SaveSelection),
            (L.T("viewer.sel.cover", "Use as cover"), L.T("viewer.sel.coverTip", "Use this part of the page as the volume's cover"), SelectionAsCover),
            (L.T("viewer.sel.zoom", "Zoom to it"), L.T("viewer.sel.zoomTip", "Enlarge this part to fill the window"), ZoomToSelection),
        });
    }

    /// <summary>The page a picture slot on the screen shows (paged: screen order, right to left reversed).</summary>
    int PageOfSlot(int slot)
    {
        if (Strip) return slot;
        var (first, count) = _shownSpread;
        if (first < 0) return _page;
        return Math.Clamp(Rtl ? first + count - 1 - slot : first + slot, 0, Math.Max(0, _pages.Count - 1));
    }

    /// <summary>The selected part at the page's full size, with its page; null when nothing is selected.</summary>
    async Task<(BitmapSource Picture, int Page, Rect Part)?> CutSelection()
    {
        if (!ReaderReady || _reader?.SelectionOnPage() is not { } sel) return null;
        int page = PageOfSlot(sel.Slot);
        var name = Path.GetFileName(_pages[page]);
        var cut = await Task.Run(() =>
        {
            var full = PageBytes(page) is { } b ? PageDecoder.Decode(b, name, 20000, 20000) : null;
            return full == null ? null : VolumeThumbs.Crop(full, sel.Part);
        });
        return cut == null ? null : (cut, page, sel.Part);
    }

    async void CopySelection()
    {
        if (await CutSelection() is not { } cut) { Osd(L.T("viewer.copyFailed", "Could not copy this page")); return; }
        try
        {
            Clipboard.SetImage(cut.Picture);
            Osd(L.F("viewer.sel.copied", "Copied a part of page {0} ({1}×{2})", cut.Page + 1, cut.Picture.PixelWidth, cut.Picture.PixelHeight));
            _reader?.ClearSelection();
        }
        catch (Exception) { Osd(L.T("viewer.copyFailed", "Could not copy this page")); }
    }

    async void SaveSelection()
    {
        if (await CutSelection() is not { } cut) { Osd(L.T("viewer.sel.saveFailed", "Could not save the picture")); return; }
        var stem = Path.GetFileNameWithoutExtension(_pages[cut.Page]);
        var file = AskSavePath(stem + "-part.png", ".png");
        if (file == null) return;
        try
        {
            BitmapEncoder encoder = Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg"
                ? new JpegBitmapEncoder { QualityLevel = 95 } : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(cut.Picture));
            using (var stream = File.Create(file)) encoder.Save(stream);
            Osd(L.F("viewer.saved", "Saved {0}", Path.GetFileName(file)));
            _reader?.ClearSelection();
        }
        catch (Exception) { Osd(L.T("viewer.sel.saveFailed", "Could not save the picture")); }
    }

    void SelectionAsCover()
    {
        if (!ReaderReady || _readItem is not { } item || _library == null || _reader?.SelectionOnPage() is not { } sel) return;
        if (item.IsPicture) { Osd(L.T("viewer.sel.noCover", "A single picture has no cover to set")); return; }
        int page = PageOfSlot(sel.Slot);
        _library.SetCover(item, page, VolumeThumbs.FormatCrop(sel.Part));
        Osd(L.F("viewer.sel.coverSet", "The cover is now a part of page {0}", page + 1));
        _reader.ClearSelection();
    }

    void ZoomToSelection()
    {
        if (!ReaderReady || _reader?.SelectionZoom() is not { } z) return;
        _reader.ClearSelection();
        ZoomTo(z.Zoom, z.Middle);
        _reader.CenterOn(z.Middle);
    }

    /// <summary>With a part selected: Esc takes the selection away, Ctrl+C copies the part (not the whole page).</summary>
    bool SelectionKey(System.Windows.Input.KeyEventArgs e)
    {
        if (!ReaderOpen || _reader is not { HasSelection: true }) return false;
        if (e.Key == System.Windows.Input.Key.Escape) { _reader.ClearSelection(); e.Handled = true; return true; }
        if (e.Key == System.Windows.Input.Key.C && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        { CopySelection(); e.Handled = true; return true; }
        return false;
    }

    void ToggleSelectTool()
    {
        if (_reader == null) return;
        _reader.SelectTool = !_reader.SelectTool;
        Osd(_reader.SelectTool ? L.T("viewer.selectOn", "Select tool: drag to select a part of the page")
            : L.T("viewer.selectOff", "Select tool off: drag moves a zoomed page (Shift+drag selects)"));
    }

    void ToggleClickTurn()
    {
        Settings.Current.ReaderClickTurn = !Settings.Current.ReaderClickTurn;
        Settings.Current.Save();
        Osd(Settings.Current.ReaderClickTurn ? L.T("viewer.clickTurnOn", "A click on the left / right half turns the page")
            : L.T("viewer.clickTurnOff", "Clicks don't turn pages"));
    }

    /// <summary>The page shown as one size: original pixels (fit "original", no zoom), or back to fit page.</summary>
    void ToggleActualSize()
    {
        if (!ReaderReady || Strip) return;
        var target = Fit == ReaderFit.Original && _reader!.Zoom == 1 ? ReaderFit.Whole : ReaderFit.Original;
        _reader!.ResetZoom();
        _view.Fit = target;
        ViewChanged(v => v.Fit = _view.Fit);
    }

    // ---------------- page files ----------------

    string? AskSavePath(string name, string ext)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = name, DefaultExt = ext,
            Filter = ext == ".png"
                ? L.T("viewer.filterPng", "PNG picture|*.png|JPEG picture|*.jpg")
                : L.F("viewer.filterSame", "{0} file|*{0}|All files|*.*", ext),
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    /// <summary>Save this page's file as it is (a page in an archive comes out of it unchanged).</summary>
    void SavePage()
    {
        if (!ReaderReady || _pages.Count == 0) return;
        int page = _page;
        var name = Path.GetFileName(_pages[page]);
        var file = AskSavePath(name, Path.GetExtension(name).ToLowerInvariant());
        if (file == null) return;
        try
        {
            if (PageBytes(page) is not { } bytes) throw new IOException();
            File.WriteAllBytes(file, bytes);
            Osd(L.F("viewer.saved", "Saved {0}", Path.GetFileName(file)));
        }
        catch (Exception) { Osd(L.T("viewer.sel.saveFailed", "Could not save the picture")); }
    }

    /// <summary>The page's file path; a page in an archive gives the archive's path.</summary>
    void CopyPagePath()
    {
        if (!ReaderOpen || _readItem == null) return;
        var path = _book == null && _page < _pages.Count ? _pages[_page] : _readItem.FullPath;
        try { Clipboard.SetText(path); Osd(L.F("viewer.pathCopied", "Copied: {0}", path)); }
        catch (Exception) { }
    }

    /// <summary>Windows' "Open with" for the page; a page in an archive is first copied out to a temporary file.</summary>
    void OpenPageWith()
    {
        if (!ReaderReady || _pages.Count == 0) return;
        var path = _pages[_page];
        try
        {
            if (_book != null)
            {
                var dir = Path.Combine(Path.GetTempPath(), "TierPlayer", "pages");
                Directory.CreateDirectory(dir);
                var temp = Path.Combine(dir, Path.GetFileName(path));
                File.WriteAllBytes(temp, PageBytes(_page) ?? throw new IOException());
                path = temp;
            }
            System.Diagnostics.Process.Start("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {path}");
        }
        catch (Exception) { Osd(L.T("viewer.openWithFailed", "Could not open this page in another program")); }
    }

    /// <summary>Send this page's file to the Recycle Bin (pages of a folder only; archives are left whole).</summary>
    void TrashPage()
    {
        if (!ReaderReady || _pages.Count == 0 || _readItem == null) return;
        if (_book != null || _readItem.IsPicture || !File.Exists(_pages[_page]))
        {
            Osd(L.T("viewer.trashPageNo", "Only a page of a picture folder can go to the Recycle Bin"));
            return;
        }
        if (_pages.Count <= 1) { Osd(L.T("viewer.trashPageLast", "This is the only page: delete the whole volume instead (Del)")); return; }
        var file = _pages[_page];
        var ask = MessageBox.Show(this, L.F("viewer.trashPageAsk", "Move page {0} ({1}) to the Recycle Bin?", _page + 1, Path.GetFileName(file)),
            AppInfo.Name, MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (ask != MessageBoxResult.OK) return;
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception) { Osd(L.T("viewer.trashPageFailed", "Could not move the page to the Recycle Bin")); return; }
        Osd(L.F("viewer.trashPageDone", "Page {0} went to the Recycle Bin", _page + 1));
        // Open the volume again at the same place: page list, sizes and pairs are all read anew.
        _openAtFile = _page + 1 < _pages.Count ? _pages[_page + 1] : _pages[_page - 1];
        ShowVolume(_readItem);
    }

    /// <summary>Send picture files of folder volumes to the Recycle Bin (picture rows of the list). The live folder
    /// update (MainWindow.Live.cs) then takes them out of the list and of the open volume.</summary>
    void TrashPages(IReadOnlyList<string> files)
    {
        files = files.Where(File.Exists).ToList();
        if (files.Count == 0) return;
        var ask = files.Count == 1
            ? L.F("list.pageTrashAsk", "Move {0} to the Recycle Bin?", Path.GetFileName(files[0]))
            : L.F("list.pagesTrashAsk", "Move {0} pictures to the Recycle Bin?", files.Count);
        if (MessageBox.Show(this, ask, AppInfo.Name, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        int done = 0;
        foreach (var file in files)
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                done++;
            }
            catch (Exception) { }
        Osd(done == files.Count ? L.F("list.pagesTrashDone", "Moved to the Recycle Bin: {0}", done)
            : L.F("list.pagesTrashSome", "Moved to the Recycle Bin: {0} of {1}", done, files.Count));
    }

    void ShowPageInfo()
    {
        if (!ReaderReady || _pages.Count == 0 || _readItem == null) return;
        var path = _pages[_page];
        var (w, h) = _page < _sizes.Length ? _sizes[_page] : (0, 0);
        var data = PageBytes(_page);
        long bytes = _book == null && File.Exists(path) ? new FileInfo(path).Length : data?.LongLength ?? 0;
        var (photo, where) = data != null ? PhotoInfo.Read(data) : (new List<string>(), null);
        var lines = new List<string>
        {
            L.F("viewer.info.page", "Page {0} / {1}", _page + 1, _pages.Count),
            L.F("viewer.info.name", "File: {0}", Path.GetFileName(path)),
            w > 0 ? L.F("viewer.info.size", "Size: {0} × {1} pixels", w, h) : L.T("viewer.info.sizeUnknown", "Size: not known yet"),
            L.F("viewer.info.bytes", "File size: {0:N0} KB", Math.Max(1, bytes / 1024)),
            L.F("viewer.info.format", "Format: {0}", Path.GetExtension(path).TrimStart('.').ToUpperInvariant()),
            _book != null ? L.F("viewer.info.archive", "In archive: {0}", _readItem.FullPath) : L.F("viewer.info.folder", "Folder: {0}", Path.GetDirectoryName(path) ?? ""),
        };
        if (photo.Count > 0) { lines.Add(""); lines.AddRange(photo); }

        // The text can be selected and copied; a picture with a place gets a button that opens it on a map.
        var text = new TextBox
        {
            Text = string.Join("\n", lines), IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = Ui.Res("TextBrush"), TextWrapping = TextWrapping.Wrap,
        };
        var window = new Window
        {
            Title = L.T("viewer.info.title", "Image information"), Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight, MinWidth = 360, MaxWidth = 720, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
        };
        Ui.Dress(window);
        var buttons = new List<Button> { Ui.Btn(L.T("viewer.info.copy", "Copy"), () => { try { Clipboard.SetText(text.Text); } catch (Exception) { } }) };
        if (where is { } place)
            buttons.Add(Ui.Btn(L.T("viewer.info.map", "Show on a map"), () =>
            {
                string at = place.Text.Replace(", ", "/"), url = $"https://www.openstreetmap.org/?mlat={at.Split('/')[0]}&mlon={at.Split('/')[1]}#map=15/{at}";
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { }
            }, L.T("viewer.info.mapTip", "Opens openstreetmap.org in your browser at this place (the coordinates are sent to that site)")));
        var ok = Ui.Btn(L.T("viewer.info.close", "Close"), window.Close);
        ok.IsDefault = ok.IsCancel = true;
        buttons.Add(ok);
        window.Content = new StackPanel { Margin = new Thickness(18, 16, 18, 14), Children = { text, Ui.Buttons(buttons.ToArray()) } };
        window.ShowDialog();
    }
}
