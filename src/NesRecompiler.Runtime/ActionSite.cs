namespace NesRecompiler.Runtime;

public sealed record ActionSite(string Target, int Offset, int Pc, int Selector, int EntryX, int EntryY,
    int OtherX, int OtherY, byte DecreaseX, byte IncreaseX);
