using Yua.Core.Script;
using Yua.Core.Translation;

namespace Yua.Tests;

/// <summary>
/// Runs only when YUA_GAME_DATA points at a folder with the game's original *.DAT scripts
/// (game data can't be committed).
/// </summary>
public class GameDataTests
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("YUA_GAME_DATA");

    public static IEnumerable<object[]> Scripts() =>
        Folder is null || !Directory.Exists(Folder)
            ? [["(set YUA_GAME_DATA)"]]
            : Directory.EnumerateFiles(Folder, "*.DAT").Order().Select(f => new object[] { f });

    [Theory]
    [MemberData(nameof(Scripts))]
    public void ExtractAndRepackWithoutChangesIsLossless(string path)
    {
        if (!File.Exists(path)) return;
        Assert.True(DatFile.SelfTest(path).Ok);

        var dir = Directory.CreateTempSubdirectory("yua");
        try
        {
            string sheet = Path.Combine(dir.FullName, "s.txt"), recipe = Path.Combine(dir.FullName, "r.json");
            SheetConverter.Extract(path, sheet, recipe);
            var loaded = Sheet.Load(sheet);
            // Putting every original line back as its own translation must not change a byte.
            var identity = loaded.Entries.ToDictionary(e => e.Id, e => e.Original);
            var rebuilt = SheetConverter.Repack(path, identity, Recipe.Load(recipe));
            Assert.Equal(File.ReadAllBytes(path), rebuilt);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

public class GameDataCaptionTests
{
    [Fact]
    public void CaptionsAreNotNamesAndTheSpeakerIsKept()
    {
        var folder = Environment.GetEnvironmentVariable("YUA_GAME_DATA");
        if (folder is null || !File.Exists(Path.Combine(folder, "01DX_01.DAT"))) return;
        var dir = Directory.CreateTempSubdirectory("yua");
        try
        {
            var counts = new Dictionary<string, int>();
            foreach (var (script, caption, said) in new[]
                     {
                         ("01DX_01", "いい香りが漂っている", "【亮介】「ん？」"),
                         ("03DX_02", "亮介は警察手帳を提示した", "【亮介】「すいません、"),
                     })
            {
                string sheet = Path.Combine(dir.FullName, script + ".txt");
                Yua.Core.Translation.SheetConverter.Extract(Path.Combine(folder, script + ".DAT"), sheet,
                                                             Path.Combine(dir.FullName, script + ".json"), counts);
                var entries = Yua.Core.Translation.Sheet.Load(sheet).Entries.ToList();
                int at = entries.FindIndex(e => e.Original == caption);
                Assert.True(at >= 0, $"{caption} not found");
                Assert.True(entries[at].IsCaption);
                Assert.StartsWith(said, entries[at + 1].Original);
            }
            // A caption shown on its own (A T text E D P 00 5D, no question after it).
            var own = Yua.Core.Translation.Sheet.Load(Path.Combine(dir.FullName, "01DX_01.txt")).Entries
                .Single(e => e.Original == "亮介は身動きがとれなくなった！！");
            Assert.True(own.IsCaption);
            Assert.DoesNotContain("いい香りが漂っている", counts.Keys);
            Assert.DoesNotContain("亮介は警察手帳を提示した", counts.Keys);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

public class GameDataExeTextTests
{
    [Fact]
    public void ExeTextsRoundTripAndFitInPlace()
    {
        var folder = Environment.GetEnvironmentVariable("YUA_GAME_DATA");
        string? exePath = folder is null ? null : Path.Combine(folder, "..", "..", "SLPM_867.82");
        if (exePath is null || !File.Exists(exePath)) return;
        var exe = File.ReadAllBytes(exePath);
        var dir = Directory.CreateTempSubdirectory("yua");
        try
        {
            string sheet = Path.Combine(dir.FullName, "SLPM_EXE.txt"), recipePath = Path.Combine(dir.FullName, "r.json");
            int n = Yua.Core.Exe.ExeTexts.Extract(exe, "SLPM_867.82", sheet, recipePath);
            Assert.True(n > 300);
            var recipe = Yua.Core.Translation.Recipe.Load(recipePath);
            var entries = Yua.Core.Translation.Sheet.Load(sheet).Entries;
            Assert.Contains(entries, e => e.Original.Contains("パトロール地域選択"));
            // Writing every original back as a "translation" gives the same bytes, minus the
            // line feeds/tabs left over from the source code.
            // A long translation is moved to the pool; restoring gives the original back.
            var place = entries.First(e => e.Original == "【神社】");
            var (grown, written, moved) = Yua.Core.Exe.ExeTexts.Apply(exe, recipe,
                new Dictionary<string, string> { [place.Id] = "【Shinto shrine by the river】" });
            Assert.Equal((1, 1), (written, moved));
            Assert.True(grown.Length > exe.Length);
            Assert.Equal(exe, Yua.Core.Exe.ExeTexts.Restore(grown, recipe));
            foreach (var e in entries)
            {
                var r = recipe.Entries[e.Id];
                var expected = Convert.FromHexString(r.OriginalHex!).Where(b => b is not (0x0A or 0x09)).ToArray();
                Assert.Equal(expected, Yua.Core.Exe.ExeTexts.Encode(r, Yua.Core.Translation.Sheet.Load(sheet).Entries.First(x => x.Id == e.Id).Original, e.Id));
            }
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

public class GameDataFreeMarkerTests
{
    [Theory]
    [InlineData("02DX_01")]
    [InlineData("PMDX_5_2")]
    public void MarkersCanBeRemovedOrChanged(string script)
    {
        var folder = Environment.GetEnvironmentVariable("YUA_GAME_DATA");
        string? path = folder is null ? null : Path.Combine(folder, script + ".DAT");
        if (path is null || !File.Exists(path)) return;
        var dir = Directory.CreateTempSubdirectory("yua");
        try
        {
            string sheet = Path.Combine(dir.FullName, "s.txt"), recipe = Path.Combine(dir.FullName, "r.json");
            SheetConverter.Extract(path, sheet, recipe);
            var entries = Sheet.Load(sheet).Entries.ToList();
            var withGaps = entries.Where(e => System.Text.RegularExpressions.Regex.IsMatch(e.Original, @"%[WSUV]")).ToList();
            Assert.NotEmpty(withGaps);
            // Every other line with markers: delete them all; the rest: change every value.
            var typed = new Dictionary<string, string>();
            for (int i = 0; i < withGaps.Count; i++)
            {
                var e = withGaps[i];
                var (name, body) = SheetConverter.Resolve(Recipe.Load(recipe).Entries[e.Id], e.Original);
                string b = body ?? "";
                b = i % 2 == 0
                    ? System.Text.RegularExpressions.Regex.Replace(b, @"%[WSU]\(\d+\)|%V\([0-9a-fA-F]+\)", "")
                    : System.Text.RegularExpressions.Regex.Replace(b, @"%([WSU])\((\d+)\)", m => $"%{m.Groups[1].Value}({int.Parse(m.Groups[2].Value) + 1})");
                typed[e.Id] = name is null ? b : $"【{name}】{b}";
            }
            foreach (var (id, text) in typed)
                Assert.Null(SheetConverter.Validate(Recipe.Load(recipe).Entries[id], id, text));
            var rebuilt = SheetConverter.Repack(path, typed, Recipe.Load(recipe));
            string outDat = Path.Combine(dir.FullName, script + ".DAT");
            File.WriteAllBytes(outDat, rebuilt);
            Assert.True(DatFile.SelfTest(outDat).Ok);
            // Extracting the result finds the same lines, with the text as typed.
            string sheet2 = Path.Combine(dir.FullName, "s2.txt");
            SheetConverter.Extract(outDat, sheet2, Path.Combine(dir.FullName, "r2.json"));
            var again = Sheet.Load(sheet2).Entries.ToDictionary(e => e.Id, e => e.Original);
            Assert.Equal(entries.Count, again.Count);
            foreach (var (id, text) in typed)
            {
                string got = again[id];
                string body = text.StartsWith('【') ? text[(text.IndexOf('】') + 1)..] : text;
                Assert.True(got.EndsWith(body), $"typed {body} | extracted {got}");
            }
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
