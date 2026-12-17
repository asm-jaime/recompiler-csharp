# One-time setup

Do this once per project folder. If the project folder already contains a file named
`.installed`, stop: setup is done.

There is no install script. Check each item below, and install only what is missing, in the way
that suits the user's system. Ask the user before installing anything. If a step needs an
administrator password, give the user the command to run themselves.

## What is needed

1. **Git**, to download the recompiler's source and keep fixes on a branch.

2. **The .NET 10 SDK**, to build the recompiler and the generated games. The runtime alone is
   not enough, and neither is an older SDK such as .NET 8. An older version can stay installed
   beside it. Microsoft's installer at https://dot.net/v1/dotnet-install.sh can put version
   10.0 in `~/.dotnet` without administrator rights. If you install it there, set `DOTNET_ROOT`
   to `~/.dotnet` and put that folder first in `PATH` in every shell you use. Otherwise the
   system's older version is used and the build fails with error NETSDK1045.

3. **SDL2**, the library that provides the game window, sound and controls. Only the runtime
   library is needed. On Ubuntu and Debian the package is `libsdl2-2.0-0`. Converting and
   recording work without it, but playing in a window does not.

4. **Python 3.9 or newer**, for turning recorded frames into images and for the modding
   scripts. No extra Python packages are needed.

5. **The recompiler's source code**, from https://github.com/asm-jaime/recompiler-csharp.
   Clone the whole repository into the project folder as `recompiler-csharp`. Do not download
   the release ZIP, because it contains prebuilt programs instead of the source. If the folder
   already exists, keep it: it may hold local fixes that are not on GitHub. Do not clone over
   it, reset it or delete it.

6. **A folder named `rom`** in the project folder. The user puts a copy of a `.nes` file they
   own there. Do not look for ROMs online.

## Check that it works

- The list of installed .NET SDKs includes a version starting with 10.
- The project `recompiler-csharp/src/NesRecompiler.Cli` builds in Release mode without errors.
  The first build needs internet access to download its packages.
- The tests in `recompiler-csharp/tests/NesRecompiler.Tests` pass. This takes a minute or two.

## Finish

When all of this works, create `.installed` in the project folder. Write in it the date, the
.NET SDK version and where it is installed, and the recompiler commit. Then return to
[SKILL.md](SKILL.md). Do not run this setup again unless the user asks or a tool listed here has
gone missing.
