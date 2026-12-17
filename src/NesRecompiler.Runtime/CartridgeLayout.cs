namespace NesRecompiler.Runtime;

public sealed record CartridgeLayout(int HeaderSize, int ProgramSize, int CharacterSize,
    int Mapper, int Submapper, int ProgramRamSize, int CharacterRamSize, byte Flags, int FooterSize = 0);
