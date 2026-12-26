using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HyperXCompanion.UI;

public enum TrayFlashGlyph
{
    None,
    Headset,
    Desktop
}

public static class TrayIconRenderer
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateIcon(bool isMuted, int? batteryPercent, TrayFlashGlyph flashGlyph = TrayFlashGlyph.None)
    {
        Color fill = isMuted
            ? Color.FromArgb(239, 68, 68)
            : flashGlyph == TrayFlashGlyph.Desktop
                ? Color.FromArgb(139, 92, 246)
                : Color.FromArgb(59, 130, 246);
        Color fg = Color.White;
        bool showBat = batteryPercent is > 0 and <= 100;

        using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using (var bgBrush = new SolidBrush(fill))
            using (var bgPath = CreateRoundedRectPath(0f, 0f, 32f, 32f, 8.5f))
                g.FillPath(bgBrush, bgPath);

            if (flashGlyph == TrayFlashGlyph.Headset && !showBat)
            {
                using var ringPen = new Pen(Color.White, 2f);
                using var ringPath = CreateRoundedRectPath(1.5f, 1.5f, 29f, 29f, 7.5f);
                g.DrawPath(ringPen, ringPath);
            }

            if (flashGlyph == TrayFlashGlyph.Desktop)
            {
                DrawLucideMic(g, fg, 6f, 5.5f, 20f);
            }
            else if (flashGlyph == TrayFlashGlyph.None && showBat)
            {
                int pct = batteryPercent!.Value;
                float fontSize = pct >= 100 ? 14f : 19f;
                using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
                using var tb = new SolidBrush(fg);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(pct.ToString(), font, tb, new RectangleF(0, 1f, 32f, 31f), sf);
            }
            else
            {
                DrawLucideHeadset(g, fg, 6f, 6f, 20f);
            }
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static Pen CreateStrokePen(Color color, float scale) => new(color, 2f * scale)
    {
        StartCap = LineCap.Round,
        EndCap = LineCap.Round,
        LineJoin = LineJoin.Round
    };

    private static void DrawLucideHeadset(Graphics g, Color color, float ox, float oy, float size)
    {
        float k = size / 24f;
        using var pen = CreateStrokePen(color, k);

        g.DrawArc(pen, ox + 3f * k, oy + 2f * k, 18f * k, 18f * k, 180f, 180f);

        using (var left = new GraphicsPath())
        {
            left.AddLine(ox + 3f * k, oy + 11f * k, ox + 6f * k, oy + 11f * k);
            left.AddArc(ox + 4f * k, oy + 11f * k, 4f * k, 4f * k, 270f, 90f);
            left.AddLine(ox + 8f * k, oy + 13f * k, ox + 8f * k, oy + 16f * k);
            left.AddArc(ox + 4f * k, oy + 14f * k, 4f * k, 4f * k, 0f, 90f);
            left.AddLine(ox + 6f * k, oy + 18f * k, ox + 5f * k, oy + 18f * k);
            left.AddArc(ox + 3f * k, oy + 14f * k, 4f * k, 4f * k, 90f, 90f);
            left.CloseFigure();
            g.DrawPath(pen, left);
        }

        using (var right = new GraphicsPath())
        {
            right.AddLine(ox + 21f * k, oy + 11f * k, ox + 21f * k, oy + 16f * k);
            right.AddArc(ox + 17f * k, oy + 14f * k, 4f * k, 4f * k, 0f, 90f);
            right.AddLine(ox + 19f * k, oy + 18f * k, ox + 18f * k, oy + 18f * k);
            right.AddArc(ox + 16f * k, oy + 14f * k, 4f * k, 4f * k, 90f, 90f);
            right.AddLine(ox + 16f * k, oy + 16f * k, ox + 16f * k, oy + 13f * k);
            right.AddArc(ox + 16f * k, oy + 11f * k, 4f * k, 4f * k, 180f, 90f);
            right.CloseFigure();
            g.DrawPath(pen, right);
        }

        using var boom = new GraphicsPath();
        boom.AddLine(ox + 21f * k, oy + 16f * k, ox + 21f * k, oy + 18f * k);
        boom.AddArc(ox + 13f * k, oy + 14f * k, 8f * k, 8f * k, 0f, 90f);
        boom.AddLine(ox + 17f * k, oy + 22f * k, ox + 12f * k, oy + 22f * k);
        g.DrawPath(pen, boom);
    }

    private static void DrawLucideMic(Graphics g, Color color, float ox, float oy, float size)
    {
        float k = size / 24f;
        using var pen = CreateStrokePen(color, k);

        using (var capsule = CreateRoundedRectPath(ox + 9f * k, oy + 2f * k, 6f * k, 11f * k, 3f * k))
            g.DrawPath(pen, capsule);

        g.DrawArc(pen, ox + 5f * k, oy + 4f * k, 14f * k, 14f * k, 0f, 180f);
        g.DrawLine(pen, ox + 12f * k, oy + 18f * k, ox + 12f * k, oy + 22f * k);
        g.DrawLine(pen, ox + 8f * k, oy + 22f * k, ox + 16f * k, oy + 22f * k);
    }

    private static GraphicsPath CreateRoundedRectPath(float x, float y, float w, float h, float r)
    {
        float d = Math.Min(r * 2f, Math.Min(w, h));
        var path = new GraphicsPath();
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
