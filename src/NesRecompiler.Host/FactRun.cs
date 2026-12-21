using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

public sealed class FactRun : IRecompiledProgram
{
    private readonly DendyConsole console;
    private readonly IRecompiledProgram program;
    private readonly List<byte[]> frames = [];
    private readonly List<HashSet<int>> sites = [];
    private readonly HashSet<(int Site, int Address)> writes = [];
    private readonly HashSet<(int Site, int Address)> reads = [];
    private readonly List<string> failures = [];
    private int offset;
    private bool dataRead;

    public FactRun(NromCartridge cartridge, IRecompiledProgram program, string? mods)
    {
        this.program = program;
        console = DendyConsole.PowerOn(cartridge);
        if (program is IProgramData data)
        {
            data.Install(console);
        }
        if (mods != null)
        {
            new GameMods().Install(mods, console, program);
        }
        console.Cpu.DataRead += _ => dataRead = true;
        console.Cpu.BusAccessed += Observe;
    }

    public byte? InitialFrameCounter => program.InitialFrameCounter;

    public void Step(RecompiledMachine machine)
    {
        if (machine.InterruptPending || !machine.ExecutingProgramRom)
        {
            offset = -1;
        }
        else
        {
            offset = machine.ProgramOffset(0);
            sites[^1].Add(offset);
        }
        program.Step(machine);
    }

    private void Observe(BusAccess access)
    {
        var address = access.Address switch
        {
            < 0x2000 => access.Address & 0x7FF,
            < 0x4000 => access.Address & 0x2007,
            _ => access.Address
        };
        if (access.Kind == BusAccessKind.Write)
        {
            writes.Add((offset, address));
        }
        if (dataRead)
        {
            reads.Add((offset, address));
            dataRead = false;
        }
        if (console.Cycles == console.LastFrameCycle)
        {
            var snapshot = new byte[2048];
            for (ushort index = 0; index < snapshot.Length; index++)
            {
                snapshot[index] = console.Peek(index);
            }
            frames.Add(snapshot);
        }
    }

    public void Play(int count, string[] script, int pressFrom = int.MaxValue, byte button = 0, string? checkpoint = null)
    {
        if (checkpoint != null)
        {
            script = ["--load-state", checkpoint, .. script];
        }
        var replay = new ReplayDebug(console, this, count.ToString(), script, "").Input;
        byte first = 0;
        byte second = 0;
        for (var frame = 1; frame <= count; frame++)
        {
            if (replay.Changes.TryGetValue(frame, out var value))
            {
                first = value;
                second = replay.Second[frame];
                console.Keys = replay.Keyboard.GetValueOrDefault(frame);
            }
            if (frame >= pressFrom)
            {
                first |= button;
            }
            console.ResetPressed = replay.Resets.Contains(frame);
            Advance(first, second);
        }
    }

    public void Advance(byte first, byte second = 0)
    {
        console.PlayerOne = first;
        console.PlayerTwo = second;
        dataRead = false;
        sites.Add([]);
        console.RunFrame(this);
    }

    public byte Read(int frame, int address) => frames[frame - 1][address];
    public byte ObjectField(int frame, int start, int stride, int entry) => Read(frame, start + stride * entry);

    public bool Matches(int address, string expected)
    {
        var values = frames.Select(frame => frame[address]).ToArray();
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(values)) == expected;
    }

    public bool Closer(int field, int control, int expected)
    {
        var count = 0;
        for (var index = 1; index < frames.Count; index++)
        {
            var before = frames[index - 1];
            var after = frames[index];
            if (before[field] != after[field] && Math.Abs(after[field] - after[control]) < Math.Abs(before[field] - before[control]))
            {
                count++;
            }
        }
        return count == expected;
    }

    public bool Executed(int[] offsets) => offsets.All(offset => sites.Any(frame => frame.Contains(offset)));

    public bool Visits(int start, int end, int[] offsets)
    {
        return sites.Skip(start - 1).Take(end - start + 1).All(frame => offsets.All(frame.Contains));
    }

    public bool Touches(int[] offsets, int start, int count, int stride)
    {
        return Enumerable.Range(0, count).All(index => offsets.Any(site =>
            reads.Contains((site, start + index * stride)) || writes.Contains((site, start + index * stride))));
    }

    public bool Writes(int address, int[] expected)
    {
        return writes.Where(pair => pair.Address == address && pair.Site >= 0).Select(pair => pair.Site).ToHashSet().SetEquals(expected);
    }

    public void Check(string label, bool matches)
    {
        if (!matches)
        {
            failures.Add(label);
        }
    }

    public string[] Failures => failures.ToArray();
}
