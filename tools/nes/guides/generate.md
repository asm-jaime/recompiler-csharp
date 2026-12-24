# Generate NES

`nes-recompile --version`. Compare tools/nes/VERSION.
Missing → `python3 scripts/install.py` prints location. With approval use `--install` or `--from-dir DIRECTORY` for local packages. Fresh destination. Windows uses `py -3` and `nes-recompile.exe`.

```sh
nes-recompile input.nes game --trace 600 100=08 110=00
cp input.nes game/rom.nes
dotnet build game/Game.csproj -c Release
dotnet game/bin/Release/net10.0/Game.dll game/rom.nes --play
```

Fresh folder. Dendy timing. Adjust frame count and buttons to reach event.
A 01, B 02, Select 04, Start 08, Up 10, Down 20, Left 40, Right 80.
CLI standalone. Build needs .NET 10 SDK. Play needs SDL2. Skill scripts need Python 3.9+. Mod packaging uses Bash and zip.

NROM and CNROM default to static discovery. MMC1, UxROM, MMC3 and AxROM default to 120 frames. Other boards, JAM instructions, code in RAM and unimplemented devices can stop a run. Check the installed CLI version for older builds.
Known MMC3 subgame → put `--mmc3-banks firstPRG countPRG firstCHR countCHR` before `--trace`. Units 8 KiB PRG, 1 KiB CHR. Keep generated rom.nes. Skip copy step.
