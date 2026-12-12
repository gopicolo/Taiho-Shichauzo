# Variable-width font

The original renderer draws every character in a 16 px cell and wraps after 20 characters.
That works for Japanese but leaves wide gaps between Latin letters:

```
Ｅｘｃｕｓｅ　ｍｅ，  →  Excuse me,
```

The patch (`patch/vwf.s`) keeps the script format unchanged (text stays fullwidth Shift-JIS)
and changes only how the executable advances the pen.

## How the game draws text

| Address | Role |
|---|---|
| `FUN_80036a4c` | typewriter dialogue renderer, a few characters per frame |
| `FUN_80036d8c` | whole-text renderer (choices, menus) |
| `FUN_8003709c` | reveal: grows the visible part of each line as characters are typed |
| `FUN_800378fc` / `FUN_80038420` | glyph lookup and 1bpp → 4bpp expansion |
| `FUN_80047a08` | loads one of `JIS_A.DAT` … `JIS_K.DAT` into `0x80089CF0` |
| `FUN_80037bcc`, `FUN_80037d08`, `FUN_80037e80` | an older renderer, never called (dead code) |

* **Fonts.** 16 × 16 pixels at 1 bpp: 16 little-endian `u16` rows, bit 0 is the leftmost
  pixel. The `JIS_*.DAT` files are alternative typefaces. The glyph index is
  `u = code − 0x8140` (one less when the low byte is past `0x7F`), then `u − (u >> 8) × 0x44`.
* **Canvas.** The renderers draw into a 4 bpp buffer at `0x8013E6F0`. Each text line takes
  `0xA00` bytes and is 320 px wide, stored as two stacked 160 px strips of 16 rows × `0x50`
  bytes. Glyph pixels get the value `1 | 2c` and background pixels `2c`, where `c` is the
  color set by the `U` opcode.
* **State.** `gp = 0x800B4F68`. `gp+0x828` is the column, `gp+0x824` the line and `gp+0x82C`
  the script position.

## What the patch changes

1. Each character is drawn by a new routine placed in the dead code at `0x80037BCC`
   (1068 bytes free, 428 used):
   * Kana and kanji keep their 16 px cell, so Japanese output is bit-identical to the
     original.
   * Punctuation (`0x81xx`) and Latin letters/digits (`0x824F–0x829A`) are measured from the
     glyph bitmap: the empty columns on the left are skipped and the pen advances by the used
     width + 1 px. A blank glyph (the space) advances 5 px.
   * It writes exactly `advance` pixels per row, glyph and background alike. Adjacent
     characters never overlap and colored text keeps its background value.
   * When a line starts (pen x = 0), the routine clears that canvas line so nothing from the
     previous text remains in the gaps.
2. The column counter now stores the pen X in pixels. Automatic wrapping happens at 320 px
   instead of 20 characters, and pixels past 320 are clipped.
3. The reveal routine is patched too (hook at `0x80037668`, code at `0x80037BD4`). The text
   box shows each canvas line through a sprite whose width grows as characters are typed
   (left half at `0x8015EEF8 + L × 0x48`, right half at `+0x24`). The original added 16 px
   per character and moved to the next sprite after 20 characters, so with proportional text
   it ran ahead of the drawing: lines were cut off early and the rest of the box showed
   leftovers from the canvas. The patched routine measures each character with the same code
   as the renderer and wraps at 320 px, so the visible part always matches what was drawn.
   The same reveal drives the secondary box (name plates, choice lists and caption banners).
   `yua patch-exe` also upgrades executables patched with earlier versions (v2, v3).
4. `JIS_H.DAT`'s hyphen (`0x815D`) has a stray pixel at x = 0, so `W-we` drew as `W·-we`.
   The measuring code clears that bit in the loaded font (bit 0 of row 7 of glyph 29, blank
   in the other ten fonts), so the font file on the disc stays untouched.
5. **Script buffer.** Chapter scripts are loaded at `0x8015F1F8` and only `0x11800` bytes
   (70 KB) are decoded (`FUN_8003864c` → `FUN_80044b1c`, `FUN_80044bac`). A translated script
   is much bigger (01DX_01: 68 KB in Japanese, ~100 KB in English): it overflowed into the
   sprite tables after the buffer (garbage backgrounds) and its last scenes stayed encoded
   (garbage text). The buffer now lives at `0x801A4000` with room for `0x30000` bytes; the
   RAM between the end of the BSS (`0x801A23C8`) and the stack is not referenced anywhere in
   the executable (no pointers, no `malloc`). `yua repack` refuses scripts that wouldn't fit.

The font files are not modified, so any of the eleven typefaces works.

## Verification

* `patch/build_vwf.py` assembles `vwf.s` with Keystone and applies it only to the original
  executable (checked by SHA-1). `SLPM_867.82` (disc 1) and `SLPM_867.83` (disc 2) are
  byte-identical.
* The patched renderers were run in a MIPS emulator (Unicorn) with the real fonts: Japanese
  text is bit-identical to the original and Latin text matches `JisFont.MeasureLine` pixel
  for pixel. The reveal was emulated the same way: Japanese reveals exactly like the original
  in all eleven fonts, and Latin text is revealed up to the last drawn pixel, including
  wrapping and scrolling past four lines. Then the patch was tested in game.

Not patched: a third routine (`FUN_8004722c`) draws a fixed-width row of characters in some
menus.
