# Edit the rendered layer

Open resources/index.html offline in the generated game. Locate the sprite or background pixel in an original frame. Follow its physical CHR bank, tile, layer, palette and flip flags. Trace to the desired scene if the recording misses it. Check resources/graphics.txt and the usage TSVs for reuse by other objects. First and last samples are bounds. The finder continues to show the original recording after edits.

Back up the affected files. Each layer has separate resources/graphics/sprites or backgrounds sheets named chr-NNN.png by decimal 1 KiB CHR ROM bank. Tiles are 8 by 8 pixels in eight columns. Check both tiles for tall sprites. Preserve the 64 by 64 noninterlaced indexed PNG, existing palette order and indices 0 to 3. Zero is transparent. CHR RAM uploads have no fixed ROM sheets.

For color changes use resources/palettes/sprite-N.txt or background-N.txt with N from 0 to 3. Match the original NES color and edit only the affected ink. For example, `27 = 27 30 27` maps original 27 to 30 only for ink 2. Values are hexadecimal 00 to 3F. backdrop.txt takes one output. Check other poses, fades and objects reusing the color.

Restart to reload. Compare pixels against a matching replay with --original. For a visual-only change, check that RAM, events and audio remain identical. Restore the backup and replay to verify undo.
