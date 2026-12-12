# Reverse-engineering notes

Everything we learned about `SLPM_867.82` (disc 1) / `SLPM_867.83` (disc 2, byte-identical)
while building YUA Studio, in one place. Addresses are RAM addresses (Ghidra names
`FUN_xxxxxxxx`). Items marked *?* are inferred and weren't confirmed in game.

How each part is used is described in [vwf.md](vwf.md) (text drawing and the patch),
[opcodes.md](opcodes.md) (script commands), [script-format.md](script-format.md) (container
and sheets) and [executable-texts.md](executable-texts.md) (texts inside the executable).

## Executable layout

| | |
|---|---|
| PS-X EXE header | `0x800` bytes |
| Load address | `0x80010000` (file offset `0x800`) |
| Image size | `0xA6000` |
| Entry point | `0x80051FAC` |
| `gp` | `0x800B4F68` |
| Code | `0x80017800`–`0x80074000` (with jump tables) |
| End of BSS | `0x801A23C8` |
| Free RAM (not referenced anywhere) | `0x801A23C8` up to the stack (`~0x801FFxxx`) |

The free RAM was checked by scanning the whole image for pointers into it and for any
allocator: there is none. YUA Studio uses it for the script buffer (`0x801A4000`, `0x30000`
bytes) and the relocated executable texts (`0x801D8000`, `0x18000` bytes).

## Memory map

| Address | What |
|---|---|
| `0x80089CF0` | loaded font (`JIS_A.DAT` … `JIS_K.DAT`, 16×16 1 bpp) |
| `0x8013E6F0` | text canvas, 4 bpp; one line = `0xA00` bytes = two stacked 160 px strips |
| `0x8015EEF0` | text box sprite records (`s0` in the reveal); line L left half at `0x8015EEF8 + L×0x48`, right half at `+0x24` |
| `0x8015EF23`, `+0x24`… | per-line sprite bytes (`0x10`, `0x20` … `0x70`) set up for each new text |
| `0x8015F1F8` | original chapter script buffer (`0x11800` bytes); moved to `0x801A4000` by the patch |

## Text state (`gp`-relative)

| Offset | Meaning |
|---|---|
| `gp+0x824` | current text line |
| `gp+0x828` | column (characters originally; pen X in pixels after the VWF patch) |
| `gp+0x82C` | position in the text |
| `gp+0x7E8`, `+0x834` | set to 1 when a new text starts *?* (busy flags) |
| `gp+0x80C`, `+0x7EC`, `+0x81C` | box style / speed parameters of `FUN_80038288` *?* |
| `gp+0x850` | text style used by `T` |
| `gp+0x888` | text cleared by `FUN_80044FF0` |
| `gp+0xB88`, `gp+0xB90` | pointer to the text being shown |
| `gp+0xBB4` | set to the text pointer when the text goes to the secondary box. Written at `0x80038CEC` but never read through `gp` |
| `DAT_800B5764` | 1 after opcode `A`: the next `T` goes to the **secondary box** (name plate, choice list or caption) |

## Functions

### Script

| Function | Role |
|---|---|
| `FUN_8003864C` | script interpreter: reads an opcode letter and its fixed argument bytes (table in [opcodes.md](opcodes.md)) |
| `FUN_80044B1C`, `FUN_80044BAC` | decode the loaded chapter script (XOR `0xFF`); only `0x11800` bytes originally |
| `FUN_800383C8` | opcode `A`: clears the canvas and sets `DAT_800B5764 = 1` |
| `FUN_80038288(text, style, …)` | starts a text block (opcode `T` calls it with `gp+0x850`, 3): resets line/column/position, stores the text pointer and re-initialises the box sprites |
| `FUN_80044FF0` | clears the current text (`FUN_80038288(gp+0x888, 0, -1, 0)`) |

### Text drawing

| Function | Role |
|---|---|
| `FUN_80036A4C` | typewriter renderer (dialogue), a few characters per frame |
| `FUN_80036D8C(text, x, y)` | whole-text renderer (choices, menus, help). `FUN_800332FC` calls it with `(text, 0x240, 0)` |
| `FUN_8003709C` | reveal: grows each line's sprite as characters are typed; also drives the secondary box |
| `FUN_800378FC`, `FUN_80038420` | glyph lookup and 1 bpp → 4 bpp expansion |
| `FUN_80037BCC`, `FUN_80037D08`, `FUN_80037E80` | an older renderer that is never called. The VWF patch puts its code there |
| `FUN_8004722C` | draws a fixed-width row of characters (some menus); not patched |
| `FUN_80047A08` | loads a font file into `0x80089CF0` |

Patch hooks: per-character drawing in the two renderers, the reveal at `0x80037668`
(code at `0x80037BD4`), and the script buffer address in the loader. See
[vwf.md](vwf.md#what-the-patch-changes).

## Findings that shaped the tools

* **Opcode argument lengths matter for extraction.** Argument bytes can be anything,
  including Shift-JIS lead bytes. Reading them as text lost dialogue lines; using the
  interpreter's argument table brought 3,790 undecodable runs down to 3.
* **The secondary box is chosen by structure, not by length.** `A T … E D` followed by `T S`
  is a name plate; followed by `E B` or `E I` it is a list of options; followed by
  `E P 00 5A`–`5F` it is a caption banner (a menu with one option).
* **Name plates are 128 px wide** (8 characters × 16 px, the longest original name). Observed
  in game: past 128 px the name is cut off ("Boss of the Fou"). Where exactly the plate is
  clipped wasn't traced, so the limit isn't patched; the tools measure names and warn.
* **Caption banners are 288 px** wide inside their frame (the longest original caption).
* **Translated scripts outgrow the buffer.** Overflowing the `0x11800` bytes corrupted the
  sprite tables after it (garbage backgrounds) and left the end of the script encoded
  (garbage text). Moving the buffer fixed both.
* **Reveal must match the drawing.** With proportional text, the original reveal (16 px per
  character, 20 per line) cut lines short and showed canvas leftovers; it now measures
  characters the same way as the renderer.
* **Inline markers are read by the renderer.** `R`, `W`, `S`, `U`, `V` inside `T … E` are
  handled while drawing, so a translated line may carry them anywhere (or not at all).
* **Font quirk.** `JIS_H.DAT` has a stray pixel in the hyphen (`0x815D`, row 7, x = 0); the
  patch clears it in RAM.
* **Rare kanji through symbol codes.** The fonts redraw some symbols as kanji (`∋` = 誅,
  `≒` = 唸 …, list in [translating.md](translating.md#symbols-that-are-really-kanji)).
* **Unused scripts.** `01DX`, `01DX_03`, `02DX_04`, `*ZX_*` and `PTM_*` aren't in the
  executable's file table.

## Tools used

* Ghidra for decompiling; Capstone for full-image disassembly and cross-reference scans
  (e.g. every `gp`-relative access).
* Unicorn (MIPS emulation) to run the original and patched renderers and reveal with the real
  fonts and compare the output pixel by pixel.
* Keystone to assemble `patch/vwf.s` (`patch/build_vwf.py`).
* Final check: playing the translated game to the end in an emulator.
