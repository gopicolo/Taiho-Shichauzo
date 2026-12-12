using System.Text;

namespace Yua.Core.Text;

/// <summary>
/// Shift-JIS codec backed by an embedded table.
/// </summary>
/// <remarks>
/// The table was generated from CPython's <c>shift_jis</c> codec (strict JIS X 0208 plus
/// JIS X 0201). .NET's code page 932 adds NEC/IBM extensions and maps a few characters
/// differently, which would silently change how some script bytes are classified as
/// "decodable". Using a fixed table keeps extraction byte-compatible with sheets and
/// recipes produced by the original Python tool.
/// </remarks>
public static class ShiftJis
{
    private static readonly ushort[] Decode = new ushort[65536];
    private static readonly Dictionary<char, ushort> Encode = new();

    static ShiftJis()
    {
        using var stream = typeof(ShiftJis).Assembly.GetManifestResourceStream("Yua.Core.sjis.bin")
            ?? throw new InvalidOperationException("Embedded Shift-JIS table is missing.");
        using var reader = new BinaryReader(stream);
        for (int i = 0; i < Decode.Length; i++)
            Decode[i] = reader.ReadUInt16();
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            char unicode = (char)reader.ReadUInt16();
            Encode[unicode] = reader.ReadUInt16();
        }
    }

    /// <summary>First byte of a two-byte character.</summary>
    public static bool IsLeadByte(byte b) => b is >= 0x81 and <= 0x9F or >= 0xE0 and <= 0xFC;

    /// <summary>Single-byte half-width katakana.</summary>
    public static bool IsHalfWidthKana(byte b) => b is >= 0xA1 and <= 0xDF;

    /// <summary>
    /// Decodes a text token. Returns <c>null</c> if any character is invalid, matching a
    /// strict decoder raising an error.
    /// </summary>
    public static string? TryDecode(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length);
        int i = 0;
        while (i < bytes.Length)
        {
            byte b = bytes[i];
            ushort ch;
            if (IsLeadByte(b))
            {
                if (i + 1 >= bytes.Length) return null;
                ch = Decode[(b << 8) | bytes[i + 1]];
                i += 2;
            }
            else
            {
                ch = Decode[b];
                if (ch == 0 && b != 0) return null;
                i += 1;
            }
            if (ch == 0 && b != 0) return null;
            sb.Append((char)ch);
        }
        return sb.ToString();
    }

    /// <summary>Returns the Shift-JIS code of a character (1 or 2 bytes), or null if unmappable.</summary>
    public static ushort? TryGetCode(char c) => Encode.TryGetValue(c, out var code) ? code : null;

    /// <summary>Character for a two-byte code, or null.</summary>
    public static char? TryGetChar(ushort code)
    {
        ushort ch = Decode[code];
        return ch == 0 ? null : (char)ch;
    }

    /// <summary>Appends the bytes for a code (1 byte if below 0x100).</summary>
    public static void AppendCode(List<byte> output, ushort code)
    {
        if (code > 0xFF) output.Add((byte)(code >> 8));
        output.Add((byte)code);
    }
}
