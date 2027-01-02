using System.Globalization;
using ImageMagick;

namespace TierViewer;

/// <summary>
/// What the camera wrote into a picture (EXIF): camera, lens, when, exposure, and where it was taken.
/// Read on request for the Image information window only; nothing is stored or sent anywhere.
/// </summary>
public static class PhotoInfo
{
    /// <summary>Latitude and longitude in degrees (south and west negative), when the picture has them.</summary>
    public readonly record struct Place(double Lat, double Lon)
    {
        public string Text => string.Create(CultureInfo.InvariantCulture, $"{Lat:0.000000}, {Lon:0.000000}");
    }

    /// <summary>The lines to show (empty: the picture has no such details) and the place it was taken, if recorded.</summary>
    public static (List<string> Lines, Place? Where) Read(byte[] bytes)
    {
        var lines = new List<string>();
        Place? where = null;
        try
        {
            MagickSafe.Ready();
            using var image = new MagickImage();
            image.Ping(bytes); // headers and metadata only, no pixels
            if (image.GetExifProfile() is not { } exif) return (lines, null);

            string? Text(ExifTag<string> tag) => exif.GetValue(tag)?.Value?.Trim('\0', ' ') is { Length: > 0 } s ? s : null;
            double? Number(ExifTag<Rational> tag) => exif.GetValue(tag)?.Value is { Denominator: > 0 } r ? r.ToDouble() : null;

            string camera = string.Join(" ", new[] { Text(ExifTag.Make), Text(ExifTag.Model) }.Where(s => s != null).Distinct());
            if (Text(ExifTag.Model) is { } model && Text(ExifTag.Make) is { } make && model.StartsWith(make, StringComparison.OrdinalIgnoreCase)) camera = model;
            if (camera.Length > 0) lines.Add(L.F("viewer.exif.camera", "Camera: {0}", camera));
            if (Text(ExifTag.LensModel) is { } lens) lines.Add(L.F("viewer.exif.lens", "Lens: {0}", lens));
            if ((Text(ExifTag.DateTimeOriginal) ?? Text(ExifTag.DateTime)) is { } taken)
                lines.Add(L.F("viewer.exif.taken", "Taken: {0}", DateTime.TryParseExact(taken, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToString("g") : taken));

            var shot = new List<string>();
            if (Number(ExifTag.ExposureTime) is { } e && e > 0) shot.Add(e >= 0.4 ? L.F("viewer.exif.seconds", "{0:0.#} s", e) : L.F("viewer.exif.fraction", "1/{0:0} s", 1 / e));
            if (Number(ExifTag.FNumber) is { } f && f > 0) shot.Add(string.Create(CultureInfo.InvariantCulture, $"f/{f:0.#}"));
            if (exif.GetValue(ExifTag.ISOSpeedRatings)?.Value is { Length: > 0 } iso) shot.Add($"ISO {iso[0]}");
            if (Number(ExifTag.FocalLength) is { } mm && mm > 0)
                shot.Add(exif.GetValue(ExifTag.FocalLengthIn35mmFilm)?.Value is { } eq and > 0 && Math.Abs(eq - mm) >= 1
                    ? L.F("viewer.exif.focal35", "{0:0.#} mm (like {1} mm on full frame)", mm, eq) : L.F("viewer.exif.focal", "{0:0.#} mm", mm));
            if (shot.Count > 0) lines.Add(L.F("viewer.exif.exposure", "Exposure: {0}", string.Join(", ", shot)));
            if (exif.GetValue(ExifTag.Flash)?.Value is { } flash && (flash & 1) == 1) lines.Add(L.T("viewer.exif.flash", "Flash: fired"));
            if (Text(ExifTag.Software) is { } software) lines.Add(L.F("viewer.exif.software", "Software: {0}", software));

            if (Degrees(exif.GetValue(ExifTag.GPSLatitude)?.Value) is { } lat && Degrees(exif.GetValue(ExifTag.GPSLongitude)?.Value) is { } lon && (lat != 0 || lon != 0))
            {
                if (Text(ExifTag.GPSLatitudeRef)?.StartsWith('S') == true) lat = -lat;
                if (Text(ExifTag.GPSLongitudeRef)?.StartsWith('W') == true) lon = -lon;
                where = new Place(lat, lon);
                lines.Add(L.F("viewer.exif.place", "Taken at: {0}", where.Value.Text));
                if (Number(ExifTag.GPSAltitude) is { } alt)
                    lines.Add(L.F("viewer.exif.altitude", "Altitude: {0:0} m", exif.GetValue(ExifTag.GPSAltitudeRef)?.Value == 1 ? -alt : alt));
            }
        }
        catch (Exception) { } // no details, or a file Magick cannot read: the basic lines still show
        return (lines, where);
    }

    static double? Degrees(Rational[]? dms)
    {
        if (dms is not { Length: 3 } || dms.Any(r => r.Denominator == 0)) return null;
        return dms[0].ToDouble() + dms[1].ToDouble() / 60 + dms[2].ToDouble() / 3600;
    }
}
