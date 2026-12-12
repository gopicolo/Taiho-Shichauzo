using Yua.Core.Text;
using Yua.Core.Translation;

namespace Yua.Core.Font;

/// <summary>
/// One of the game's 16x16 1bpp fonts (<c>JIS_A.DAT</c> ... <c>JIS_K.DAT</c>, one per text
/// style). Each glyph is 16 little-endian u16 rows; bit 0 is the leftmost pixel. Glyphs are
/// indexed exactly like the game's lookup (see docs/vwf.md).
/// </summary>
public sealed class JisFont
{
    /// <summary>Must match the constants assembled into the executable patch.</summary>
    public const int LetterSpacing = 1;
    public const int SpaceWidth = 5;
    public const int LineWidth = 320;

    /// <summary>
    /// Widest text known to fit the caption banner: the longest original caption is 18 glyphs
    /// (「亮介達はワイセツビデオを押収した！！」, 18 × 16 px).
    /// </summary>
    public const int CaptionWidth = 288;
    public const int CellWidth = 16;
    /// <summary>Speaker name plate: 8 fixed cells (the longest original name); anything
    /// drawn past 128 px is cut off in game.</summary>
    public const int NameWidth = 128;

    private readonly byte[] _data;

    public string Name { get; }

    public JisFont(string name, byte[] data)
    {
        Name = name;
        _data = data;
        // Same fix as the VWF patch: JIS_H's hyphen (0x815D, glyph 29) has a stray pixel at
        // x = 0 in row 7, which the patched game clears; bit 0 there is blank in other fonts.
        const int StrayHyphenByte = 29 * 32 + 7 * 2;
        if (_data.Length > StrayHyphenByte) _data[StrayHyphenByte] &= 0xFE;
    }

    public static JisFont Load(string path) => new(System.IO.Path.GetFileNameWithoutExtension(path), File.ReadAllBytes(path));

    /// <summary>Byte offset of a glyph in the font, or -1 when out of range.</summary>
    public int GlyphOffset(ushort code)
    {
        int u = code - 0x8140;
        if ((u & 0xFF) > 0x3F) u = code - 0x8141;
        int index = u - (u >> 8) * 0x44;
        int offset = index * 32;
        return offset >= 0 && offset + 32 <= _data.Length ? offset : -1;
    }

    /// <summary>The 16 rows of a glyph (all zero if the code is outside the font).</summary>
    public ushort[] Rows(ushort code)
    {
        var rows = new ushort[16];
        int off = GlyphOffset(code);
        if (off >= 0)
            for (int r = 0; r < 16; r++) rows[r] = BitConverter.ToUInt16(_data, off + r * 2);
        return rows;
    }

    /// <summary>Latin letters/digits and row-1 punctuation get proportional width.</summary>
    public static bool IsProportional(ushort code) => (code >> 8) == 0x81 || code is >= 0x824F and <= 0x829A;

    /// <summary>How a glyph is drawn by the patched game: first used column and pen advance.</summary>
    public (int FirstColumn, int Advance) Metrics(ushort code)
    {
        if (!IsProportional(code) || GlyphOffset(code) < 0) return (0, CellWidth);
        int mask = 0;
        foreach (var row in Rows(code)) mask |= row;
        if (mask == 0) return (0, SpaceWidth);
        int first = System.Numerics.BitOperations.TrailingZeroCount(mask);
        int last = 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)mask);
        return (first, last - first + 1 + LetterSpacing);
    }

    /// <summary>Drawn width of a speaker name (without the gap after the last letter),
    /// to compare with <see cref="NameWidth"/>.</summary>
    public int MeasureName(string name)
    {
        int w = MeasureLine(name);
        if (name.Length > 0 && FullwidthMap.TryGetCode(name[^1], out var last) && IsProportional(last)
            && Metrics(last).Advance != SpaceWidth) w -= LetterSpacing;
        return w;
    }

    /// <summary>Width in pixels of one on-screen line (markers already removed).</summary>
    public int MeasureLine(string line)
    {
        int width = 0;
        foreach (char c in line)
        {
            if (FullwidthMap.TryGetCode(c, out var code)) { width += Metrics(code).Advance; continue; }
            var sjis = ShiftJis.TryGetCode(c);
            if (sjis is null) width += CellWidth;          // invalid; reported elsewhere
            else if (sjis > 0xFF) width += Metrics(sjis.Value).Advance;
            // single-byte characters are skipped by the game's renderer
        }
        return width;
    }

    /// <summary>Widths of every on-screen line of a translation (name tag excluded).</summary>
    public int[] MeasureText(string text)
    {
        Markers.TrySplitName(text, out _, out var body);
        return Markers.VisualLines(body).Select(MeasureLine).ToArray();
    }
}
