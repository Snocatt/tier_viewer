# Builds the Tier Player brand assets from assets/design2.0 into assets/brand:
#   tierp.ico (16-256; 16-32 use a simplified, pixel-snapped drawing), icon_<size>.png,
#   wordmark.png / wordmark_light.png (transparent "tierp" text), logo_wide.png / logo_wide_light.png.
# The icon is redrawn as vector shapes (clean edges, transparent corners); the wordmark is lifted
# out of horizontal_logo.jpeg by unmixing white and gold from the dark background.
#   powershell -ExecutionPolicy Bypass -File tools\make-brand.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class Brand
{
    static readonly Color Tile = Color.FromArgb(0x0F, 0x14, 0x1C);
    static readonly Color Gold = Color.FromArgb(0xFF, 0xB8, 0x00);

    // Rounded triangle (corners rounded by r) drawn as an inset triangle + round-join stroke.
    static void FillRoundedTriangle(Graphics g, Brush b, PointF a, PointF c, PointF d, float r)
    {
        var pts = new[] { a, c, d };
        if (r > 0)
        {
            float ix = 0, iy = 0, per = 0;
            var len = new float[3];
            for (int i = 0; i < 3; i++)
            {
                var p = pts[(i + 1) % 3]; var q = pts[(i + 2) % 3];
                len[i] = (float)Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y));
                ix += len[i] * pts[i].X; iy += len[i] * pts[i].Y; per += len[i];
            }
            ix /= per; iy /= per; // incenter
            for (int i = 0; i < 3; i++)
            {
                var p = pts[i];
                var u = pts[(i + 1) % 3]; var v = pts[(i + 2) % 3];
                double a1 = Math.Atan2(u.Y - p.Y, u.X - p.X), a2 = Math.Atan2(v.Y - p.Y, v.X - p.X);
                double ang = Math.Abs(a1 - a2); if (ang > Math.PI) ang = 2 * Math.PI - ang;
                double dist = r / Math.Sin(ang / 2);
                double dx = ix - p.X, dy = iy - p.Y, dl = Math.Sqrt(dx * dx + dy * dy);
                pts[i] = new PointF((float)(p.X + dx / dl * dist), (float)(p.Y + dy / dl * dist));
            }
        }
        g.FillPolygon(b, pts);
        if (r > 0) using (var pen = new Pen(b, 2 * r) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, pts);
    }

    static GraphicsPath RoundRect(RectangleF rc, float rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(rc.X, rc.Y, d, d, 180, 90); p.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
        p.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90); p.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    // Draws the icon into a square at (x, y) of side s. small = pixel-snapped 16-32 px variant.
    public static void DrawIcon(Graphics g, float x, float y, float s, bool small, Color? border)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (var tile = RoundRect(new RectangleF(x, y, s, s), s * (small ? 0.19f : 0.2f)))
        using (var tb = new SolidBrush(Tile))
        {
            g.FillPath(tb, tile);
            if (border.HasValue) using (var bp = new Pen(border.Value, s * 0.011f)) g.DrawPath(bp, tile);
        }
        Color mid = small ? Color.FromArgb(0x4A, 0x6D, 0xA5) : Color.FromArgb(0x3D, 0x5D, 0x8F);
        Color low = small ? Color.FromArgb(0x35, 0x50, 0x82) : Color.FromArgb(0x2D, 0x43, 0x70);
        float top, bot, left, right, g1, g2, g3, g4, r;
        if (small)
        {
            int H = (int)Math.Round(s * 0.74), gap = Math.Max(1, (int)Math.Round(s * 0.05));
            int band = (H - 2 * gap) / 3, extra = H - 2 * gap - 3 * band;
            int t = (int)Math.Round((s - H) / 2.0);
            top = y + t; g1 = top + band; g2 = g1 + gap; g3 = g2 + band + extra; g4 = g3 + gap; bot = top + H;
            float w = 1.755f * H / 2;
            left = x + (float)Math.Round((s - w) / 2 + s * 0.03); right = left + w; r = 0;
        }
        else
        {
            float k = s / 1024f; // measured from app_icon.jpeg, 1024 units
            left = x + 256 * k; right = x + 836 * k; top = y + 181 * k; bot = y + 842 * k;
            g1 = y + 375 * k; g2 = y + 412 * k; g3 = y + 611 * k; g4 = y + 647 * k; r = 26 * k;
        }
        var A = new PointF(left, top); var B = new PointF(right, (top + bot) / 2); var C = new PointF(left, bot);
        var bands = new[] { Tuple.Create(top - 50, g1, Gold), Tuple.Create(g2, g3, mid), Tuple.Create(g4, bot + 50, low) };
        foreach (var band in bands)
        {
            var saved = g.Clip;
            g.SetClip(new RectangleF(x, band.Item1, s, band.Item2 - band.Item1));
            using (var br = new SolidBrush(band.Item3)) FillRoundedTriangle(g, br, A, B, C, r);
            g.Clip = saved;
        }
    }

    public static Bitmap Icon(int s)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            bool small = s <= 32;
            float m = small ? 0 : s * 0.03f; // a little air around large sizes, like other Win11 icons
            DrawIcon(g, m, m, s - 2 * m, small, null);
        }
        return bmp;
    }

    // ICO: BMP (32-bit DIB) entries below 256 for the widest compatibility, PNG for 256.
    public static void WriteIco(string path, int[] sizes)
    {
        var imgs = new List<byte[]>();
        foreach (var s in sizes) using (var b = Icon(s)) imgs.Add(s >= 256 ? Png(b) : Dib(b));
        using (var fs = File.Create(path))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int off = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(imgs[i].Length); w.Write(off); off += imgs[i].Length;
            }
            foreach (var d in imgs) w.Write(d);
        }
    }

    static byte[] Png(Bitmap b) { using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); } }

    static byte[] Dib(Bitmap b)
    {
        int s = b.Width, maskRow = ((s + 31) / 32) * 4;
        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
            w.Write(0); w.Write(s * s * 4 + maskRow * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int yy = s - 1; yy >= 0; yy--)
                for (int xx = 0; xx < s; xx++)
                { var c = b.GetPixel(xx, yy); w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A); }
            w.Write(new byte[maskRow * s]); // all-zero AND mask: alpha decides
            return ms.ToArray();
        }
    }

    // Unmixes white and gold from the dark background: p - bg = aW*(white-bg) + aG*(gold-bg).
    // Returns a transparent bitmap of the crop, recoloured: text -> textColor, gold stays gold.
    public static Bitmap Extract(string jpg, Rectangle crop, Rectangle bgSample, Color textColor)
    {
        using (var src = new Bitmap(jpg))
        {
            var sd = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px = new byte[sd.Stride * src.Height]; Marshal.Copy(sd.Scan0, px, 0, px.Length);
            int stride = sd.Stride; src.UnlockBits(sd);
            double bR = 0, bG = 0, bB = 0; int n = 0;
            for (int yy = bgSample.Top; yy < bgSample.Bottom; yy++)
                for (int xx = bgSample.Left; xx < bgSample.Right; xx++)
                { int i = yy * stride + xx * 4; bB += px[i]; bG += px[i + 1]; bR += px[i + 2]; n++; }
            bR /= n; bG /= n; bB /= n;
            double[] wv = { 255 - bR, 255 - bG, 255 - bB }, gv = { Gold.R - bR, Gold.G - bG, Gold.B - bB };
            double ww = 0, wg = 0, gg = 0;
            for (int k = 0; k < 3; k++) { ww += wv[k] * wv[k]; wg += wv[k] * gv[k]; gg += gv[k] * gv[k]; }
            double det = ww * gg - wg * wg;
            var outB = new Bitmap(crop.Width, crop.Height, PixelFormat.Format32bppArgb);
            var od = outB.LockBits(new Rectangle(0, 0, crop.Width, crop.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var op = new byte[od.Stride * crop.Height];
            for (int yy = 0; yy < crop.Height; yy++)
                for (int xx = 0; xx < crop.Width; xx++)
                {
                    int i = (yy + crop.Top) * stride + (xx + crop.Left) * 4;
                    double[] dv = { px[i + 2] - bR, px[i + 1] - bG, px[i] - bB };
                    double dw = 0, dg = 0;
                    for (int k = 0; k < 3; k++) { dw += dv[k] * wv[k]; dg += dv[k] * gv[k]; }
                    double aW = Math.Max(0, (gg * dw - wg * dg) / det), aG = Math.Max(0, (ww * dg - wg * dw) / det);
                    double a = aW + aG;
                    if (a < 0.06) continue;
                    double f = aG / a; // share of gold
                    a = Math.Min(1, (a - 0.06) / 0.88);
                    int o = yy * od.Stride + xx * 4;
                    op[o] = (byte)(textColor.B * (1 - f) + Gold.B * f);
                    op[o + 1] = (byte)(textColor.G * (1 - f) + Gold.G * f);
                    op[o + 2] = (byte)(textColor.R * (1 - f) + Gold.R * f);
                    op[o + 3] = (byte)(a * 255);
                }
            Marshal.Copy(op, 0, od.Scan0, op.Length); outB.UnlockBits(od);
            return outB;
        }
    }

    public static Rectangle Bounds(Bitmap b)
    {
        int x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1;
        for (int yy = 0; yy < b.Height; yy++)
            for (int xx = 0; xx < b.Width; xx++)
                if (b.GetPixel(xx, yy).A > 20) { x0 = Math.Min(x0, xx); y0 = Math.Min(y0, yy); x1 = Math.Max(x1, xx); y1 = Math.Max(y1, yy); }
        return Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
    }

    public static Bitmap Crop(Bitmap b, Rectangle r)
    {
        var o = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(o)) { g.Clear(Color.Transparent); g.DrawImage(b, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel); }
        return o;
    }

    // Icon tile + wordmark in the spacing of horizontal_logo.jpeg (tile 1138,223 size 577 there).
    public static Bitmap Wide(Bitmap word, Rectangle wordAt, Color border)
    {
        int tileX = 1138, tileY = 223, tile = 577, pad = 24;
        int x0 = tileX - pad, y0 = Math.Min(tileY, wordAt.Top) - pad;
        int x1 = wordAt.Right + pad, y1 = Math.Max(tileY + tile, wordAt.Bottom) + pad;
        var o = new Bitmap(x1 - x0, y1 - y0, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(o))
        {
            g.Clear(Color.Transparent);
            DrawIcon(g, tileX - x0, tileY - y0, tile, false, border);
            g.DrawImage(word, wordAt.Left - x0, wordAt.Top - y0, wordAt.Width, wordAt.Height);
        }
        return o;
    }
}
'@

$src = Join-Path $root 'assets\design2.0'
$out = Join-Path $root 'assets\brand'
New-Item -ItemType Directory -Force $out | Out-Null

foreach ($s in 16, 20, 24, 32, 48, 64, 128, 256, 512, 1024) {
    $b = [Brand]::Icon($s); $b.Save((Join-Path $out "icon_$s.png"), [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
}
[Brand]::WriteIco((Join-Path $out 'tierp.ico'), [int[]](16, 20, 24, 32, 40, 48, 64, 96, 128, 256))

$jpg = Join-Path $src 'horizontal_logo.jpeg'
$crop = New-Object System.Drawing.Rectangle 1800, 230, 1300, 620
$bg = New-Object System.Drawing.Rectangle 3200, 380, 200, 200
foreach ($v in @(@{ n = ''; text = [System.Drawing.Color]::White; border = [System.Drawing.Color]::FromArgb(0x2A, 0x34, 0x45) },
                 @{ n = '_light'; text = [System.Drawing.Color]::FromArgb(0x0F, 0x14, 0x1C); border = [System.Drawing.Color]::FromArgb(0x0F, 0x14, 0x1C) })) {
    $raw = [Brand]::Extract($jpg, $crop, $bg, $v.text)
    $bb = [Brand]::Bounds($raw)
    $word = [Brand]::Crop($raw, $bb)
    $word.Save((Join-Path $out "wordmark$($v.n).png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $at = New-Object System.Drawing.Rectangle ($crop.X + $bb.X), ($crop.Y + $bb.Y), $bb.Width, $bb.Height
    $wide = [Brand]::Wide($word, $at, $v.border)
    $wide.Save((Join-Path $out "logo_wide$($v.n).png"), [System.Drawing.Imaging.ImageFormat]::Png)
    "wordmark$($v.n): $($bb.Width)x$($bb.Height) at $at; wide $($wide.Width)x$($wide.Height)"
    $raw.Dispose(); $word.Dispose(); $wide.Dispose()
}
Get-ChildItem $out | Select-Object Name, Length | Format-Table -AutoSize | Out-String
