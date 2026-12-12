# Script opcodes

Every script command is one upper-case ASCII letter followed by a fixed number of argument
bytes. The table below comes from the script interpreter (`FUN_8003864c`) and the dialogue
renderer (`FUN_80036a4c`) in `SLPM_867.82`. **Args** is the number of bytes after the letter.
Argument bytes can have any value, including ones in the Shift-JIS range, so the tokenizer
always treats them as control (`DatFile.Tokenize`).

Meanings marked *?* are inferred from what the handler calls and haven't been checked in game.

## Commands

| Op | Args | Meaning |
|---|---|---|
| `A` | 0 | Clears the text canvas and sends the next `T` block to the **secondary box**: speaker name plate, caption, or the list of a choice menu |
| `B` | 4 | **Choice menu.** Each argument is the scene to jump to for option 1–4; `FF` = no option. The option texts are the lines (`R`-separated) of the preceding `A T … E D` block, and the question is the `T S` text right before `B`. A `FF` between valid targets is an option that is hidden in some situations |
| `C` | 3 | *?* `FUN_80042bec(0, a, b)` |
| `D` | 0 | After `E`: show the text without waiting for a button press |
| `E` | 0 | End of a text block |
| `F` | 3 | Set flag: 16-bit id (big-endian) and value |
| `G` | 3 | If the flag (16-bit id) is set, jump to the scene in the third byte |
| `H` | 3 | *?* Picture/scene change (`FUN_800423dc`), waits until it finishes |
| `I` | 9 | **Location menu** (map): one target scene per location, `FF` = unavailable. Prompt text only, no option text in the script |
| `J` | 1 | Jump to scene |
| `K` | 3 | Character sprite: actor, property, value (expression, position, layer…) |
| `M` | 1 | Sound: 1–99 music track, 0 stop music, 100–199 sound effect, 200+ *?* |
| `N` | 1 | *?* `FUN_8004351c` |
| `O` | 2 | *?* Sets up an animation and waits |
| `P` | 2 | 16-bit command number: screen effects, waits, special events (many sub-commands). `005A`–`005F` after a question opens a **menu with a single option** (the `A T … E D` text), shown by the game as a caption banner at the top of the screen |
| `Q` | 2 | Extra decoration for the next choice menu *?* |
| `S` | 1 | Text box style for the next `T` (`T S n`): 2 = dialogue, 1 = question of a menu, … |
| `T` | — | Start of a text block, runs until `E` |
| `U` | 1 | Text color (inside text: value − `0x30`) |
| `V` | 6 | Voice clip: 32-bit id + 16-bit parameter |
| `W` | 2 | Wait (16-bit, frames) |
| `X` | 0 | Waits for the voice clip to finish *?* |

## Inside a text block

Between `T` and `E` the renderer understands only these; all of them become sheet markers:

| Bytes | Sheet | Meaning |
|---|---|---|
| `R` | `%R` | line break (in a choice list: next option) |
| `W hi lo` | `%W(n)` | pause of n frames while typing |
| `S n` | `%S(n)` | short pause |
| `U n` | `%U(n)` | text color |
| `V ×6` | `%V(hex)` | voice clip |
| `C ×3`, `M n`, `X` | — | skipped by the renderer |

A scan of all 95 scripts found 18,024 inline markers, all of them in this table. The only
other control codes between text are a few leftovers from development (a handful of
developer notes such as 「質問した場合（…カット）」).

## Typical sequences

```
A T U 00  亮介  E D  …  T S 02 「‥ここか‥」 E           speaker name + dialogue
A T U 00  opt1 R opt2  E D  T S 01 「question？」 E B 02 03 FF FF
                                                          two-option menu → scene 2 or 3
A T U 00  亮介  E D  N 01  P 00 01
A T U 00  いい香りが漂っている  E D  P 00 01  T S 02 「ん？」 E P 00 5A
                                      name plate + caption banner + dialogue
T S 00 移動場所を選択してください。 E I 36 FF 18 …           location menu
```

## Not in the scripts

Some text is stored in the executable itself (save/load screens and other system
messages, drawn by `FUN_80036d8c`). YUA Studio doesn't extract it yet.
