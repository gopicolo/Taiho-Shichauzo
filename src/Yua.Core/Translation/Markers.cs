using System.Text.RegularExpressions;
using Yua.Core.Text;

namespace Yua.Core.Translation;

/// <summary>
/// Inline control markers shown in translation sheets:
/// <c>%R</c> line break, <c>%W(n)</c> timed pause, <c>%S(n)</c> short pause,
/// <c>%U(n)</c> text color, <c>%V(hex)</c> portrait/voice cue.
/// All of them may be added, removed, moved or changed: they are cosmetic (timing and color),
/// so the translator decides. When the pauses/colors/cues are kept as extracted, the original
/// control tokens are reused; otherwise the whole line is written as one text block with the
/// markers inline.
/// </summary>
public static partial class Markers
{
    [GeneratedRegex(@"(?:%[RWUSV](?:\([0-9a-fA-F]+\))?)+")]
    private static partial Regex MarkerGroupRegex();

    [GeneratedRegex(@"^(?:%R)+$")]
    private static partial Regex BareBreakRegex();

    [GeneratedRegex(@"^【(.*?)】(.*)$", RegexOptions.Singleline)]
    private static partial Regex NameRegex();

    [GeneratedRegex(@"%[WSU]\(\d+\)|%V\([^)]*\)")]
    private static partial Regex NonBreakMarkerRegex();

    public static bool IsBareBreakGroup(string group) => BareBreakRegex().IsMatch(group);

    /// <summary>Splits <c>【Name】rest</c>. Returns false if there is no name tag.</summary>
    public static bool TrySplitName(string text, out string name, out string body)
    {
        var m = NameRegex().Match(text);
        if (!m.Success) { name = ""; body = text; return false; }
        name = m.Groups[1].Value;
        body = m.Groups[2].Value;
        return true;
    }

    /// <summary>Text as the player sees it, one string per on-screen line.</summary>
    public static string[] VisualLines(string body) =>
        body.Split("%R").Select(p => NonBreakMarkerRegex().Replace(p, "")).ToArray();

    /// <summary>
    /// Decodes a control token that only contains inline markers. Returns null if anything
    /// else is in it (then it's a real block boundary, not punctuation inside a line).
    /// </summary>
    public static List<string>? ParseEmbedded(byte[] b)
    {
        var output = new List<string>();
        int i = 0, n = b.Length;
        while (i < n)
        {
            switch (b[i])
            {
                case 0x52:
                    output.Add("%R"); i += 1; break;
                case 0x55 when i + 1 < n:
                    output.Add($"%U({b[i + 1]})"); i += 2; break;
                case 0x53 when i + 1 < n:
                    output.Add($"%S({b[i + 1]})"); i += 2; break;
                case 0x57 when i + 2 < n:
                    output.Add($"%W({(b[i + 1] << 8) | b[i + 2]})"); i += 3; break;
                case 0x56 when i + 6 < n:
                    output.Add($"%V({Convert.ToHexString(b, i + 1, 6).ToLowerInvariant()})"); i += 7; break;
                default:
                    return null;
            }
        }
        return output;
    }

    /// <summary>Encodes text that may contain freely added <c>%R</c> breaks (byte 0x52).</summary>
    public static byte[] EncodeWithBreaks(string text)
    {
        var output = new List<byte>();
        var parts = text.Split("%R");
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) output.Add(0x52);
            output.AddRange(FullwidthMap.EncodeText(parts[i]));
        }
        return output.ToArray();
    }

    [GeneratedRegex(@"%R|%W\((\d+)\)|%S\((\d+)\)|%U\((\d+)\)|%V\(([0-9a-fA-F]{12})\)")]
    private static partial Regex SingleMarkerRegex();

    /// <summary>A marker group without its line breaks: the part that must match the original.</summary>
    public static string WithoutBreaks(string group) => group.Replace("%R", "");

    /// <summary>Encodes a marker group (e.g. <c>%W(5)%R</c>) back to control bytes.</summary>
    public static byte[] EncodeGroup(string group)
    {
        var output = new List<byte>();
        foreach (Match m in SingleMarkerRegex().Matches(group))
        {
            if (m.Value == "%R") output.Add(0x52);
            else if (m.Groups[1].Success) { int n = int.Parse(m.Groups[1].Value); if (n > 0xFFFF) throw new OverflowException(); output.AddRange([0x57, (byte)(n >> 8), (byte)n]); }
            else if (m.Groups[2].Success) output.AddRange([0x53, byte.Parse(m.Groups[2].Value)]);
            else if (m.Groups[3].Success) output.AddRange([0x55, byte.Parse(m.Groups[3].Value)]);
            else { output.Add(0x56); output.AddRange(Convert.FromHexString(m.Groups[4].Value)); }
        }
        return output.ToArray();
    }

    /// <summary>
    /// Splits a translated line at the original pauses/colors/cues (<c>%W %S %U %V</c>) when
    /// they appear in the same order with the same values. Line breaks are free everywhere,
    /// including next to those markers, so each gap is returned as the translator typed it.
    /// Returns null when the markers differ from the original (added, removed or changed);
    /// the line is then written with <see cref="EncodeInline"/>.
    /// </summary>
    public static (List<string> Fragments, List<string> Gaps)? TrySplitAtGaps(string text, IReadOnlyList<string> expectedGaps)
    {
        var fragments = new List<string>();
        var gaps = new List<string>();
        var current = new System.Text.StringBuilder();
        int lastEnd = 0;
        foreach (Match m in MarkerGroupRegex().Matches(text))
        {
            current.Append(text, lastEnd, m.Index - lastEnd);
            string group = m.Value;
            if (IsBareBreakGroup(group))
            {
                current.Append(group);
            }
            else
            {
                int gap = gaps.Count;
                if (gap >= expectedGaps.Count || WithoutBreaks(group) != WithoutBreaks(expectedGaps[gap]))
                    return null;
                fragments.Add(current.ToString());
                gaps.Add(group);
                current.Clear();
            }
            lastEnd = m.Index + m.Length;
        }
        current.Append(text, lastEnd, text.Length - lastEnd);
        fragments.Add(current.ToString());
        if (gaps.Count != expectedGaps.Count) return null;
        return (fragments, gaps);
    }

    /// <summary>Strict form of <see cref="TrySplitAtGaps"/>, for texts with a fixed layout
    /// (executable texts), where the markers must stay as extracted.</summary>
    /// <exception cref="TranslationException">A marker was added, removed or changed.</exception>
    public static (List<string> Fragments, List<string> Gaps) SplitAtGaps(string text, IReadOnlyList<string> expectedGaps, string lineId) =>
        TrySplitAtGaps(text, expectedGaps) ?? throw new TranslationException(
            $"{lineId}: %W/%S/%U/%V must stay as extracted here ({string.Join(" ", expectedGaps.Select(WithoutBreaks))}); only %R can change.");

    /// <summary>
    /// Encodes a whole line with every marker inline (<c>%R %W %S %U %V</c> become their
    /// control bytes inside the text block, which the renderer understands).
    /// </summary>
    /// <exception cref="TranslationException">A marker value is out of range or a character can't be encoded.</exception>
    public static byte[] EncodeInline(string text, string lineId)
    {
        var output = new List<byte>();
        int lastEnd = 0;
        foreach (Match m in SingleMarkerRegex().Matches(text))
        {
            output.AddRange(FullwidthMap.EncodeText(text[lastEnd..m.Index]));
            try { output.AddRange(EncodeGroup(m.Value)); }
            catch (OverflowException)
            {
                throw new TranslationException($"{lineId}: {m.Value} is out of range (%S/%U go up to 255, %W up to 65535).");
            }
            lastEnd = m.Index + m.Length;
        }
        output.AddRange(FullwidthMap.EncodeText(text[lastEnd..]));
        return output.ToArray();
    }
}
