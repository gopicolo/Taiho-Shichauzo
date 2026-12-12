# Script format

The game's dialogue lives in 95 `*.DAT` script files. This page describes what YUA Studio
relies on. Everything here was checked against all 95 files: extracting and rebuilding any
script without edits gives back the original byte for byte (`yua selftest`).

## Container

Every byte on disc is XORed with `0xFF`. After undoing it:

| Offset | Size | Meaning |
|---|---|---|
| 0 | 1 | scene count `n` |
| 1 | 4 × n | scene offsets, little-endian, relative to the end of this header |
| 1 + 4n | … | scene bodies |

The table has two quirks:

* **Duplicates.** An offset equal to the next entry is an empty scene. When text lengths
  change, its offset has to follow the next scene.
* **Placeholders.** A scene ends at the next *strictly greater* offset. If there is none, only
  the largest offset runs to the end of the file; any other entry is an unused slot whose
  stored value is written back unchanged.

## Tokens

Scenes are split into **text** and **control** runs:

| Bytes | Class |
|---|---|
| `0x81–0x9F`, `0xE0–0xFC` | first byte of a 2-byte Shift-JIS character (**text**) |
| `0xA1–0xDF` | half-width katakana (**text**) |
| an opcode letter and its argument bytes | **control**, whatever the argument values |
| anything else | **control** |

The argument lengths come from the game's interpreter (see [opcodes.md](opcodes.md)).
Without them, arguments ≥ `0x81` were read as text: 3,790 runs couldn't be decoded and some
dialogue lines disappeared from the sheets. With them, only 3 undecodable runs remain in the
whole game. The rule only changes which bytes are shown as text: rebuilding is byte-exact
either way.

## Disc layout

`extract`, `repack` and `selftest` look for scripts in the chosen folder and all its subfolders,
picking files by name (`01DX_01.DAT`, `06ZX_01.DAT`, `END2.DAT`, `PMDX_0_0.DAT`, `PTM_ST00.DAT`, …),
so fonts and other data files are ignored. `repack` writes each script into the same folder it came
from, so pointing the input at the extracted disc gives an output tree (`DATA/EDATA`, `DATA/EDATA2`,
…) that mirrors the disc. With a flat folder of scripts, the folder comes from the path table in the
executable; scripts it does not name stay at the top of the output and are reported.

## Translation sheets

`yua extract` writes one UTF-8 sheet per script, a recipe in `.recipes/` mapping each line to
its tokens, and `names.txt`:

```
----- Scene 1 -----
[L0006] 【亮介】「‥ここか‥%W(30)よし‥」
>> 「...So this is it...%W(30)Alright...」
[L0013] <choice> ‥‥いい香りだな%R気にすることもないか
>> What a nice smell...%RNothing to worry about.
```

* **Names.** The original shows the speaker as `【Name】`, but the translation is only what is
  said. Each name is translated once in `names.txt` (`亮介 = Ryousuke`), and repacking writes
  it into every name plate, including lines that aren't translated yet. Starting a translation
  with `【Other】` overrides the name for that line only. The game has 126 speaker names across
  13,700 name plates.
* **Choices.** `<choice>` lines are the options of a menu, one per line. Keep the same number
  of `%R`-separated lines; the targets come from the `B` opcode and never change.
* **Captions.** `<caption>` lines are banners at the top of the screen (technically a menu
  with one option). One line only; up to 288 px fits inside the banner frame (the longest original caption).
* **Markers.** `%R` may be added, removed or moved freely, also next to a pause (`%R%W(5)`
  can become `%W(5)` with the break elsewhere): the translation's breaks replace the
  original ones. `%W` (pause), `%S` (short pause), `%U` (color) and `%V` (voice cue) are
  free too: keep, move, change or delete them. Kept as extracted, the original control bytes
  are reused; otherwise the whole line is written as one text block with the markers inline
  (the renderer reads them there). Executable texts are the exception: their markers stay.
* **Characters.** ASCII letters, digits and common punctuation are written as fullwidth
  Shift-JIS (`A` → `Ａ`), which the game's fonts can draw. Any other character is written as
  plain Shift-JIS.

Speaker names and choice lists are found from the script structure, not from text length:
a block `A T [U n] … E D` followed by `T S` is a name plate, unless the text after it ends in
a menu command: `E B` or `E I` make it a list of options, `E P 00 5A`–`5F` a caption banner.
A name plate can come right before a caption (`A T name E D … A T caption E D … T S`); the
name then belongs to the line after the caption.

**Re-extracting keeps your work.** When the sheet folder already has sheets, `extract` copies
everything to `backup/<date>/` and carries each translation into the new sheet, matching lines
by their original text (ignoring the speaker tag) in order. Lines that can't be placed are
listed in `backup/<date>/UNMATCHED.txt`. A translated entry in `names.txt` that turns out not
to be a name is moved to the line it really belongs to.

On repack, control bytes always come from the original script. Only text tokens are replaced,
and the scene table is recomputed. `yua selftest` checks every script: rebuilt from its
tokens, and extracted, filled back with its own text (with and without name tags) and
repacked, it must come out byte-identical.

## Executable texts (`SLPM_EXE.txt`)

Menus, help boxes, e-mails, item names, save screens and place names live inside
`SLPM_867.82` itself. `extract` reads them when the executable is in the scripts folder (or
picked in the Executable tab) and writes the `SLPM_EXE` sheet; the Executable tab's patch button
(`yua patch-exe EXE OUT SHEETS`) writes the translations back while applying the VWF patch.

* Markup: as in the scripts, except that the color code is `U` plus an ASCII digit; the line
  feeds/tabs left over from the source code are dropped.
* Every text is reached through a pointer table. A translation that fits the original bytes is
  written in place; a longer one is moved to a pool appended to the executable and the table is
  pointed at it. The game clears the end of its image at boot (BSS), so a small start-up stub
  copies the pool to free RAM at `0x801D8000` first. The executable grows by the size of the
  pool (about 16 KB for a full translation).
* `<cells N>` lines (e-mails, item list, save/memory-card screens, disc messages) are drawn in
  fixed 16 px cells by renderers the VWF patch doesn't cover: at most N characters per line, and
  fixed-length texts are padded with spaces automatically. The other texts use the patched
  dialogue renderer: 320 px per line, like the scripts.
* Untranslated lines keep their original bytes, and patching restores everything first, so the
  same (already patched) executable can be patched again at any time.
