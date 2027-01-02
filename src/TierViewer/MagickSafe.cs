using ImageMagick;
using ImageMagick.Configuration;

namespace TierViewer;

/// <summary>
/// ImageMagick picks a format by a file's content, not its name, and knows some 200 of them. Several are small
/// languages that can read other files or addresses (MVG, MSL, SVG, PostScript), and rare ones are where most of its
/// security bugs are. A downloaded "page01.jpg" could hold any of them, so only the picture types the app opens are
/// allowed. Call <see cref="Ready"/> before using Magick.
/// </summary>
static class MagickSafe
{
    // The reader's types (Volumes.ImageExtensions); DNG is the module for every camera raw type. BGRA is the output.
    const string Allowed = "JPEG,JPG,PNG,GIF,BMP,TIFF,WEBP,HEIC,AVIF,JXL,DNG,PSD,TGA,DDS,JP2,JXR,ICON,PCX,PNM,QOI,BGR,RGB";

    static readonly Lazy<bool> Once = new(() =>
    {
        try
        {
            var files = ConfigurationFiles.Default;
            files.Policy.Data = $$$"""
                <?xml version="1.0" encoding="UTF-8"?>
                <policymap>
                  <policy domain="delegate" rights="none" pattern="*"/>
                  <policy domain="filter" rights="none" pattern="*"/>
                  <policy domain="path" rights="none" pattern="@*"/>
                  <policy domain="module" rights="none" pattern="*"/>
                  <policy domain="module" rights="read | write" pattern="{{{{Allowed}}}}"/>
                  <policy domain="coder" rights="none" pattern="*"/>
                  <policy domain="coder" rights="read | write" pattern="{{{{Allowed}}},BGRA,RGBA,JFIF,PNG8,PNG24,PNG32,BMP2,BMP3,HEIF,CR2,CR3,CRW,NEF,NRW,ARW,SR2,ORF,RW2,PEF,RAF,PSB,J2K,WDP,ICO,PPM,PGM,PBM,PAM}"/>
                </policymap>
                """;
            MagickNET.Initialize(files);
            return true;
        }
        catch (Exception ex) { Crash.Log("limiting ImageMagick's formats", ex); return false; }
    });

    public static void Ready() => _ = Once.Value;
}
