# NES Mod Kit

For any request to change, mod, trace, play or test the game, read
skills/nes-recompiler/SKILL.md first and follow it. In that file, SKILL means
the skills/nes-recompiler folder in this kit. Use its full path.

- Run Python as `{python}`.
- game/ holds the user's game as C#. If it is missing, ask the user to put one
  .nes file in rom/ and run `{start}`.
- Leave game/ unchanged. The skill tests every change in copies.
- Create each mod in a new, empty folder in this kit, such as mod-lives/.
- If `dotnet` is not found, it is in {dotnet}.
- When a mod ZIP passes its trial, tell the user to run
  `{start} install PATH/TO/MOD.zip`. For a changed copy of the game, tell the
  user to run `{start} play FOLDER`.
