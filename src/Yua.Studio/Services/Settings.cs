using System.Text.Json;

namespace Yua.Studio.Services;

/// <summary>User settings, stored as JSON in the user's application-data folder.</summary>
public sealed class Settings
{
    public string DatFolder { get; set; } = "";
    public string SheetFolder { get; set; } = "";
    public string OutFolder { get; set; } = "";
    public string FontFolder { get; set; } = "";
    public string FontName { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string ExeOutFolder { get; set; } = "";
    public string Language { get; set; } = "";
    public string LastSheet { get; set; } = "";
    public string LastLine { get; set; } = "";

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YuaStudio", "settings.json");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception)
        {
            // A corrupt settings file must never prevent the app from starting.
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch (IOException)
        {
            // Not being able to remember folders is not worth interrupting the user.
        }
    }
}
