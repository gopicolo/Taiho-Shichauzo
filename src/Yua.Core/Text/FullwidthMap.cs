using System.Text;

namespace Yua.Core.Text;

/// <summary>
/// Maps plain ASCII typed by the translator to the fullwidth Shift-JIS characters the
/// game's font can draw (Ａ, ｂ, ０, ！ ...). Every code here was checked against a glyph
/// dump of the game's JIS_*.DAT fonts.
/// </summary>
public static class FullwidthMap
{
    private static readonly Dictionary<char, ushort> ToCode = Build();
    private static readonly Dictionary<ushort, char> FromCode = BuildReverse();

    private static Dictionary<char, ushort> Build()
    {
        var map = new Dictionary<char, ushort>();
        for (int i = 0; i < 10; i++) map[(char)('0' + i)] = (ushort)(0x824F + i);
        for (int i = 0; i < 26; i++) map[(char)('A' + i)] = (ushort)(0x8260 + i);
        for (int i = 0; i < 26; i++) map[(char)('a' + i)] = (ushort)(0x8281 + i);
        map[' '] = 0x8140;
        map['!'] = 0x8149;
        map['"'] = 0x8168;
        map['\''] = 0x8166;
        map[','] = 0x8143;
        map['.'] = 0x8144;
        map[':'] = 0x8146;
        map[';'] = 0x8147;
        map['?'] = 0x8148;
        map['-'] = 0x815D; // hyphen; 0x814C is an acute accent in JIS X 0208
        map['/'] = 0x815E; // fullwidth solidus (0x8152 is the iteration mark ヽ)
        map['('] = 0x8169;
        map[')'] = 0x816A;
        // No fullwidth form in the game's character set: use the closest JIS X 0208 glyph,
        // otherwise these would be written as single bytes the game doesn't draw.
        map['~'] = 0x8160; // wave dash 〜, as in すいませ〜ん
        map['`'] = 0x814D;
        map['{'] = 0x816F;
        map['}'] = 0x8170;
        map['|'] = 0x8162;
        map['['] = 0x816D;
        map[']'] = 0x816E;
        map['\\'] = 0x815F;
        map['^'] = 0x814F;
        map['_'] = 0x8151;
        map['#'] = 0x8194;
        map['$'] = 0x8190;
        map['%'] = 0x8193; // only reached when it isn't part of a %R/%W(..) marker
        map['&'] = 0x8195;
        map['*'] = 0x8196;
        map['+'] = 0x817B;
        map['<'] = 0x8183;
        map['='] = 0x8181;
        map['>'] = 0x8184;
        map['@'] = 0x8197;
        return map;
    }

    private static Dictionary<ushort, char> BuildReverse()
    {
        var reverse = ToCode.ToDictionary(kv => kv.Value, kv => kv.Key);
        reverse[0x814C] = '-'; // sheets written by older tool versions used the wrong code
        return reverse;
    }

    public static bool TryGetCode(char c, out ushort code) => ToCode.TryGetValue(c, out code);

    /// <summary>Converts fullwidth characters back to ASCII, for display and search only.</summary>
    public static string ToPlain(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            var code = ShiftJis.TryGetCode(c);
            if (code is > 0xFF && FromCode.TryGetValue(code.Value, out char plain))
                sb.Append(plain);
            else
                sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Encodes translated text. ASCII in the map becomes fullwidth; anything else (Japanese
    /// left untranslated) is encoded as regular Shift-JIS.
    /// </summary>
    /// <exception cref="TranslationException">A character can't be represented.</exception>
    public static byte[] EncodeText(string text)
    {
        var output = new List<byte>(text.Length * 2);
        foreach (char c in text)
        {
            if (TryGetCode(c, out ushort code))
            {
                ShiftJis.AppendCode(output, code);
                continue;
            }
            var sjis = ShiftJis.TryGetCode(c)
                ?? throw new TranslationException(
                    $"Character '{c}' (U+{(int)c:X4}) has no fullwidth mapping and isn't valid Shift-JIS.");
            ShiftJis.AppendCode(output, sjis);
        }
        return output.ToArray();
    }

    /// <summary>Two-byte code used to draw <paramref name="c"/>, or null if it has none.</summary>
    public static ushort? GlyphCode(char c)
    {
        if (TryGetCode(c, out ushort code)) return code;
        var sjis = ShiftJis.TryGetCode(c);
        return sjis is > 0xFF ? sjis : null;
    }
}
