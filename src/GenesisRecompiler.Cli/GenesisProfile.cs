using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Cli;

public sealed class GenesisProfile(byte[] image)
{
    private readonly GenesisRegion region = new GenesisRegionReader().Read(image);

    public string Console => "Genesis";
    public string Region => region.Pal switch { true => "PAL", false => "NTSC" };
    public uint MasterClockHz => region.MasterClock;
    public int LinesPerFrame => region.LinesPerFrame;
    public int MasterCyclesPerInstruction => GenesisConsole.MasterCyclesPerInstruction;

    public override string ToString() =>
        $"{Console} {Region} | {MasterClockHz} Hz master clock | {LinesPerFrame} lines/frame | " +
        $"{MasterCyclesPerInstruction} master cycles/instruction (approximate)";
}
