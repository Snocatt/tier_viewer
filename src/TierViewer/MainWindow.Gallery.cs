using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TierViewer;

/// <summary>File › "Open a gallery by number or address…" (adult feature, see <see cref="Gallery"/>).</summary>
public partial class MainWindow
{
    CancellationTokenSource? _galleryRun;

    async void OpenGallery()
    {
        if (!Settings.Current.ShowGalleryOpen) return;
        if (_galleryRun != null) { Osd(L.T("gallery.busy", "A gallery is still being fetched (click the activity chip to stop it)")); return; }
        if (AskGallery() is not { } ask) return;
        var (target, save) = ask;

        var tool = Gallery.Tool;
        if (tool == null)
        {
            var answer = MessageBox.Show(this, L.T("gallery.toolAsk",
                "Opening galleries needs gallery-dl, a free helper program (about 15 MB) that is not installed yet.\n\nDownload it now from its official GitHub page?"),
                AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            try
            {
                SetActivity("gallery", L.T("gallery.toolGetting", "Downloading gallery-dl…"));
                tool = await Gallery.DownloadTool(p => SetActivity("gallery", L.F("gallery.toolProgress", "Downloading gallery-dl… {0:0}%", p)), CancellationToken.None);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, L.T("gallery.toolFailed", "Could not download gallery-dl:") + "\n" + ex.Message, AppInfo.Name);
                return;
            }
            finally { SetActivity("gallery", null); }
        }

        // Saved: a folder in the open library (one volume at its top level); else a folder the user picks.
        string root;
        if (!save) root = Gallery.TempRoot;
        else if (_library is { IsStreaming: false } lib && Directory.Exists(lib.Root)) root = lib.Root;
        else
        {
            var pick = new Microsoft.Win32.OpenFolderDialog { Title = L.T("gallery.saveWhere", "Save the gallery in which folder?"), AddToRecent = false };
            if (pick.ShowDialog(this) != true) return;
            root = pick.FolderName;
        }
        var dir = Path.Combine(root, $"[{target.Site} {target.Id}]");
        if (save && Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any(Volumes.IsImage)) { await Finish(dir, save); return; }

        _galleryRun = new CancellationTokenSource();
        var run = _galleryRun;
        string title = L.F("gallery.fetching", "Fetching gallery {0} {1}…", target.Site, target.Id);
        SetActivity("gallery", title, L.T("gallery.stopTip", "Click to stop"), () => run.Cancel());
        try
        {
            var error = await Gallery.Fetch(tool, target, dir, n => Dispatcher.BeginInvoke(() =>
                SetActivity("gallery", L.F("gallery.pages", "Gallery {0}: {1} pages", target.Id, n), L.T("gallery.stopTip", "Click to stop"), () => run.Cancel())), run.Token);
            if (error != "")
            {
                MessageBox.Show(this, L.T("gallery.failed", "The gallery could not be fetched:") + "\n\n" + error, AppInfo.Name);
                if (!Directory.EnumerateFiles(dir).Any(Volumes.IsImage)) try { Directory.Delete(dir, true); } catch { }
                return;
            }
            if (save)
            {
                var named = Path.Combine(root, Gallery.FolderName(dir, target));
                if (!Directory.Exists(named)) try { Directory.Move(dir, named); dir = named; } catch { }
            }
            await Finish(dir, save);
        }
        catch (OperationCanceledException)
        {
            Osd(L.T("gallery.stopped", "Stopped fetching the gallery"));
            if (!save) try { Directory.Delete(dir, true); } catch { }
        }
        catch (Exception ex) { MessageBox.Show(this, L.T("gallery.failed", "The gallery could not be fetched:") + "\n\n" + ex.Message, AppInfo.Name); }
        finally
        {
            SetActivity("gallery", null);
            _galleryRun = null;
        }
    }

    /// <summary>Show the fetched gallery: in the open list (a saved one is remembered like any opened folder), else as a new list.</summary>
    Task Finish(string dir, bool save)
    {
        if (_library is { IsStreaming: false } lib)
        {
            if (save) AddPaths(lib, new[] { dir });
            else
            {
                lib.AddFiles(new[] { dir }); // read only: not added to recent or last opened
                LoadFingerprints(lib);
            }
            Playlist.Rebuild();
            if (lib.Items.FirstOrDefault(i => string.Equals(i.FullPath, dir, StringComparison.OrdinalIgnoreCase)) is { } item) Play(item);
        }
        else OpenPaths(new[] { dir }, ask: false, OpenChoice.New);
        if (!save) Osd(L.T("gallery.notSaved", "Reading without saving: the pages are removed when Tier Player closes"));
        return Task.CompletedTask;
    }

    /// <summary>The number or address, the site a bare number means, and Read now / Save to library.</summary>
    (Gallery.Target Target, bool Save)? AskGallery()
    {
        var w = new Window
        {
            Title = L.T("gallery.title", "Open a gallery"), Owner = this, Width = 480, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)FindResource("PanelBrush"), Foreground = (System.Windows.Media.Brush)FindResource("TextBrush"),
        };
        var box = new TextBox { Margin = new Thickness(0, 4, 0, 0) };
        try { if (Clipboard.ContainsText() && Gallery.Parse(Clipboard.GetText(), "", out _) != null && Clipboard.GetText().Contains("://")) box.Text = Clipboard.GetText().Trim(); } catch { }
        var site = new ComboBox { Width = 160, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var s in Gallery.NumberSites) site.Items.Add(s);
        site.SelectedIndex = Math.Max(0, Array.IndexOf(Gallery.NumberSites, Settings.Current.GallerySite));
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var read = new Button { Content = L.T("gallery.read", "Read now"), IsDefault = true, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
        var keep = new Button { Content = _library is { IsStreaming: false } ? L.T("gallery.saveLib", "Save to library") : L.T("gallery.saveFolder", "Save in a folder…"), MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L.T("common.cancel", "Cancel"), IsCancel = true, MinWidth = 80 };
        (Gallery.Target, bool)? result = null;
        void Go(bool save)
        {
            var t = Gallery.Parse(box.Text, (string)site.SelectedItem, out var why);
            if (t == null) { error.Text = why; return; }
            Settings.Current.GallerySite = (string)site.SelectedItem;
            result = (t, save);
            w.DialogResult = true;
        }
        read.Click += (_, _) => Go(false);
        keep.Click += (_, _) => Go(true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { read, keep, cancel } };
        var body = new StackPanel { Margin = new Thickness(16, 12, 16, 16) };
        body.Children.Add(new TextBlock { Text = L.T("gallery.prompt", "Gallery number or address (hitomi.la, nhentai, E-Hentai)") });
        body.Children.Add(box);
        body.Children.Add(new TextBlock { Text = L.T("gallery.numberMeans", "A number alone is a gallery on"), Margin = new Thickness(0, 10, 0, 0) });
        body.Children.Add(site);
        body.Children.Add(error);
        body.Children.Add(Ui.Note(L.T("gallery.note", "Read now keeps the pages only until Tier Player closes. Save to library adds the gallery as a volume (its info.json gives tags with e)."), 8));
        body.Children.Add(buttons);
        w.Content = body;
        w.Loaded += (_, _) => box.Focus();
        return w.ShowDialog() == true ? result : null;
    }
}
