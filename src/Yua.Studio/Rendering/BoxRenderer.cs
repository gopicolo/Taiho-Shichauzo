using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Yua.Core.Font;
using Yua.Core.Text;
using Yua.Core.Translation;

namespace Yua.Studio.Rendering;

/// <summary>
/// Draws a translation the way the patched game does: same glyphs, same widths, same
/// 320 px line. Overflowing pixels and extra lines are tinted red.
/// </summary>
public static class BoxRenderer
{
    public const int VisibleLines = 4;
    private const int Pad = 8;
    private const int Overflow = 40;
    private const int PlateHeight = 20;

    private const uint Background = 0xFF1F2029;
    private const uint Box = 0xFFCDB9A3;
    private const uint Plate = 0xFF4B3A2E;
    private const uint OverflowBox = 0xFFE7A3A3;
    private const uint Ink = 0xFFFFFFFF;
    private const uint OverflowInk = 0xFFB3261E;
    private const uint Outline = 0xFF3A2A20;

    /// <param name="name">Text of the name plate (null: no plate).</param>
    /// <param name="body">What is said, with markers.</param>
    /// <param name="menuTitle">Set for choice menus: drawn on the plate, options get a cursor.</param>
    /// <param name="cells">For executable texts drawn in fixed 16 px cells: cells per line (0 = proportional).</param>
    public static WriteableBitmap Render(JisFont? font, string? name, string body, string? menuTitle = null, int cells = 0)
    {
        if (menuTitle is not null) name = menuTitle;
        bool hasName = !string.IsNullOrEmpty(name);
        var lines = Markers.VisualLines(body);
        int rows = Math.Max(VisibleLines, lines.Length);
        int lineWidth = cells > 0 ? cells * 16 : JisFont.LineWidth;
        int visible = cells > 0 ? Math.Max(VisibleLines, lines.Length) : VisibleLines;
        int width = Pad * 2 + lineWidth + Overflow;
        int boxTop = PlateHeight + 2;
        int height = boxTop + rows * 16 + Pad;
        var px = new uint[width * height];

        void Fill(int x0, int y0, int x1, int y1, uint c)
        {
            for (int y = Math.Max(0, y0); y < Math.Min(height, y1); y++)
                Array.Fill(px, c, y * width + Math.Max(0, x0), Math.Max(0, Math.Min(width, x1) - Math.Max(0, x0)));
        }

        Fill(0, 0, width, height, Background);
        int plateWidth = 12 + (hasName && font is not null ? font.MeasureLine(name!) : 60);
        Fill(0, 0, plateWidth, PlateHeight, Plate);
        Fill(0, boxTop, Pad * 2 + lineWidth, height, Box);
        Fill(Pad * 2 + lineWidth, boxTop, width, height, OverflowBox);
        for (int i = visible; i < rows; i++)
            Fill(0, boxTop + 4 + i * 16, width, boxTop + 4 + (i + 1) * 16, OverflowBox);

        if (font is not null)
        {
            if (hasName) DrawText(px, width, height, font, name!, 6, 2, null);
            for (int i = 0; i < lines.Length; i++)
                DrawText(px, width, height, font, lines[i], Pad, boxTop + 4 + i * 16, Pad + lineWidth, cells > 0);
        }
        if (menuTitle is not null && lines.Length > 0)
        {
            // Cursor on the first option, like the game's menu.
            for (int r = 0; r < 7; r++)
                Fill(1, boxTop + 8 + r, 1 + Math.Min(r, 6 - r) + 1, boxTop + 9 + r, Outline);
        }

        var bmp = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
                                      PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = bmp.Lock())
        {
            var bytes = MemoryMarshal.AsBytes(px.AsSpan()).ToArray();
            for (int y = 0; y < height; y++)
                Marshal.Copy(bytes, y * width * 4, fb.Address + y * fb.RowBytes, width * 4);
        }
        return bmp;
    }

    /// <summary>
    /// A caption banner (top of the screen, one line). The frame is
    /// <see cref="JisFont.CaptionWidth"/> wide; text past it is tinted red.
    /// </summary>
    public static WriteableBitmap RenderCaption(JisFont? font, string body)
    {
        const uint Banner = 0xFF2E3A55;
        int width = Pad * 2 + JisFont.LineWidth + Overflow;
        int height = 16 + Pad * 2 + 8;
        var px = new uint[width * height];
        void Fill(int x0, int y0, int x1, int y1, uint c)
        {
            for (int y = Math.Max(0, y0); y < Math.Min(height, y1); y++)
                Array.Fill(px, c, y * width + Math.Max(0, x0), Math.Max(0, Math.Min(width, x1) - Math.Max(0, x0)));
        }
        Fill(0, 0, width, height, Background);
        Fill(4, 4, 4 + Pad * 2 + JisFont.CaptionWidth, height - 4, Banner);
        Fill(4 + Pad * 2 + JisFont.CaptionWidth, 4, width, height - 4, OverflowBox);
        string line = string.Concat(Markers.VisualLines(body));
        if (font is not null)
            DrawText(px, width, height, font, line, 4 + Pad, 4 + Pad, 4 + Pad + JisFont.CaptionWidth);
        var bmp = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
                                      PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = bmp.Lock())
        {
            var bytes = MemoryMarshal.AsBytes(px.AsSpan()).ToArray();
            for (int y = 0; y < height; y++)
                Marshal.Copy(bytes, y * width * 4, fb.Address + y * fb.RowBytes, width * 4);
        }
        return bmp;
    }

    private static void DrawText(uint[] px, int w, int h, JisFont font, string text, int x0, int y0, int? limit,
                                 bool fixedCells = false)
    {
        var on = new HashSet<(int X, int Y)>();
        int x = x0;
        foreach (char c in text)
        {
            if (FullwidthMap.GlyphCode(c) is not ushort code) continue;
            var rows = font.Rows(code);
            var (first, advance) = fixedCells ? (0, 16) : font.Metrics(code);
            for (int r = 0; r < 16; r++)
            {
                int bits = rows[r] >> first;
                for (int i = 0; i < advance; i++)
                    if (((bits >> i) & 1) != 0) on.Add((x + i, y0 + r));
            }
            x += advance;
        }
        foreach (var (px0, py0) in on)
        {
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1) })
            {
                int qx = px0 + dx, qy = py0 + dy;
                if (qx >= 0 && qx < w && qy >= 0 && qy < h && !on.Contains((qx, qy)))
                    px[qy * w + qx] = Outline;
            }
        }
        foreach (var (px0, py0) in on)
            if (px0 >= 0 && px0 < w && py0 >= 0 && py0 < h)
                px[py0 * w + px0] = limit is int l && px0 >= l ? OverflowInk : Ink;
    }
}
