using System.Windows.Threading;

namespace TierViewer;

/// <summary>
/// Reader skim and slideshow (image viewer slice 11). Skim (k, the video skim key) turns through 8 evenly spread
/// pages of each volume, for catching up on ratings. Slideshow (S) turns the page every few seconds; in vertical
/// scroll it scrolls slowly instead. , and . change the pace. Both go on into the next volume; the rating card
/// waits for an answer.
/// </summary>
public partial class MainWindow
{
    const int SkimPages = 8;
    static readonly double[] SlideSeconds = [1, 2, 3, 4, 5, 7, 10, 15, 20, 30];
    static readonly double[] ScrollSpeeds = [30, 45, 60, 90, 120, 180, 250, 350, 500]; // DIP per second

    bool _slideshow;
    DispatcherTimer? _slideTimer;
    DateTime _slideTurnAt, _slideLast;

    /// <summary>Skim pages of a volume of n pages: first, last and 6 evenly between.</summary>
    static int[] SkimSamples(int n) =>
        Enumerable.Range(0, SkimPages).Select(i => (int)Math.Round(i * (n - 1) / (double)(SkimPages - 1))).Distinct().ToArray();

    /// <summary>The page a turn goes to while skimming (past the end = _pages.Count, before the start = -1), or null when not skimming.</summary>
    int? SkimTarget(int delta, int current)
    {
        if (!_skim || _pages.Count <= SkimPages) return null;
        var samples = SkimSamples(_pages.Count);
        return delta > 0 ? samples.Where(i => i > current).DefaultIfEmpty(_pages.Count).First()
            : samples.Where(i => i < current).DefaultIfEmpty(-1).Last();
    }

    void ToggleSlideshow()
    {
        if (!ReaderOpen) return;
        _slideshow = !_slideshow;
        if (_slideshow)
        {
            _slideTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => SlideTick(), Dispatcher);
            _slideTurnAt = DateTime.Now.AddSeconds(Settings.Current.SlideSeconds);
            _slideLast = DateTime.Now;
            _slideTimer.Start();
        }
        else _slideTimer?.Stop();
        Osd(_slideshow ? SlidePaceText() : L.T("viewer.slideOff", "Slideshow: off"));
    }

    void StopSlideshow()
    {
        if (!_slideshow) return;
        _slideshow = false;
        _slideTimer?.Stop();
    }

    string SlidePaceText() => Strip
        ? L.F("viewer.slideScroll", "Slideshow: scrolling {0:0} px a second (, slower  . faster)", Settings.Current.ScrollSpeed)
        : L.F("viewer.slideTurn", "Slideshow: a page every {0:0.#} s (, slower  . faster)", Settings.Current.SlideSeconds);

    /// <summary>, and .: slideshow pace (turn interval, or scroll speed in vertical scroll).</summary>
    void SlidePace(int faster)
    {
        if (!ReaderOpen) return;
        if (Strip)
        {
            int i = Array.FindIndex(ScrollSpeeds, v => v >= Settings.Current.ScrollSpeed);
            Settings.Current.ScrollSpeed = ScrollSpeeds[Math.Clamp((i < 0 ? ScrollSpeeds.Length - 1 : i) + faster, 0, ScrollSpeeds.Length - 1)];
        }
        else
        {
            int i = Array.FindIndex(SlideSeconds, v => v >= Settings.Current.SlideSeconds);
            Settings.Current.SlideSeconds = SlideSeconds[Math.Clamp((i < 0 ? SlideSeconds.Length - 1 : i) - faster, 0, SlideSeconds.Length - 1)];
            _slideTurnAt = DateTime.Now.AddSeconds(Settings.Current.SlideSeconds);
        }
        Osd(SlidePaceText());
    }

    void SlideTick()
    {
        var now = DateTime.Now;
        double dt = Math.Min((now - _slideLast).TotalSeconds, 0.1);
        _slideLast = now;
        if (!ReaderOpen || _reader == null) { StopSlideshow(); return; }
        // Waits while a rating card, the page grid or a menu is open, and before the first pages are measured.
        if (_card != null || _grid != null || !_viewReady || _pages.Count == 0 || !IsActive) { _slideTurnAt = now.AddSeconds(Settings.Current.SlideSeconds); return; }
        if (Strip && !_skim)
        {
            if (!_reader.Creep(Settings.Current.ScrollSpeed * dt)) TurnPage(+1); // the bottom: on to the card / next volume
            return;
        }
        if (now < _slideTurnAt) return;
        _slideTurnAt = now.AddSeconds(Settings.Current.SlideSeconds);
        TurnPage(+1);
    }
}

public partial class MainWindow
{
    /// <summary>A moving picture among the pages shown (GIF, WebP, APNG, AVIF): it is opened in the
    /// background, then plays in a loop in its slot (the first one found, paged layouts only).</summary>
    async void StartAnimation((int First, int Count) spread, IReadOnlyList<System.Windows.Media.Imaging.BitmapSource?> order)
    {
        int generation = _readGeneration;
        var book = _book;
        for (int slot = 0; slot < order.Count; slot++)
        {
            if (order[slot] is not { } shown) continue;
            int index = spread.First + (Rtl ? order.Count - 1 - slot : slot);
            if (index < 0 || index >= _pages.Count) continue;
            var path = _pages[index];
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".gif" or ".webp" or ".png" or ".avif")) continue;
            int w = shown.PixelWidth, h = shown.PixelHeight;
            var player = await Task.Run(() =>
            {
                byte[]? bytes;
                try { bytes = book != null ? book.Read(index) : System.IO.File.ReadAllBytes(path); } catch (Exception) { return null; }
                return bytes != null && AnimatedPages.LooksAnimated(bytes) && AnimatedPages.Open(bytes, w, h, Downloads.Ffmpeg()) is { } frames ? new AnimationPlayer(frames, w, h) : null;
            });
            if (generation != _readGeneration || _shownSpread != spread || Strip) { player?.Dispose(); return; }
            if (player != null)
            {
                if (_reader != null) _reader.Animate(slot, player); else player.Dispose();
                return;
            }
        }
    }
}
