using Yua.Core;
using Yua.Core.Font;
using Yua.Core.Patching;

const string Usage = """
    yua - You're Under Arrest (PS1) translation toolkit

    Usage:
      yua selftest  <dat-folder>
      yua extract   <dat-folder> <sheet-folder>
      yua repack    <dat-folder> <sheet-folder> <output-folder>
      yua check     <sheet-folder> <JIS_x.DAT>
      yua patch-exe <SLPM_867.82|SLPM_867.83> <output-file> [sheet-folder]
                    (with a sheet folder, the translated SLPM_EXE texts are written in too)
    """;

void Log(LogLevel level, string message)
{
    Console.ForegroundColor = level switch
    {
        LogLevel.Success => ConsoleColor.Green,
        LogLevel.Warning => ConsoleColor.Yellow,
        LogLevel.Error => ConsoleColor.Red,
        _ => ConsoleColor.Gray,
    };
    Console.WriteLine(message);
    Console.ResetColor();
}

int Fail(string message)
{
    Log(LogLevel.Error, message);
    return 2;
}

if (args.Length == 0) { Console.WriteLine(Usage); return 1; }

try
{
    return (args[0], args.Length) switch
    {
        ("selftest", 2) => Batch.SelfTest(args[1], Log) == 0 ? 0 : 1,
        ("extract", 3) => Batch.Extract(args[1], args[2], Log) == 0 ? 0 : 1,
        ("repack", 4) => Batch.Repack(args[1], args[2], args[3], Log) == 0 ? 0 : 1,
        ("check", 3) => Batch.CheckWidths(args[1], JisFont.Load(args[2]), Log) == 0 ? 0 : 1,
        ("patch-exe", 3) => PatchExe(args[1], args[2]),
        ("patch-exe", 4) => PatchExe(args[1], args[2], args[3]),
        _ => Fail(Usage),
    };
}
catch (Exception ex)
{
    return Fail(ex.Message);
}

int PatchExe(string input, string output, string? sheets = null)
{
    var result = Batch.PatchExe(File.ReadAllBytes(input), sheets, Log, out var patched);
    if (result == VwfPatch.Result.UnknownExecutable)
        return Fail("Unknown executable. Use the original SLPM_867.82 (disc 1) or SLPM_867.83 (disc 2).");
    File.WriteAllBytes(output, patched);
    Log(LogLevel.Success, result switch
    {
        VwfPatch.Result.Upgraded => $"Older VWF patch upgraded to the current version: {output}",
        VwfPatch.Result.AlreadyPatched => $"VWF patch was already there: {output}",
        _ => $"VWF patch applied: {output}",
    });
    return 0;
}
