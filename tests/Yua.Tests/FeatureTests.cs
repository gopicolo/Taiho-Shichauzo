using Yua.Core;
using Yua.Core.Font;
using Yua.Core.Translation;

namespace Yua.Tests;

public class NameGlossaryTests
{
    [Fact]
    public void SaveAndLoadKeepTranslationsAndCounts()
    {
        var dir = Directory.CreateTempSubdirectory("yua");
        try
        {
            var path = Path.Combine(dir.FullName, NameGlossary.FileName);
            var g = new NameGlossary();
            g.SetCounts(new Dictionary<string, int> { ["亮介"] = 10, ["葵"] = 3 });
            g.SetTranslation(g.Names[0], "Ryousuke");
            g.Save(path);

            var loaded = NameGlossary.Load(path);
            Assert.Equal("Ryousuke", loaded.Translate("亮介"));
            Assert.Null(loaded.Translate("葵"));
            Assert.Equal(10, loaded.Names.First(n => n.Original == "亮介").Count);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

public class ResolveTests
{
    private static RecipeEntry Entry(string? name, LineKind kind = LineKind.Dialogue, int options = 0) => new()
    {
        Kind = kind,
        NameRef = name is null ? null : new TokenRef(0, 1, null),
        NameText = name,
        OptionCount = options,
        Segments = [[new TokenRef(0, 3, null)]],
        ImportantGaps = [],
    };

    [Fact]
    public void BodyOnlyUsesTheGlossary() =>
        Assert.Equal((null, "「Hi」"), SheetConverter.Resolve(Entry("亮介"), "「Hi」"));

    [Fact]
    public void NameTagOverridesTheGlossary() =>
        Assert.Equal(("Boss", "「Hi」"), SheetConverter.Resolve(Entry("課長"), "【Boss】「Hi」"));

    [Fact]
    public void BracketedHeaderNamesAreRecognized() =>
        Assert.Equal(("【綿糸町】", "text"), SheetConverter.Resolve(Entry("【綿糸町】"), "【【綿糸町】】text"));

    [Fact]
    public void LinesWithoutSpeakerKeepBrackets() =>
        Assert.Equal((null, "【Note】x"), SheetConverter.Resolve(Entry(null), "【Note】x"));

    [Fact]
    public void ChoicesKeepTheirOptionCount()
    {
        var menu = Entry(null, LineKind.Choice, 2);
        Assert.Null(SheetConverter.Validate(menu, "L1", "Yes%RNo"));
        Assert.NotNull(SheetConverter.Validate(menu, "L1", "Yes%RNo%RMaybe"));
    }
}

public class FontLocatorTests
{
    [Fact]
    public void FindsTheFontFolderNextToTheScripts()
    {
        var root = Directory.CreateTempSubdirectory("yua");
        try
        {
            var scripts = Directory.CreateDirectory(Path.Combine(root.FullName, "DATA", "SCRIPT"));
            var fonts = Directory.CreateDirectory(Path.Combine(root.FullName, "DATA", "FONT"));
            File.WriteAllBytes(Path.Combine(fonts.FullName, "JIS_A.DAT"), [0]);
            Assert.Equal(fonts.FullName, FontLocator.Find(scripts.FullName));
        }
        finally
        {
            root.Delete(true);
        }
    }
}

public class CaptionAndMigrationTests
{
    [Fact]
    public void StaleUntranslatedNamesAreDropped()
    {
        var g = new NameGlossary();
        g.SetCounts(new Dictionary<string, int> { ["亮介"] = 5, ["いい香りが漂っている"] = 1, ["夏実"] = 2 });
        g.SetTranslation(g.Names.First(n => n.Original == "夏実"), "Natsumi");
        g.SetCounts(new Dictionary<string, int> { ["亮介"] = 6 });
        Assert.DoesNotContain(g.Names, n => n.Original == "いい香りが漂っている");
        // Typed work is never thrown away.
        Assert.Equal("Natsumi", g.Translate("夏実"));
    }

    [Fact]
    public void CaptionsAreASingleLine()
    {
        var entry = new RecipeEntry { Kind = LineKind.Caption, OptionCount = 1, Segments = [[new TokenRef(0, 1, null)]], ImportantGaps = [] };
        Assert.Null(SheetConverter.Validate(entry, "L1", "A pleasant fragrance fills the air."));
        Assert.NotNull(SheetConverter.Validate(entry, "L1", "A pleasant%Rfragrance"));
    }

    [Fact]
    public void TranslationsFollowTheirLinesIntoANewSheet()
    {
        var dir = Directory.CreateTempSubdirectory("yua");
        try
        {
            string Header(string body) => string.Join("\n", Sheet.Header) + "\n" + body;
            var old = Sheet.Parse(Path.Combine(dir.FullName, "old.txt"), Header(
                "[L0001] 亮介\n>> Ryousuke\n" +
                "[L0002] <choice> いい香りが漂っている\n>> A nice smell.\n" +
                "[L0003] 「ん？」\n>> 「Hm?」\n" +
                "[L0004] 【亮介】「どうも」\n>> 「Thanks.」\n" +
                "[L0005] 【夏実】「どうも」\n>> 「Thank you!」\n"));
            string path = Path.Combine(dir.FullName, "new.txt");
            File.WriteAllText(path, Header(
                "[L0001] <caption> いい香りが漂っている\n>> \n" +
                "[L0002] 【亮介】「ん？」\n>> \n" +
                "[L0003] 【亮介】「どうも」\n>> \n" +
                "[L0004] 【夏実】「どうも」\n>> \n"));
            var result = SheetMigration.Carry(old, Sheet.Load(path));
            var fresh = Sheet.Load(path).Entries;
            Assert.Equal(["A nice smell.", "「Hm?」", "「Thanks.」", "「Thank you!」"], fresh.Select(e => e.Translation));
            Assert.True(fresh[0].IsCaption);
            Assert.Equal(4, result.Carried);
            Assert.Equal("Ryousuke", Assert.Single(result.Unmatched).Translation);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

public class ScriptLayoutTests
{
    [Fact]
    public void RepackMirrorsTheDiscFolders()
    {
        var dir = Directory.CreateTempSubdirectory("yua");
        try
        {
            string Touch(params string[] parts)
            {
                string p = Path.Combine([dir.FullName, .. parts]);
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllBytes(p, [0]);
                return p;
            }
            Touch("disc", "DATA", "EDATA", "01DX_01.DAT");
            Touch("disc", "DATA", "PEVENT", "PMDX_0_0.DAT");
            Touch("disc", "DATA", "PEVENT2", "PMDX_0_0.DAT");
            Touch("disc", "DATA", "FONT", "JIS_A.DAT");
            Touch("disc", "DATA", "SATUEI.DAT");
            var found = Yua.Core.Script.ScriptLayout.Scan(Path.Combine(dir.FullName, "disc"));
            Assert.Equal(["01DX_01", "DATA_PEVENT2_PMDX_0_0", "DATA_PEVENT_PMDX_0_0"], found.Select(f => f.Name));
            Assert.Equal(Path.Combine("out", "DATA", "PEVENT2", "PMDX_0_0.DAT"),
                         Yua.Core.Script.ScriptLayout.OutputPath("out", found[1]));

            // A flat copy: folders come from the executable's path table when it names the file.
            Touch("flat", "08DX_01.DAT");
            Touch("flat", "PMDX_1_1.DAT");
            Touch("flat", "PMDX_4_0.DAT");
            Touch("flat", "PTM_ST00.DAT");
            var flat = Yua.Core.Script.ScriptLayout.Scan(Path.Combine(dir.FullName, "flat"));
            Assert.Equal("DATA/EDATA2", flat.Single(f => f.Name == "08DX_01").DiscFolder);
            Assert.Equal("DATA/PEVENT", flat.Single(f => f.Name == "PMDX_1_1").DiscFolder);  // event 7
            Assert.Equal("DATA/PEVENT2", flat.Single(f => f.Name == "PMDX_4_0").DiscFolder); // event 24
            Assert.Equal("", flat.Single(f => f.Name == "PTM_ST00").DiscFolder);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
