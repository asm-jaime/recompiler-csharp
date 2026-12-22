namespace GenesisRecompiler.Runtime;

public sealed class InstructionProfile
{
    private readonly Dictionary<uint, long> visits = [];
    private readonly Dictionary<uint, long> compilations = [];
    private readonly Dictionary<uint, uint> rules = [];
    private readonly HashSet<uint> hardware = [];

    public IReadOnlyDictionary<uint, long> Visits => visits;
    public IReadOnlyDictionary<uint, long> Compilations => compilations;
    public IReadOnlyDictionary<uint, uint> Rules => rules;
    public IReadOnlySet<uint> Hardware => hardware;

    internal void Visit(uint address)
    {
        visits[address] = visits.GetValueOrDefault(address) + 1;
    }

    internal void Compiled(uint address)
    {
        compilations[address] = compilations.GetValueOrDefault(address) + 1;
    }

    internal void Call(uint address, uint rule)
    {
        rules[address] = rule;
    }

    internal void Device(uint address)
    {
        hardware.Add(address);
    }

    internal void Access(uint address, uint location)
    {
        if (location is >= 0xA00000 and < 0xA20000 || (location & 0xE700E0) == 0xC00000)
        {
            Device(address);
        }
    }
}
