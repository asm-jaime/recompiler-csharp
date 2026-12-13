# Build a gameplay DLL

Read the generated gameplay-mods.txt for the complete ABI. Copy one template from the skill into a fresh folder **outside** Game.csproj's source tree. Edit the copy and run `dotnet build -c Release` there. Each is an independent .NET 10 class library with a global public GameplayV1(string settings). Only the callbacks selected by a profile are required.

## Decision

Use templates/Decision for a rule or enemy AI. Decision.dll changes A only when the incoming byte equals the configured value. The example changes decimal 42 to 3 before a verified store at physical PRG offset 2 in a synthetic test. Replace all example values using the game's own trace.

```json
{
  "contract": "nes.gameplay/1",
  "profiles": {
    "lowercase-image-sha256": {"before": ["00002"], "settings": "42,3"}
  }
}
```

BeforeInstruction receives frame, CPU pc, physical offset, work RAM and registers in A, X, Y order. The instruction still executes. For guards, identify a direction selection before it reaches the movement code. Use confirmed coordinate and direction values. Change only an approaching guard on the relevant row and within the desired distance. Let the original movement and collision rules run. Test far away, near, blocked and already retreating. Avoid changing a shared routine for every actor accidentally.

## Follow

Use templates/Follow for controller AI. Follow.dll steers horizontally toward a target on frames without manual horizontal input. Settings are player number 1 or 2 and two hexadecimal RAM addresses holding one-byte X coordinates. Verify orientation, wrapping, scrolling and game state before using it. Add an active-play guard for menus. Player two input requires support in the game.

```json
{
  "contract": "nes.gameplay/1",
  "profiles": {
    "lowercase-image-sha256": {"frame": true, "settings": "1,02,03"}
  }
}
```

OnFrame receives a 1-based frame, work RAM and the current two controller masks. Both callbacks expose RAM 0000 through 07FF. Keep spans local to the call. Successful edits accumulate in ordinal manifest filename order. An exception drops that call's buffered changes and disables the package for this launch.

## Install and remove

1. Calculate lowercase SHA-256 over the exact .nes file including its header. Use sha256sum or PowerShell Get-FileHash. Put the digest in the JSON profile key. Settings and selected offsets are editable without rebuilding.
2. Beside the running Game.dll or published executable, create mods/. Copy the built DLL from the template's bin/Release/net10.0 and its same-stem JSON there. For a development game use the game's bin/Release/net10.0/mods/.
3. DLLs have full process permissions. Review code and settings. Only with authorization, add the approved DLL's SHA-256 alone on a new line of trusted-mods.txt beside the executable, outside mods/. Preserve existing approvals. Never import another person's trust list. Recheck changed builds.
4. Restart and check stderr for the load or skip reason. Change the manifest suffix to .json.disabled to undo one mod. Remove obsolete approvals after checking for other users of the same DLL. After regeneration copy reviewed packages and verify approvals for the new folder.
