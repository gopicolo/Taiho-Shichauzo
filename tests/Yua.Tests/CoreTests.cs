using Yua.Core;
using Yua.Core.Font;
using Yua.Core.Patching;
using Yua.Core.Script;
using Yua.Core.Text;
using Yua.Core.Translation;

namespace Yua.Tests;

public class TextTests
{
    [Fact]
    public void AsciiBecomesFullwidth() =>
        Assert.Equal(new byte[] { 0x82, 0x60, 0x82, 0x82, 0x81, 0x40, 0x82, 0x4F }, FullwidthMap.EncodeText("Ab 0"));

    [Fact]
    public void HyphenUsesTheHyphenGlyph() =>
        Assert.Equal(new byte[] { 0x81, 0x5D }, FullwidthMap.EncodeText("-"));

    [Fact]
    public void JapaneseIsKept() =>
        Assert.Equal(new byte[] { 0x82, 0xA0 }, FullwidthMap.EncodeText("あ"));

    [Fact]
    public void UnmappableCharacterIsRejected() =>
        Assert.Throws<TranslationException>(() => FullwidthMap.EncodeText("😀"));

    [Fact]
    public void FullwidthConvertsBackToPlain() =>
        Assert.Equal("Hello, world-", FullwidthMap.ToPlain("Ｈｅｌｌｏ，　ｗｏｒｌｄ‐".Replace('‐', '‐')));

    [Fact]
    public void ShiftJisDecodesKanaAndKanji() =>
        Assert.Equal("ｱ警察", ShiftJis.TryDecode(new byte[] { 0xB1, 0x8C, 0x78, 0x8E, 0x40 }));
}

public class MarkerTests
{
    [Fact]
    public void FreeLineBreaksStayInsideAFragment()
    {
        var (parts, gaps) = Markers.SplitAtGaps("a%Rb%W(30)c", ["%W(30)"], "L0001");
        Assert.Equal(["a%Rb", "c"], parts);
        Assert.Equal(["%W(30)"], gaps);
    }

    [Theory]
    [InlineData("a%W(5)b")]          // break removed next to the pause
    [InlineData("a%W(5)%Rb")]        // moved after it
    [InlineData("a%R%W(5)b")]        // as extracted
    public void LineBreaksNextToAPauseAreFree(string text)
    {
        var (_, gaps) = Markers.SplitAtGaps(text, ["%R%W(5)"], "L0001");
        Assert.Equal(Markers.EncodeGroup(gaps[0]), Markers.EncodeGroup(gaps[0])); // encodes
        Assert.Equal(text.Contains("%R") ? 4 : 3, Markers.EncodeGroup(gaps[0]).Length);
    }

    [Fact]
    public void MarkerGroupsEncodeBackToTheOriginalBytes()
    {
        byte[] original = [0x52, 0x57, 0x00, 0x1E, 0x55, 0x01, 0x56, 1, 2, 3, 4, 5, 6, 0x53, 0x02];
        Assert.Equal(original, Markers.EncodeGroup(string.Concat(Markers.ParseEmbedded(original)!)));
    }

    [Theory]
    [InlineData("a b")]                 // removed
    [InlineData("a%W(31)b")]            // changed
    [InlineData("a%W(30)b%S(2)c")]      // added
    public void ProtectedMarkersMustMatch(string text) =>
        Assert.Throws<TranslationException>(() => Markers.SplitAtGaps(text, ["%W(30)"], "L0001"));

    [Fact]
    public void NameTagIsSplit()
    {
        Assert.True(Markers.TrySplitName("【Natsumi】「Hi」", out var name, out var body));
        Assert.Equal("Natsumi", name);
        Assert.Equal("「Hi」", body);
    }

    [Fact]
    public void EmbeddedMarkersAreDecoded() =>
        Assert.Equal(["%R", "%W(30)", "%U(1)"], Markers.ParseEmbedded([0x52, 0x57, 0x00, 0x1E, 0x55, 0x01]));

    [Fact]
    public void VisualLinesDropPauses() =>
        Assert.Equal(["ab", "c"], Markers.VisualLines("a%W(5)b%Rc"));
}

public class DatFileTests
{
    private static byte[] Script(params byte[][] scenes)
    {
        var body = scenes.SelectMany(s => s).ToArray();
        var header = new List<byte> { (byte)scenes.Length };
        int offset = 0;
        foreach (var s in scenes)
        {
            header.AddRange(BitConverter.GetBytes((uint)offset));
            offset += s.Length;
        }
        return [.. header, .. body];
    }

    [Fact]
    public void TokenizerSeparatesTextAndControl()
    {
        var tokens = DatFile.Tokenize(new byte[] { 0x54, 0x53, 0x02, 0x82, 0xA0, 0xB1, 0x45 });
        Assert.Equal([TokenKind.Control, TokenKind.Text, TokenKind.Control], tokens.Select(t => t.Kind));
        Assert.Equal(new byte[] { 0x82, 0xA0, 0xB1 }, tokens[1].Bytes);
    }

    [Fact]
    public void RebuildIsLossless()
    {
        var decoded = Script([0x54, 0x53, 0x02, 0x82, 0xA0, 0x45], [0x41, 0x82, 0xA2, 0x45]);
        Assert.Equal(decoded, DatFile.Parse(decoded).Build());
    }

    [Fact]
    public void OffsetsFollowEditedLengths()
    {
        var file = DatFile.Parse(Script([0x82, 0xA0, 0x45], [0x41]));
        file.Scenes[0][0].Bytes = [0x82, 0xA0, 0x82, 0xA2];
        var rebuilt = file.Build();
        Assert.Equal(5u, BitConverter.ToUInt32(rebuilt, 5)); // second scene moved by 2 bytes
    }
}

public class FontTests
{
    private static JisFont FontWith(ushort code, ushort[] rows)
    {
        var data = new byte[140000];
        var font = new JisFont("test", data);
        int offset = font.GlyphOffset(code);
        for (int r = 0; r < 16; r++) BitConverter.GetBytes(rows[r]).CopyTo(data, offset + r * 2);
        return font;
    }

    [Fact]
    public void GlyphIndexMatchesTheGame()
    {
        var font = new JisFont("test", new byte[140000]);
        Assert.Equal(0, font.GlyphOffset(0x8140));
        Assert.Equal(0x3E * 32, font.GlyphOffset(0x817E));
        Assert.Equal(0x3F * 32, font.GlyphOffset(0x8180)); // trail byte 0x7F doesn't exist
        Assert.Equal(188 * 32, font.GlyphOffset(0x8240));
    }

    [Fact]
    public void LatinUsesItsInkWidthPlusSpacing()
    {
        var rows = new ushort[16];
        rows[5] = 0b0000_0111_1000_0000; // columns 7..10
        var font = FontWith(0x8260, rows);
        Assert.Equal((7, 4 + JisFont.LetterSpacing), font.Metrics(0x8260));
    }

    [Fact]
    public void SpaceAndKanji()
    {
        var font = new JisFont("test", new byte[140000]);
        Assert.Equal(JisFont.SpaceWidth, font.Metrics(0x8140).Advance);
        Assert.Equal(16, font.Metrics(0x88A0).Advance);
    }
}

public class PatchTests
{
    [Fact]
    public void UnknownExecutableIsRejected() =>
        Assert.Equal(VwfPatch.Result.UnknownExecutable, VwfPatch.Apply(new byte[VwfPatch.OriginalSize], out _));
}

public class HyphenTests
{
    [Fact]
    public void StrayHyphenPixelIsCleared()
    {
        var data = new byte[0x40000];
        data[29 * 32 + 7 * 2] = 0xF1; // "#...####": stray pixel at x = 0, dash from x = 4
        var font = new Yua.Core.Font.JisFont("JIS_H", data);
        var m = font.Metrics(0x815D);
        Assert.Equal(4, m.FirstColumn);
        Assert.Equal(4 + Yua.Core.Font.JisFont.LetterSpacing, m.Advance);
    }
}

public class AsciiCoverageTests
{
    [Fact]
    public void EveryPrintableAsciiCharacterIsDoubleByte()
    {
        for (char c = ' '; c <= '~'; c++)
            Assert.Equal(2, Yua.Core.Text.FullwidthMap.EncodeText(c.ToString()).Length);
        Assert.Equal(new byte[] { 0x81, 0x60 }, Yua.Core.Text.FullwidthMap.EncodeText("~"));
        Assert.Equal(new byte[] { 0x81, 0x5E }, Yua.Core.Text.FullwidthMap.EncodeText("/"));
    }
}
