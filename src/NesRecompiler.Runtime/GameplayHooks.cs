namespace NesRecompiler.Runtime;

public delegate void FrameHook(int frame, Span<byte> ram, Span<byte> pads);
public delegate void InstructionHook(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers);

public delegate void InstructionObserver(int frame, int pc, int offset, ReadOnlySpan<byte> ram, CpuState state);

public sealed partial class DendyConsole
{
    private readonly Dictionary<int, InstructionHook> instructions = new();
    private readonly Dictionary<int, InstructionObserver> observers = new();
    public event FrameHook? FrameStarting;
    public int ProgramSize => original.Length;

    public void BeforeInstruction(int offset, InstructionHook hook)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(offset, ProgramSize);
        if (instructions.TryGetValue(offset, out var previous))
        {
            hook = previous + hook;
        }
        instructions[offset] = hook;
    }

    public void AfterInstruction(int offset, InstructionObserver observer)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(offset, ProgramSize);
        if (observers.TryGetValue(offset, out var previous))
        {
            observer = previous + observer;
        }
        observers[offset] = observer;
    }

    private void StartFrame()
    {
        if (FrameStarting is null)
        {
            return;
        }
        Span<byte> pads = stackalloc byte[] { PlayerOne, PlayerTwo };
        FrameStarting(Frame + 1, memory.WorkRam, pads);
        PlayerOne = pads[0];
        PlayerTwo = pads[1];
    }

    private void RunWithHooks(IRecompiledProgram program)
    {
        var pc = Cpu.ProgramCounter;
        if (!IsProgramRom(pc) || Cpu.InterruptPending)
        {
            program.Step(Cpu);
            return;
        }
        var frame = Frame + 1;
        var offset = ProgramOffset(pc);
        if (instructions.TryGetValue(offset, out var hook))
        {
            var state = Cpu.State;
            Span<byte> values = stackalloc byte[] { state.Accumulator, state.X, state.Y };
            hook(frame, pc, offset, memory.WorkRam, values);
            Cpu.UpdateRegisters(values);
        }
        program.Step(Cpu);
        if (observers.TryGetValue(offset, out var observer))
        {
            observer(frame, pc, offset, memory.WorkRam, Cpu.State);
        }
    }
}

public sealed partial class RecompiledMachine
{
    public bool InterruptPending => irqPending || nmiPending;

    internal void UpdateRegisters(ReadOnlySpan<byte> values)
    {
        State = State with { Accumulator = values[0], X = values[1], Y = values[2] };
    }
}
