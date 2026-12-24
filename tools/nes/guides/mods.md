# Package, install and disable

Use this page to install a tested ZIP, and for older games where `mod.py list` prints no typed targets.

- Trial ZIP → DLL + same-name JSON. Keep ROM, saves and trust list private.
- Live install needs separate approval. Review code, settings and exact DLL.
- Extract pair to `mods/` beside Game.dll. Avoid replacing other files.
- Append DLL SHA-256 alone to `trusted-mods.txt` beside Game.dll. Preserve other lines.
- Disable one → move both files to `mods-disabled/`. Restart.
- Uninstall → also remove that approval. Rebuild → review new digest.
- Package only → `bash mod/command.release.sh package`. Never use game release script for a mod.

## Legacy DLL · nes.gameplay/1

Read `gameplay-mods.txt`. Copy one template from tools/nes/templates to a new sibling mod folder.
Copy `templates/command.release.sh` there. One project. Same stem for csproj, DLL and JSON.

| Template | Callback | Settings |
|---|---|---|
| Decision | BeforeInstruction | decimal expected,replacement |
| Follow | OnFrame | player 1 or 2,hex X address,hex target address |

Decision changes A before a verified store. Registers A,X,Y. Flags stay. Check PC, physical offset and slot.
Follow changes controller input. Check active play and manual input.
Use `sha256sum game/rom.nes`. Lowercase digest includes header.

```json
{"contract":"nes.gameplay/1","profiles":{"IMAGE_SHA256":{"before":["PRG_HEX"],"settings":"EXPECTED,REPLACEMENT"}}}
```

Follow profile → `{"frame":true,"settings":"PLAYER,X,TARGET"}`.
No load message → check folder, names, contract, profile and trust. Wrong image can skip silently.
