# Find a figure

- `resources/index.html` offline → click pixel. Try sprite and background. Boss can span both.
- `python3 S/find.py game slot N` → OAM fields, uploads, sampled sources.
- `python3 S/find.py game tile SOURCE` → bank, sheet position, other users.
- `resources/graphics/uses.tsv` → frame, position, layer, palette, flip, visible pixels. Samples miss poses.
- Confirm owner by [input](investigate.md). Follow pose index → tile order → flips. Check upload delay. Slots can rotate.
- Shared tiles change all users in layer. One instance only → separate tile and drawing code.

## Edit

One line per tile in tiles.txt. Layer, Source, eight rows. Inks 0..3. Zero transparent.

```text
sprites chr-003+020 00011000 00122100 01233210 12333321 12333321 01233210 00122100 00011000
```

`python3 S/tiles.py tiles.txt` checks format. [Copy with --tiles](copy.md) needs Pillow.
Layers `sprites` or `backgrounds`. Bank decimal. Offset hex. 8×16 needs two tiles.
Manual → indexed PNG, keep palette order. `shared/` also affects reads and sprite zero. CHR RAM lacks fixed sheets.
Color → `resources/palettes/`. Keep left side. Backdrop has one replacement. Other rows have three inks.
Check pixels only within intended shapes. Keep RAM, events, frames, audio. Test other poses and scenes.
