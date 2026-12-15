# NES art

1. Open `resources/index.html` offline. Pick pixel. Note bank, tile, layer, flip and palette.
2. Check `resources/graphics/uses.tsv` if present. Samples miss some uses.
3. Back up files. Pick one path per tile.

| Under resources/ | Effect |
|---|---|
| graphics/sprites/ | sprites only |
| graphics/backgrounds/ | backgrounds only |
| graphics/shared/ | both layers and PPU reads. May change sprite zero hit. |
| palettes/ | color only |

`chr-NNN.png` = decimal 1 KiB bank. 64×64 indexed. Keep palette order. Ink 0 transparent.
Tile 8×8. Eight columns. Tall sprite uses two tiles. CHR RAM has no fixed sheets.
`sprite-N.txt` or `background-N.txt`, N 0–3. `27 = 27 30 27` changes ink 2. Hex 00–3F.

Restart. Compare with `--original`. Check other users of same tile. Undo from backup.
From game folder, `dotnet run -c Release -- rom.nes --pack-cartridge copy.nes` writes shared CHR only.
Keep original for play.
