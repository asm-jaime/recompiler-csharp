# One cue

1. Record cue and another scene. [Replay](investigate.md).
2. `python3 S/proof.py events RUN FIRST LAST 4000 4017`. Frame, cycle, read/write, address, byte.
3. `python3 S/find.py game sound`. Store bases. Add X or Y. Match timer writes to channel and frame.
4. Read C# above store. Trace period lookup back to note read. Check stream pointer, index and stride at break.
5. `python3 S/find.py game code PRG` on reader. Check each `table PRG`. Shared pitch tables affect other cues.
6. [Copy](copy.md) only verified note bytes. Keep rests, controls, length and end markers. Check exact writes and timing, audio, other cue and undo.

No universal note format. See Runtime/AudioUnit.cs for clock and channels.
