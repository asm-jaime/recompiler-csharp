using NesRecompiler.Runtime;

namespace NesRecompiler.Splitting;

internal sealed class MenuSession
{
    private const int FrameBudget = 6000;
    private readonly NromCartridge cartridge;
    private readonly DendyConsole console;
    private readonly IRecompiledProgram program;
    private readonly HashSet<ushort> launchWrites = [];
    private readonly HashSet<int> launchReads = [];
    private readonly HashSet<ushort> lowPorts = [];
    private int reads;
    private bool mapperWrite;
    private bool launching;
    private bool bankWrite;

    public int Frames { get; private set; }
    public int Handoffs { get; private set; }
    public ReadOnlySpan<byte> WorkRam => console.WorkRam;
    public IReadOnlyCollection<int> LaunchReads => launchReads;

    public MenuSession(NromCartridge cartridge, IRecompiledProgram program, bool ntsc)
    {
        this.cartridge = cartridge;
        this.program = program;
        console = DendyConsole.PowerOn(cartridge, ntsc);
        console.Cpu.BusAccessed += Observe;
        console.Cpu.DataRead += ObserveInput;
    }

    public MenuCheckpoint Save() => new(console);

    private void ObserveInput(ushort address)
    {
        if (launching && address < 0x2000)
        {
            address &= 0x7FF;
            if (!launchWrites.Contains(address))
            {
                launchReads.Add(address);
            }
        }
    }

    private void Observe(BusAccess access)
    {
        if (access.Kind == BusAccessKind.Write)
        {
            if (launching && access.Address < 0x2000)
            {
                launchWrites.Add((ushort)(access.Address & 0x7FF));
            }
            else if (launching && access.Address is >= 0x6000 and < 0x8000)
            {
                launchWrites.Add(access.Address);
            }
            else if (launching && access.Address is >= 0x4020 and < 0x6000)
            {
                lowPorts.Add(access.Address);
            }
            if (access.Address >= 0x4020)
            {
                bankWrite = mapperWrite = true;
            }
        }
        else if (access.Address == 0x4016)
        {
            reads++;
        }
    }

    public bool WaitForController()
    {
        reads = 0;
        var first = -1;
        for (var frame = 0; frame < 180; frame++)
        {
            Advance(0);
            if (reads >= 8)
            {
                if (first >= 0 && frame - first >= 3)
                {
                    return true;
                }
                if (first < 0)
                {
                    first = frame;
                    reads = 0;
                }
            }
        }
        return false;
    }

    public bool Move(byte button)
    {
        var original = console.ProgramOffset(0xFFFC);
        mapperWrite = false;
        reads = 0;
        for (var frame = 0; frame < 24 && reads < 8; frame++)
        {
            if (Advance(button, original))
            {
                return false;
            }
        }
        if (reads < 8)
        {
            return false;
        }
        reads = 0;
        for (var frame = 0; frame < 24; frame++)
        {
            if (Advance(0, original))
            {
                return false;
            }
            if (frame >= 2 && reads >= 16)
            {
                return true;
            }
        }
        return false;
    }

    public CapturedGame? Launch(byte button)
    {
        reads = 0;
        lowPorts.Clear();
        launchWrites.Clear();
        launchReads.Clear();
        launching = true;
        mapperWrite = false;
        var original = console.ProgramOffset(0xFFFC);
        for (var frame = 0; frame < 72; frame++)
        {
            if (frame >= 2 && reads >= 8)
            {
                button = 0;
            }
            if (Advance(button, original))
            {
                launching = false;
                Handoffs++;
                var handoff = new MenuHandoff(console);
                handoff.ObserveBoot(() =>
                {
                    for (var boot = 0; boot < 4; boot++)
                    {
                        Advance(0);
                    }
                }, launchWrites.Concat(launchReads.Select(address => (ushort)address)));
                return new HandoffImage(cartridge, handoff, lowPorts).Cut();
            }
        }
        launching = false;
        return null;
    }

    public void Release()
    {
        for (var frame = 0; frame < 18; frame++)
        {
            Advance(0);
        }
    }

    private bool Advance(byte buttons, int original = -1)
    {
        if (++Frames > FrameBudget)
        {
            throw new InvalidDataException("Menu search exceeded the frame budget.");
        }
        console.PlayerOne = buttons;
        var cpu = console.Cpu;
        var start = console.Frame;
        var previousBank = console.ProgramOffset(0xFFFC);
        while (console.Frame == start)
        {
            var source = cpu.ProgramCounter;
            bankWrite = false;
            program.Step(cpu);
            var switched = false;
            if (bankWrite)
            {
                var currentBank = console.ProgramOffset(0xFFFC);
                switched = currentBank != previousBank;
                previousBank = currentBank;
            }
            if (original < 0 || !mapperWrite || reads == 0 || cpu.ProgramCounter < 0x8000)
            {
                continue;
            }
            if (source is < 0x2000 or >= 0x6000 and < 0x8000)
            {
                var opcode = console.Peek(source);
                if (opcode is 0x4C or 0x6C)
                {
                    return true;
                }
                if (launching && opcode == 0x20)
                {
                    if (!ReturnsToLauncher((ushort)(source + 3)))
                    {
                        return true;
                    }
                    previousBank = console.ProgramOffset(0xFFFC);
                    continue;
                }
            }
            if (console.ProgramOffset(0xFFFC) != original && (switched ||
                source < 0x8000 && console.Peek(source) is 0x60 or 0x40 ||
                cpu.ProgramCounter == (console.Peek(0xFFFC) | (console.Peek(0xFFFD) << 8))))
            {
                return true;
            }
        }
        return false;
    }

    private bool ReturnsToLauncher(ushort address)
    {
        var call = Save();
        launching = false;
        console.PlayerOne = 0;
        for (var frame = 0; frame < 320; frame++)
        {
            if (++Frames > FrameBudget)
            {
                throw new InvalidDataException("Menu search exceeded the frame budget.");
            }
            var start = console.Frame;
            while (console.Frame == start)
            {
                program.Step(console.Cpu);
                if (console.Cpu.ProgramCounter == address)
                {
                    launching = true;
                    return true;
                }
            }
        }
        call.Restore();
        return false;
    }
}
