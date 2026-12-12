# Translating: limits and practical notes

What a translator needs to know beyond the sheet format ([script-format.md](script-format.md)).
Everything here was found while translating the whole game and testing it start to finish.

## Size limits

| Where | Limit | Checked by |
|---|---|---|
| Dialogue line | 320 px per on-screen line (VWF patch) | `yua check`, editor |
| Dialogue box | 4 visible lines; more lines scroll | editor |
| Caption banner (`<caption>`) | 288 px, one line (width of the banner frame) | `yua check`, editor |
| Speaker name plate | **128 px** (8 Japanese characters, the longest original name) | `yua check`, Names tab, editor |
| Choice menu (`<choice>`) | same number of `%R`-separated options as the original | `yua check`, repack |
| Executable texts in fixed cells (mail, save, item screens) | as many characters per line as the original | `yua check`, repack |
| Chapter script size | 0x30000 bytes with the VWF patch (0x11800 without it) | repack |

Widths are measured with the same rules as the patched game: proportional Latin letters,
digits and punctuation (`0x81xx`, `0x824F–0x829A`) take their used width + 1 px, a space 5 px,
kana and kanji 16 px.

**Name plates.** Anything past 128 px is cut off in game (a translation reading
"Boss of the Fourth Section" showed as "Boss of the Fou"). The width ignores the 1 px gap
after the last letter. Short forms that work: "Section 4 Boss" (123 px), "Sec. 4 Man 1"
(115 px), "Santa Man".

**Scripts that grow.** English text takes more bytes than Japanese. Several chapters end up
above the original 70 KB buffer (08DX_03B, 09DX_03A, 10DX_01…); they only load with the
patched executable, which moves the buffer (see [vwf.md](vwf.md#what-the-patch-changes)).

## Markers

* `%R` (line break) is free.
* `%W(n)` pause, `%S(n)` short pause, `%U(n)` color and `%V(..)` voice cue are free too: keep
  them, move them, change their values or delete them. When they are kept exactly as extracted,
  repack reuses the original control bytes; otherwise the whole line is written as one text
  block with the markers inline (the renderer reads them there). Nothing outside the text
  (scene flow, music, sprites, menus) depends on them.
* Colors stay on until the next `%U`: deleting only the closing `%U(0)` of a colored word
  leaves the rest of the line colored. Remove the pair.
* Choice lists must keep their number of lines, and executable texts keep their markers
  (fixed layout).

## Characters

The game prints Shift-JIS. ASCII is converted to fullwidth automatically (`A` → `Ａ`), which
the fonts draw and the VWF patch spaces proportionally. Characters with no Shift-JIS code
can't be printed and are rejected by `yua check`:

| Don't use | Use |
|---|---|
| `—` (em dash) | `-` |
| `é`, `ç`, `ã` and other accented letters | unaccented letters (`cafe`, `cliche`) |
| curly quotes `“ ” ‘ ’` | `" '`, or the Japanese `「」` |

### Symbols that are really kanji

The scripts draw a few rare kanji through symbol codes whose glyphs were replaced in the
fonts. Read them as the kanji when translating (and don't reuse these symbols in the
translation):

| In the sheet | Drawn as |
|---|---|
| `∋` | 誅 |
| `∩` | 璧 |
| `⊆` | 罠 |
| `⊥` | 眩 |
| `⌒` | 贅 |
| `≒` | 唸 |
| `∠` | 掟 |
| `∂` | 破 |
| `≡` | 騙 |
| `≪≫` | 暴走 |

`⊂ ∪ ⊃ ⊇` are emoticon glyphs (sweat drop, anger mark…) and usually come wrapped in
`%U(n)…%U(0)`; they can be kept in the translation.

## Scripts the game never loads

`01DX`, `01DX_03`, `02DX_04`, `06ZX_*`, `07ZX_*`, `08ZX_*` and `PTM_*` are not named in the
executable's file table: they are leftovers and don't need translating. `repack` skips them
unless the input folder is the extracted disc.

## Speaker names

`names.txt` holds every speaker once, and repack writes it into every name plate. `【Other】` at the start
of a translated line overrides the name for that line only, with the same 128 px limit.

## Testing in game

1. `yua repack` the sheets, `yua patch-exe` the executable (with the sheet folder, so the
   `SLPM_EXE` texts are written in too).
2. Import the files into the disc image (CDMage: right-click → *Import File*). A script that
   grew past its original sector count needs the image rebuilt.
3. Both discs' executables (`SLPM_867.82`, `SLPM_867.83`) are identical; patch each disc's own.
