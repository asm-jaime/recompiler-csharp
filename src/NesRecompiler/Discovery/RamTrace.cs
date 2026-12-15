using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public readonly record struct RamAccess(int Frame, CpuState Registers, Instruction? Instruction,
    ushort Address, BusAccess Bus, bool Dummy, bool Dma);

public sealed partial class RamField(int address, int frame)
{
    public int Address { get; } = address;
    public int FirstFrame { get; } = frame;
    public int LastFrame { get; private set; }
    public Dictionary<int, long> Writers { get; } = [];
    public Dictionary<int, long> Readers { get; } = [];
    public HashSet<byte> Values { get; } = [];

    internal void Record(RamAccess access)
    {
        if (access.Bus.Kind == BusAccessKind.Read && lastWrite == access.Frame)
        {
            ReadAfterWrite = true;
        }
        if (access.Bus.Kind == BusAccessKind.Write)
        {
            lastWrite = access.Frame;
        }
        SpriteBuffer |= access.Dma;
        LastFrame = access.Frame;
        Values.Add(access.Bus.Value);
        var sites = access.Bus.Kind switch
        {
            BusAccessKind.Read => Readers,
            _ => Writers
        };
        var offset = access.Instruction?.ProgramOffset ?? -1;
        sites[offset] = sites.GetValueOrDefault(offset) + 1;
    }
}

public sealed partial class ExecutionMap
{
    private Instruction? active;
    private CpuState registers;
    private bool operandRead;
    private int dmaRemaining;
    private Instruction? dmaSource;
    private CpuState dmaRegisters;
    public event Action<RamAccess>? RamAccessed;
    public Dictionary<int, RamField> Fields { get; } = [];

    private void ObserveBus(BusAccess access)
    {
        if (console.Cycles == DendyConsole.FirstFrameCycles + (long)Snapshots.Count * DendyConsole.CyclesPerFrame)
        {
            var snapshot = new byte[2048];
            for (ushort index = 0; index < snapshot.Length; index++)
            {
                snapshot[index] = console.Peek(index);
            }
            Snapshots.Add(snapshot);
        }
        ReadController |= operandRead && access.Address == Ports.ControllerOne;
        var data = operandRead;
        operandRead = false;
        if (active != null && dmaRemaining == 0 && access.Address >= 0x2000)
        {
            if (site != null && (access.Address <= 0x4017 || access is { Address: >= 0x8000, Kind: BusAccessKind.Write }))
            {
                site.DeviceAccesses++;
            }
            ObservePort(active, access, data);
        }
        if (access is { Address: 0x4014, Kind: BusAccessKind.Write })
        {
            dmaRemaining = 256;
            dmaSource = active;
            dmaRegisters = registers;
        }
        if (access is { Address: >= 0x2000 and < 0x4000, Kind: BusAccessKind.Write } && (access.Address & 7) == 4)
        {
            ObserveSprite();
        }
        if (access is { Kind: BusAccessKind.Write, Address: >= 0x2000 and < 0x4000 } &&
            (access.Address & 7) == 7 && copySource != null && dmaRemaining == 0)
        {
            copySource.VideoUpload = true;
        }
        if (access.Address >= 0x2000)
        {
            return;
        }
        var dma = dmaRemaining > 0 && access.Kind == BusAccessKind.Read;
        var pull = active?.Operation is Operation.PullAccumulator or Operation.PullStatus
            or Operation.ReturnFromInterrupt or Operation.ReturnFromSubroutine &&
            registers.StackPointer != console.Cpu.State.StackPointer;
        var dummy = access.Kind == BusAccessKind.Read && !data && !pull && !dma;
        var address = (ushort)(access.Address & 0x7FF);
        var observed = new RamAccess(frame, registers, active, address, access, dummy, dma);
        if (dma)
        {
            observed = observed with { Instruction = dmaSource, Registers = dmaRegisters };
        }
        RamAccessed?.Invoke(observed);
        if (dummy)
        {
            return;
        }
        if (!Fields.TryGetValue(address, out var field))
        {
            field = new RamField(address, frame);
            Fields.Add(address, field);
        }
        field.Record(observed);
        if (!dma)
        {
            Actors.Access(site, observed);
        }
        if (dma)
        {
            dmaByte = address;
            Actors.Upload(frame, console.SpriteAddress, address, access.Value);
        }
        else if (active != null)
        {
            ObserveIndex(active, address);
            site?.Examples.TryAdd(access.Value, (frame, registers.X, registers.Y));
        }
        if (access.Kind == BusAccessKind.Write)
        {
            lastSource[address] = copySource?.Address;
        }
        if (data && active != null)
        {
            if (active.Mode is AddressMode.IndexedIndirect or AddressMode.IndirectIndexed or AddressMode.Indirect &&
                ++pointerReads <= 2)
            {
                field.Pointer = true;
            }
            else if (active.Operation is Operation.LoadAccumulator or Operation.LoadAccumulatorAbsolute)
            {
                loaded = field;
            }
        }
        if (access.Kind == BusAccessKind.Write && copySource != null)
        {
            if (active != null)
            {
                Role(active, "Copy");
            }
            field.Sources.Add(copySource.Address);
            field.CopyCount++;
        }
    }
}
