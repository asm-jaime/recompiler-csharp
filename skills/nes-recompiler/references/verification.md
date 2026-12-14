# Compare runs and deliver

Use the same ROM, build and input sequence in fresh recording directories. In the game folder run the built Game.dll. For a DLL-only change with existing art edits use --no-mods for the baseline. With unmodified source and saves, --original also bypasses external graphics, palette and generated table overrides. Neither flag reverses compiled source edits. Recording starts from power-on. Windowed play can use battery saves.

```sh
dotnet bin/Release/net10.0/Game.dll rom.nes --record before 600 100=08 110=00 --no-mods
dotnet bin/Release/net10.0/Game.dll rom.nes --record changed 600 100=08 110=00
```

Frame numbers start at 1. Each frame=hex-mask replaces all P1 buttons until the next change. Hex bits are A 01, B 02, Select 04, Start 08, Up 10, Down 20, Left 40 and Right 80. Verify that the input actually reaches the event. For interactive play use command.play.sh or command.play.ps1 with SDL2. Arrows move, Z and X press A and B, Enter starts, M or either Shift selects and F10 toggles sound. The D-pad and left stick also move. Older projects may have X and Z reversed and M for mute. Check the window title.

Compare frames.log for CPU state and P1 input, events.log for I/O and ram.bin in 2048-byte frames. pixels.bin is 256 by 240 palette indices per frame. audio.pcm is 48 kHz audio. Find the first divergence, then verify an affected event and an unaffected control. For gameplay changes, later video and audio can legitimately differ. Disable the mod or restore the edited files and repeat into restored. Compare all five files by hash or byte for byte. Check the unchanged cartridge digest. For a portable mod, repeat on a fresh generation from that exact image.

Keep delivery private. The game's command.release.sh includes rom.nes. It reads command.release.settings as Bash and can push to a remote machine. Inspect it before use. For an authorized local Linux folder, run `./command.release.sh --host local --folder "/private/output" --runtime linux-x64`. Use win-x64 to build for Windows with the bundled SDL2 DLL. Launch play.sh or play.bat in that folder. Install mods separately beside the published executable and keep approvals local. Report which platforms were actually run.
