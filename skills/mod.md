---
name: mod
description: Create, prove, package, release and undo a mod or patch for any recompiled game (NES, Genesis, PlayStation). Use when the user wants to change rules, numbers, text, pictures, sound or behavior of a game that was turned into C#.
---

# Mod a recompiled game

A recompiled game is a C# project, so a mod is a C# project too. The steps are
the same for every console. Only the kind of hook differs, and section 2 shows
how to choose it. To make the game project first, see [recompile.md](recompile.md).

## Rules

1. **A mod is its own project, outside the game folder.** The game never refers
   to a mod. The original stays the clean base that can always be released again.
2. **Change the game in layers.** Prefer, in this order: a setting, a typed DLL,
   a hook DLL, a replaced resource, a private copy with edited C#. Take the first
   one that can do the job.
3. **Prove the place before changing it.** An address or name is a guess until a
   run shows it.
4. **Prove the result with the same input:** without the mod, with it, and after
   removing it. The last run must equal the first, byte for byte.
5. **Every mod has its own `command.release.sh`,** as every game has.
6. **Ask before running or installing a DLL.** It has all rights of the user.
   Keep images, saves and extracted game data private.

## 1. Look here first

| Look at | To learn |
|---|---|
| `map.txt` | console, digest, start file, test command |
| `Contracts/README.txt` | the typed mod format this game accepts |
| `Contracts/Extra/` | a sample mod already filled in for this game, with a valid target and digest |
| `AmountRules.cs` under `Rules/` | all numbers a typed mod can change |
| `fields.tsv`, `routines.tsv`, `tables.tsv` | who uses an address, and in which file |
| `Host/` | which hooks this game offers |

Search the indexes. Do not read the generated C# from top to bottom.

Mistakes that cost the most time:

- Taking a similar number for the right one. A game has many counters that hold 3.
- Trusting a build or a "Mod loaded" line as proof. They prove nothing about the
  change.
- Finding one place that shows a value and missing the others: a second screen,
  a saved copy, a table.
- Changing shared data. A tile, sound or table can have several users.
- Assuming an address holds in another version of the game. Check the digest.
- Assuming a length limit without checking. A resource edited in place must fit.
  A hook can put longer data elsewhere.

## 2. Choose the kind of mod

| The change | Kind | Works on |
|---|---|---|
| a number the game adds or subtracts, such as lives, damage, money | **typed DLL** | all consoles |
| new behavior, text of any length, changed pictures, new rules | **hook DLL** | NES, PlayStation, partly Genesis |
| a picture, color, sound or data table of the same shape | **resource** | depends on the console, see `resources/` |
| something no hook reaches | **private copy** | all consoles |

If the game offers no typed target for a number, record the place with a longer
trace and generate again. If that finds nothing, use a hook.

### Typed DLL

Copy `Contracts/` from the game to a new folder. `Extra/` is the mod: rename the
folder, `Extra.csproj` and `Extra.json` to one new name, and change `Extra.json`
inside the project file too. Add `command.release.settings` (section 5).

```text
MoreLives/
  Retro.Modding.dll
  MoreLives/
    MoreLives.csproj
    MoreLives.json
    Gameplay.cs
    command.release.sh     copied from Contracts/
```

```csharp
using Retro.Modding;

public sealed class Gameplay(string settings) : Modifier
{
    public override uint Replace(uint original) => uint.Parse(settings);
}
```

```json
{
  "contract": "retro.gameplay/1",
  "id": "more-lives",
  "operation": "Replace",
  "profiles": {
    "DIGEST_FROM_EXTRA_JSON": { "target": "amount.ram-32.u8.subtract-1/1", "settings": "0" }
  }
}
```

`operation` names the method that is overridden: `Replace`, `Add` or `Multiply`.
Take the digest and target from the game's own files, never from another game.
The target above is an example. `Contracts/README.txt` describes other targets.

### Hook DLL

| Console | Interface | What a hook can do |
|---|---|---|
| NES | `public class GameplayV1(string settings)`, contract `nes.gameplay/1` | `OnFrame` changes RAM and buttons each frame, `BeforeInstruction` changes RAM and registers before a program offset. See `resources.howto/howto.gameplay-mods.txt` |
| Genesis | `PlayerTwoV1` and `SpriteColorV1` | plays the second controller, recolors sprites. See `resources.howto/howto.genesis-gameplay-mods.txt` |
| PlayStation | a class that implements `IGameMod` | `console.Code.Hook(ADDRESS, cpu => ...)` runs before a block of game code and can change registers and memory or skip the block |

A PlayStation mod refers to the built game and keeps its files in one folder:

```text
MyPatch/
  MyPatch.csproj         refers to the game's Game.dll with Private="false"
  Patch.cs               Name => "mypatch"
  mods/mypatch/          data the mod reads, such as texts or pictures
  tests.unit/
  command.release.sh     copied from Contracts/Folder/
```

```csharp
using Ps1Recompiler.Host;
using Ps1Recompiler.Runtime;

public sealed class Patch : IGameMod
{
    public string Name => "mypatch";

    public void Install(Ps1Console console, string folder)
    {
        console.Code.Hook(0x80012344, cpu =>
        {
            cpu.V0 = 9;
            return null;
        });
    }
}
```

Returning `null` continues with the original code. Returning an address jumps
there. Keep large data in `console.ModMemory`, which the game sees at
`Ps1Console.ModMemoryAddress`. A function with a hook inside it runs from the
original program in memory, so edits of that function in `Recompiled/` do not
apply while the hook is installed.

### Resource

Copy the original file, change the copy and keep palette, size and order unless
a guide says otherwise. NES: `resources/graphics.txt`. Genesis: `--extract` and
`resources.howto/howto.genesis-change-png-resource.txt`. PlayStation: put a file
with the same name and length in a folder and start with `--files FOLDER`, or
replace it when it is loaded with a hook, which removes the length limit.

### Private copy

Copy the whole game project, edit C# there and release it to another folder.
Keep the difference as a patch file, because generating the game again does not
keep edits.

## 3. Find the place

1. Write down two facts to check: one thing that must change, and one that must
   stay.
2. Record a short run that reaches the event, and a second one that differs in a
   single button or number.
3. Compare both runs. Memory that differs in the right way is a candidate. A
   screen text or picture can be searched in memory directly.
4. Look the address up in `fields.tsv` or with `find-writers`, open the function,
   read what happens before the write.
5. Test the guess: change the value once, at that place, and predict what the
   game will show. If the prediction fails, the place is wrong.

NES has scripts that do these steps: `tools/nes/guides/start.md` lists the first
command for actors, numbers, tables, speed, pictures and music.

## 4. Prove it

**Unit tests first.** Keep decisions in plain classes without console types, so
they can be tested in milliseconds: text wrapping, damage formulas, file parsing,
picture packing. Write a named failing test, see it fail, then write the code.
Test at least one normal case, one that must stay unchanged, limits such as 0 and
the largest value, and broken input files.

```sh
dotnet test tests.unit -c Release
```

**Then three runs with the same buttons:**

| Run | How | Must be |
|---|---|---|
| before | `--no-mods` | the original |
| with mod | normal start | changed only where predicted |
| after | mod removed | equal to "before", byte for byte |

Commands for runs without a window are in [recompile.md](recompile.md), section 5.
Compare all pictures and saves, then look at the changed pictures yourself. Use a
copy of the save, never the user's own. A difference earlier than expected means a
wrong condition or a wrong place. No difference means the mod did not load, the
run did not reach the event, or the target is wrong: read the messages on stderr.

Check that every place of the change was visited. If the change covers many texts
or screens, list all of them from the data and mark which ones a run has shown.
Say plainly which ones were not seen.

## 5. Release

The mod's `command.release.sh` reads the same `command.release.settings` as a game:

```sh
target_host="user@computer"      # leave empty for this computer
target_folder="D:/games/my-game" # folder with the game's executable
target_runtime="win-x64"
```

```sh
./command.release.sh show
./command.release.sh package     # only build the package
./command.release.sh             # install and approve
```

It builds the DLL, copies it with its files into `mods/` and adds the SHA-256 of
the DLL to `trusted-mods.txt` beside the game. A game runs only approved DLLs, and
a rebuilt DLL needs a new approval. The script does that too. The game itself is
not rebuilt and must have been released first. Restart it after an install.

| Kind | Script | Installed as |
|---|---|---|
| typed DLL, NES hook, Genesis hook | `Contracts/command.release.sh` | `mods/NAME.dll` and `mods/NAME.json` |
| PlayStation hook with files | `Contracts/Folder/command.release.sh` | `mods/NAME/`, with a record of all files in `artifacts/release/` |

## 6. Keep track and undo

- The mod project is the source of truth. Put it under version control, together
  with notes on each proven address and how it was proven.
- Do not edit files in the installed game. Change them in the mod project and
  release again. The folder script stops when it finds such edits.
- One session without mods: start the game with `--no-mods`.
- Turn one mod off: move its files from `mods/` to a folder beside it, restart.
- Remove it: delete its files from `mods/` and its line from `trusted-mods.txt`.
- Start clean: release the original game project into a new folder, with no mod
  release. Copy the saves over if they are wanted.
- After generating the game again, repeat the three runs. Addresses stay the same
  for the same image. Names of files and methods may not.

## 7. Report

Tell the user what changed and since which moment, what was checked and stayed the
same, what was not reached, where the package is, how to start with and without
it, and how to remove it.
