<p align="center"><img src="docs/images/icon.png" width="96" alt=""></p>

<h1 align="center">YUA Studio</h1>

<p align="center">
Translation toolkit for <b>You're Under Arrest</b> (逮捕しちゃうぞ, PlayStation, SLPM-86780).<br>
Extract the scripts, translate them in a live-preview editor, repack them, and patch the game
with a variable-width font.
</p>

---

## Features

* **Lossless script tools.** The 95 `*.DAT` scripts are extracted to plain-text sheets and
  rebuilt byte for byte. Control codes always come from the original files, so a translation
  can't break the script logic.
* **Name glossary.** The game's 126 speaker names are translated once and applied to all
  ~13,700 name plates. Sheets only contain what is said.
* **Choice menus** are detected from the script structure and checked: same number of options,
  one per line.
* **Executable texts.** Menus, help boxes, e-mails and place names stored in the executable
  are extracted to their own sheet (`SLPM_EXE`) and written back; longer texts are relocated.
* **Checks before repacking.** Line, caption and name-plate widths, characters the game can't
  print, and choice structure. Pause/color markers are free: keep, move or delete them.
* **Editor** with a pixel-accurate preview of the in-game text box (same font, same widths),
  live checks for markers and line width, progress per script, search, filters and keyboard
  navigation.
* **Variable-width font patch** for the executable. Latin text is drawn proportionally
  instead of in 16 px cells, with no font editing and no change to the script format.
* **Command-line tool** (`yua`) for automation and CI.
* English and Brazilian Portuguese interface.

![YUA Studio editor](docs/images/screenshot-editor.png)

![Name glossary](docs/images/screenshot-names.png)

| Before | After |
|---|---|
| ![original](docs/images/before.png) | ![vwf](docs/images/after.png) |

## Download

Get the latest build from [Releases](../../releases): `YuaStudio-win-x64.zip` (no .NET
install needed), or build from source.

You need your own copy of the game. This repository contains no game data.

## Quick start

1. Copy these files from the game disc:
   * the scripts (`*.DAT`) → e.g. `Input/`
   * the executable `SLPM_867.82` (disc 1) or `SLPM_867.83` (disc 2). They are identical.
   * optional, for the preview: the `DATA/FONT` folder (`JIS_A.DAT` … `JIS_K.DAT`). The
     game's fonts aren't changed; YUA Studio finds the folder by itself if it is near the
     others.
2. Open **YUA Studio** and, in the **Project** tab, pick the original-scripts, sheets and
   output folders.
3. Click **Extract to sheets** once.
4. Translate the speaker names in the **Names** tab.
5. Translate in the **Editor** tab:

   | Key | Action |
   |---|---|
   | <kbd>Enter</kbd> | line break (`%R`) |
   | <kbd>Ctrl</kbd>+<kbd>Enter</kbd> | save and jump to the next pending line |
   | <kbd>Ctrl</kbd>+<kbd>↑</kbd>/<kbd>↓</kbd> | previous / next line |
   | <kbd>Ctrl</kbd>+<kbd>S</kbd> | save |

6. Click **Repack** to build the translated scripts in the output folder.
7. In the **Executable** tab, apply the VWF patch.
8. Put the new files back into the disc image (for example with CDMage: right-click a file →
   *Import File*). The executable keeps its size; translated scripts usually grow, so rebuild
   the image if a file no longer fits.

Sheets are plain UTF-8 text, so you can also edit them in any editor or track them with git.
See [docs/script-format.md](docs/script-format.md) for the markers (`%R`, `%W(n)`…).

## Command line

```
yua selftest  <dat-folder>                          check extract/rebuild is lossless
yua extract   <dat-folder> <sheet-folder>           create sheets + recipes
yua repack    <dat-folder> <sheet-folder> <out>     build translated scripts
yua check     <sheet-folder> <JIS_x.DAT>            report overflowing lines/names and bad characters
yua patch-exe <SLPM_867.82> <output-file> [sheets]  apply the VWF patch (+ SLPM_EXE texts)
```

## Building

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download).

```
dotnet build -c Release
dotnet run --project src/Yua.Studio
dotnet publish src/Yua.Studio -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

| Project | Contents |
|---|---|
| `src/Yua.Core` | script container, tokenizer, sheets, font metrics, executable patch |
| `src/Yua.Cli` | `yua` command-line tool |
| `src/Yua.Studio` | desktop app (Avalonia) |
| `tests/Yua.Tests` | unit tests; set `YUA_GAME_DATA` to also run against the real scripts |
| `patch/` | MIPS source of the VWF patch and the script that assembles it |

## Documentation

* [Script format](docs/script-format.md): container, tokens, sheets, names and choices
* [Opcodes](docs/opcodes.md): every script command and inline marker
* [Variable-width font](docs/vwf.md): how the game draws text and what the patch changes
* [Executable texts](docs/executable-texts.md): texts inside SLPM_867.82, how they are found and relocated
* [Translating](docs/translating.md): size limits, characters, kanji substitutes, unused scripts
* [Reverse-engineering notes](docs/reverse-engineering.md): memory map, functions and findings

## License

[MIT](LICENSE). *You're Under Arrest* is © its respective owners; this project is an
unofficial fan tool and ships no game assets.
