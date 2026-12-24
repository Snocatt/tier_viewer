using System.IO;
using System.Windows;

namespace TierViewer;

/// <summary>
/// Work done on a background thread while the main window is being built, so a picture or comic given on the
/// command line shows sooner: the first use of the file readers and decoders is slow (code is prepared on first use,
/// Windows loads its image codecs, the file comes off the disk), and the window takes about half a second anyway.
/// Only the given file is read; settings and the library database are left to the main thread. Nothing here is kept or written: the reader opens the volume again as usual, only faster.
/// </summary>
public static class Warm
{
    public static void Start(string[] args)
    {
        var first = Modes.Paths(args).FirstOrDefault(a => !a.Contains("://"));
        double w = SystemParameters.PrimaryScreenWidth, h = SystemParameters.PrimaryScreenHeight;
        Task.Run(() =>
        {
            try
            {
                if (first == null) return;
                if (File.Exists(first) && Volumes.IsImage(first))
                {
                    _ = Volumes.FolderPages(Path.GetDirectoryName(Path.GetFullPath(first))!);
                    Page(File.ReadAllBytes(first), first, w, h);
                }
                else if (File.Exists(first) && Volumes.IsArchive(first))
                {
                    if (ArchiveBook.Open(first, null, out var book) != ArchiveBook.Result.Ok || book == null) return;
                    using (book)
                        if (book.Pages.Count > 0 && book.Read(0) is { } bytes) Page(bytes, book.Pages[0], w, h);
                }
            }
            catch (Exception) { } // only a head start: the real open reports problems
            PageDecoder.Mark("warm-up done");
        });
    }

    static void Page(byte[] bytes, string name, double w, double h)
    {
        _ = PageDecoder.Measure(bytes.Length > 262144 ? bytes[..262144] : bytes, Path.GetFileName(name));
        _ = PageDecoder.Decode(bytes, Path.GetFileName(name), (int)w, (int)h);
    }
}
