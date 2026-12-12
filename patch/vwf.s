# Variable-width font patch for You're Under Arrest (PS1)
# Target: SLPM_867.82 / SLPM_867.83 (identical), loaded at 0x80010000, gp = 0x800B4F68.
#
# Assembled by build_vwf.py with Keystone (".set noreorder": every delay slot below is
# deliberate). {NAMES} in braces are constants substituted by the build script.
# The R3000 has a load-delay slot: a loaded register is never used by the next instruction.
#
# Background (see docs/vwf.md):
#   FUN_80036a4c  typewriter dialogue renderer (a few characters per frame)
#   FUN_80036d8c  whole-text renderer (choices / menus)
# Both drew every character into a 4bpp text canvas at a fixed 16 px step, wrapping after
# 20 characters. The canvas line is 320 px stored as two stacked 160 px strips:
#   canvas  = 0x8013E6F0
#   line    = canvas + line * 0xA00      (32 rows of 0x50 bytes)
#   strip B = line + 0x500               (x >= 160)
# The column counter (gp+0x828, or s0 in FUN_80036d8c) now holds the pen X in pixels.

## @ 0x80036B98 typewriter: wrap when the pen reaches the line width
    lw    $v1, 0x828($gp)          # pen x
    nop
    slti  $v0, $v1, {LINE_WIDTH}
    bnez  $v0, 0x80036BD0          # still room: draw the character
    addiu $v0, $zero, 8
    lw    $v1, 0x824($gp)          # next line
    sw    $zero, 0x828($gp)
    addiu $v1, $v1, 1
    bne   $v1, $v0, 0x80036BD0
    sw    $v1, 0x824($gp)
    sw    $zero, 0x834($gp)        # 8 lines: stop, as the original did
    sw    $s3, 0x808($gp)
    j     0x80036D5C
    nop

## @ 0x80036C04 typewriter: draw through the VWF routine
    lbu   $a1, 0x804($gp)          # color
    lw    $a2, 0x828($gp)          # pen x
    lw    $a3, 0x824($gp)          # line
    jal   {VWF_ADDR}
    addiu $s1, $s1, 1              # characters drawn this frame
    lw    $v1, 0x82c($gp)
    sw    $v0, 0x828($gp)          # new pen x
    addiu $v1, $v1, 2              # skip the 2-byte character in the script
    j     0x80036D5C
    sw    $v1, 0x82c($gp)

## @ 0x80036E7C whole-text renderer: wrap when the pen reaches the line width
    slti  $v0, $s0, {LINE_WIDTH}
    bnez  $v0, 0x80036E9C
    addiu $v0, $zero, 8
    addiu $s1, $s1, 1
    bne   $s1, $v0, 0x80036E9C
    move  $s0, $zero
    j     0x8003702C
    move  $s4, $zero

## @ 0x80036ED0 whole-text renderer: draw through the VWF routine
    move  $a1, $zero               # color 0
    move  $a2, $s0                 # pen x
    jal   {VWF_ADDR}
    move  $a3, $s1                 # line
    move  $s0, $v0
    lw    $v0, 0x830($gp)
    j     0x80037028
    addiu $v0, $v0, 2

## @ 0x80037668 reveal: grow the visible part of the line by the real glyph width
# FUN_8003709c reveals the typed text by widening two sprites per line (left and right
# 160 px halves), originally 16 px per character with a line change after 20 characters.
# s0 = 0x8015EEF0: sprite of line L, left half width at 8+L*0x48, right half at 0x2C+L*0x48.
    lw    $a0, 0xB90($gp)          # text start
    lw    $a1, 0x818($gp)          # already advanced past the character
    jal   {REVEAL_ADDR}
    addu  $a0, $a0, $a1
    j     0x800378B8
    nop

## @ {VWF_ADDR} vwf: draw one character / reveal one character
# Lives in dead code (FUN_80037bcc/80037d08/80037e80, never called).
entry:
    b     vwf                      # {VWF_ADDR}: draw
    nop
    b     reveal                   # {REVEAL_ADDR}: reveal
    nop

# measure: a0 = pointer to a 2-byte Shift-JIS character
#   out t1 = glyph (16 rows of u16, bit 0 = leftmost pixel), t5 = first used column,
#       t6 = pen advance. Clobbers t0, t2-t4, t7. Called with bal, returns with jr ra.
measure:
    lbu   $t0, 0($a0)
    lbu   $t1, 1($a0)
    nop
    sll   $t0, $t0, 8
    or    $t0, $t0, $t1            # t0 = Shift-JIS code
    # Glyph index, same formula as the game (FUN_80038420):
    # u = code - 0x8140 (- 1 more if the low byte is past 0x7F); index = u - (u >> 8) * 0x44
    addiu $t1, $t0, -0x8140
    andi  $t2, $t1, 0xFF
    sltiu $t2, $t2, 0x40
    bnez  $t2, idx_ok
    nop
    addiu $t1, $t1, -1
idx_ok:
    srl   $t2, $t1, 8
    sll   $t3, $t2, 6
    sll   $t2, $t2, 2
    addu  $t2, $t2, $t3
    subu  $t1, $t1, $t2
    sll   $t1, $t1, 5
    lui   $t2, 0x8009
    addiu $t2, $t2, -0x6310        # font buffer 0x80089CF0
    addu  $t1, $t1, $t2
    # Proportional only for punctuation (0x81xx) and Latin/digits (0x824F-0x829A).
    srl   $t2, $t0, 8
    addiu $t3, $zero, 0x81
    beq   $t2, $t3, m_var
    addiu $t3, $t0, -0x824F
    sltiu $t3, $t3, 0x4C
    bnez  $t3, m_var
    nop
    move  $t5, $zero               # kana/kanji: unchanged 16 px cell
    jr    $ra
    addiu $t6, $zero, 16
m_var:
    # JIS_H's hyphen (0x815D) has a stray pixel at x = 0 in row 7: clear it in the loaded font
    # (bit 0 of that row is blank in every other font, so this is harmless for them).
    lui   $t2, 0x8009
    lhu   $t3, -0x5F62($t2)        # 0x8008A09E = font + 29 * 32 + 7 * 2
    nop
    andi  $t3, $t3, 0xFFFE
    sh    $t3, -0x5F62($t2)
    move  $t2, $zero               # t2 = OR of all rows
    move  $t3, $t1
    addiu $t4, $t1, 32
mask_lp:
    lhu   $t5, 0($t3)
    addiu $t3, $t3, 2
    bne   $t3, $t4, mask_lp
    or    $t2, $t2, $t5
    beqz  $t2, m_space
    move  $t5, $zero
first_lp:                          # t5 = first used column
    srlv  $t6, $t2, $t5
    andi  $t6, $t6, 1
    beqz  $t6, first_lp
    addiu $t5, $t5, 1
    addiu $t5, $t5, -1
    addiu $t6, $zero, 15
last_lp:                           # t6 = last used column
    srlv  $t7, $t2, $t6
    andi  $t7, $t7, 1
    beqz  $t7, last_lp
    addiu $t6, $t6, -1
    addiu $t6, $t6, 1
    subu  $t6, $t6, $t5
    jr    $ra
    addiu $t6, $t6, {ADVANCE_EXTRA}   # advance = width + letter spacing
m_space:
    jr    $ra                      # blank glyph: fixed width
    addiu $t6, $zero, {SPACE_WIDTH}

# vwf: draw one character into the text canvas.
# in:  a0 = character, a1 = color index, a2 = pen x in pixels, a3 = line
# out: v0 = pen x after the character. Clobbers t*, v*, a1.
vwf:
    addiu $sp, $sp, -8
    sw    $ra, 4($sp)
    bnez  $a2, vwf_go              # pen x == 0: a new line starts,
    sll   $t2, $a3, 9              #   clear it so nothing from the previous
    sll   $t3, $a3, 11             #   text remains between glyphs
    addu  $t2, $t2, $t3
    lui   $t3, 0x8014
    addiu $t3, $t3, -0x1910
    addu  $t2, $t2, $t3
    addiu $t3, $t2, 0xA00
clear_lp:
    addiu $t2, $t2, 4
    bne   $t2, $t3, clear_lp
    sw    $zero, -4($t2)
vwf_go:
    bal   measure
    andi  $a1, $a1, 7
    # Writes exactly t6 pixels per row starting at pen x: glyph bit -> 1|2c,
    # background -> 2c (identical to the original for full 16 px cells).
    sll   $t2, $a3, 9
    sll   $t3, $a3, 11
    addu  $t2, $t2, $t3
    lui   $t3, 0x8014
    addiu $t3, $t3, -0x1910
    addu  $t2, $t2, $t3            # t2 = line base
    sll   $a1, $a1, 1              # background nibble = 2 * color
    move  $t9, $zero               # row
row_lp:
    lhu   $t3, 0($t1)
    addiu $t1, $t1, 2
    srlv  $t3, $t3, $t5            # drop the empty columns on the left
    move  $t4, $zero               # column within the advance
pix_lp:
    addu  $t7, $a2, $t4            # x
    sltiu $t8, $t7, {LINE_WIDTH}
    beqz  $t8, next_pix            # clip at the end of the line
    andi  $t8, $t3, 1
    or    $t8, $t8, $a1            # nibble value
    sltiu $v0, $t7, 160
    bnez  $v0, strip_a
    move  $v1, $t2
    addiu $t7, $t7, -160
    addiu $v1, $t2, 0x500          # right half lives in strip B
strip_a:
    sll   $v0, $t9, 6
    addu  $v1, $v1, $v0
    sll   $v0, $t9, 4
    addu  $v1, $v1, $v0            # + row * 0x50
    srl   $v0, $t7, 1
    addu  $v1, $v1, $v0            # + x / 2
    lbu   $v0, 0($v1)
    andi  $t7, $t7, 1
    beqz  $t7, lo_nib
    nop
    andi  $v0, $v0, 0x0F           # odd x: high nibble
    sll   $t8, $t8, 4
    b     store
    or    $v0, $v0, $t8
lo_nib:
    andi  $v0, $v0, 0xF0           # even x: low nibble
    or    $v0, $v0, $t8
store:
    sb    $v0, 0($v1)
next_pix:
    addiu $t4, $t4, 1
    bne   $t4, $t6, pix_lp
    srl   $t3, $t3, 1
    addiu $t9, $t9, 1
    sltiu $v0, $t9, 16
    bnez  $v0, row_lp
    nop
    lw    $ra, 4($sp)
    addu  $v0, $a2, $t6
    jr    $ra
    addiu $sp, $sp, 8

# reveal: a0 = pointer just past the character. Mirrors the renderer: the line changes
# when the pen has reached the line width before a character, and the visible width is
# the pen position clamped to the line width.
reveal:
    addiu $sp, $sp, -8
    sw    $ra, 4($sp)
    bal   measure
    addiu $a0, $a0, -2
    lw    $ra, 4($sp)
    addiu $sp, $sp, 8
    lui   $t7, 0x8016
    addiu $t7, $t7, -0x1110        # t7 = sprite table 0x8015EEF0
    lw    $t0, 0x7F0($gp)          # current line (keeps counting past the 4 visible ones)
    nop
    slti  $t2, $t0, 4
    bnez  $t2, r_line
    move  $t3, $t0
    addiu $t3, $zero, 3            # after scrolling, the last visible line is used
r_line:
    sll   $t2, $t3, 6
    sll   $t4, $t3, 3
    addu  $t2, $t2, $t4
    addu  $t2, $t2, $t7            # t2 = line base (left width at 8, right at 0x2C)
    lhu   $t4, 8($t2)
    lhu   $t8, 0x2C($t2)
    nop
    addu  $t4, $t4, $t8            # pen = visible width
    sltiu $t8, $t4, {LINE_WIDTH}
    bnez  $t8, r_place
    addiu $t0, $t0, 1              # (delay slot; only stored on a line change)
    sw    $t0, 0x7F0($gp)
    slti  $t8, $t0, 4
    beqz  $t8, r_scroll
    sll   $t2, $t0, 6
    sll   $t9, $t0, 3              # (t4 still holds the old pen: it must reach r_place)
    addu  $t2, $t2, $t9
    b     r_place
    addu  $t2, $t2, $t7            # next line, pen 0 (t4 reset below)
r_scroll:                          # box full: move every line up, like the game does
    lhu   $v0, 0x50($t7)
    lhu   $v1, 0x74($t7)
    sh    $v0, 8($t7)
    sh    $v1, 0x2C($t7)
    lhu   $v0, 0x98($t7)
    lhu   $v1, 0xBC($t7)
    sh    $v0, 0x50($t7)
    sh    $v1, 0x74($t7)
    lhu   $v0, 0xE0($t7)
    lhu   $v1, 0x104($t7)
    sh    $v0, 0x98($t7)
    sh    $v1, 0xBC($t7)
    sh    $zero, 0xE0($t7)
    sh    $zero, 0x104($t7)
    addiu $t8, $t7, 0x0F           # texture row of the 8 sprites += 32
    addiu $t9, $t7, 0x0F + 8 * 0x24
scroll_lp:
    lbu   $v0, 0($t8)
    addiu $t8, $t8, 0x24
    addiu $v0, $v0, 0x20
    bne   $t8, $t9, scroll_lp
    sb    $v0, -0x24($t8)
    addiu $t2, $t7, 3 * 0x48
r_place:
    sltiu $t8, $t4, {LINE_WIDTH}   # after a line change t4 >= width: restart at 0
    bnez  $t8, r_add
    nop
    move  $t4, $zero
r_add:
    addu  $t4, $t4, $t6
    sltiu $t8, $t4, {LINE_WIDTH} + 1
    bnez  $t8, r_clamped
    nop
    addiu $t4, $zero, {LINE_WIDTH}
r_clamped:
    sltiu $t8, $t4, 161
    beqz  $t8, r_two
    addiu $t8, $t4, -160
    sh    $t4, 8($t2)              # fits in the left half
    jr    $ra
    sh    $zero, 0x2C($t2)
r_two:
    addiu $t9, $zero, 160
    sh    $t9, 8($t2)
    jr    $ra
    sh    $t8, 0x2C($t2)

# ---------------------------------------------------------------------------------------
# Script buffer. Chapter scripts (DATA/EDATA*, e.g. 01DX_01.DAT) are loaded at 0x8015F1F8
# and only the first 0x11800 bytes (70 KB) are decoded. English text is longer than the
# Japanese: a translated script overflows that buffer into the sprite tables after it
# (garbage backgrounds) and its end is left undecoded (garbage text). The buffer moves to
# RAM above the BSS (0x801A23C8), which nothing in the game uses (only the stack, 32 KB
# below 0x80200000), and grows to {SCRIPT_SIZE_HEX} bytes.

## @ 0x80044B40 script loader: read the file into the new buffer
    lui   $a1, {SCRIPT_HI}
    addiu $a1, $a1, {SCRIPT_LO}

## @ 0x80038718 interpreter: buffer base (s1)
    lui   $s1, {SCRIPT_HI}

## @ 0x80038724 interpreter: s0 = buffer
    addiu $s0, $s1, {SCRIPT_LO}

## @ 0x8003872C interpreter: decode the whole buffer (high half)
    lui   $a1, {SCRIPT_SIZE_HI}

## @ 0x80038734 interpreter: decode the whole buffer (low half)
    ori   $a1, $a1, 0

## @ 0x80038738 interpreter: scene count = first byte
    lbu   $v0, {SCRIPT_LO}($s1)
