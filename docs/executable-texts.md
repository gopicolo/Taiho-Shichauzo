# Executable texts

Menus, help boxes, e-mails, place names and system messages are not in the scripts but in the
executable (`SLPM_867.82` / `SLPM_867.83`). YUA Studio extracts them to a sheet named
`SLPM_EXE.txt`; `yua patch-exe <exe> <out> <sheet-folder>` writes them back together with the
VWF patch.

## Finding them

* The image is loaded at `0x80010000` (file offset `0x800`); entry point `0x80051FAC`.
* A run of bytes is taken as text only if a 32-bit word somewhere in the image points at its
  first byte, and it decodes as Shift-JIS with at least one Japanese/fullwidth character.
  Text that follows a pointer table directly (no zero in between) is found by trying each
  aligned start after a `0x80` byte.
* The code area `0x80017800–0x80074000` is skipped (jump tables point into it).

## Markup

The same as the scripts (`R` line break, `E` end), except that the color code is `U` followed
by an ASCII digit (`U4`), shown as `%U(4)`. Line feeds and tabs (`0x0A`, `0x09`) left in the
strings by the original source code are ignored by the game and dropped.

## Renderers and limits

| Range | What | Rule |
|---|---|---|
| most texts | help boxes, menus, place names (dialogue renderers, VWF) | 320 px per line |
| `0x80010800–0x80012680` | e-mails and the mail list | fixed 16 px cells, 20 per line |
| `0x80012680–0x80012A00` | disc swap / error messages | fixed length |
| `0x80015400–0x80015900` | item names | fixed length |
| `0x80015E00–0x80016900` | save / memory card screens | fixed length |
| `0x800B5000–0x800B5100` | mail menu labels and digits | fixed length |

Fixed-cell texts are drawn by routines the VWF patch doesn't change (such as `FUN_8004722c`), so a line
can't have more characters than the original. Their markers must stay as extracted.

## Writing them back

* A translation that fits the original bytes (plus the zero padding after them) is written in
  place.
* A longer one goes to a **pool** appended to the executable, and every pointer to the text is
  redirected. The game clears the end of its image at boot (BSS), so a small start-up stub
  copies the pool to free RAM at `0x801D8000` (room `0x18000` bytes, up to `0x801F0000`, below
  the stack) and then jumps to the original entry point.
* `ExeTexts.Restore` undoes everything (pointers and bytes); patching restores first, so an
  already translated executable can be patched again with newer translations.
