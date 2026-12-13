namespace NesRecompiler.Runtime;

public delegate void FrameHook(int frame, Span<byte> ram, Span<byte> pads);
public delegate void InstructionHook(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers);

public sealed partial class DendyConsole
{
    private readonly Dictionary<int, InstructionHook> instructions = new();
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

    private void RunInstructionHooks()
    {
        var pc = Cpu.ProgramCounter;
        if (pc < 0x8000 || Cpu.InterruptPending)
        {
            return;
        }
        var offset = ProgramOffset(pc);
        if (instructions.TryGetValue(offset, out var hook))
        {
            var state = Cpu.State;
            Span<byte> values = stackalloc byte[] { state.Accumulator, state.X, state.Y };
            hook(Frame + 1, pc, offset, memory.WorkRam, values);
            Cpu.UpdateRegisters(values);
        }
    }
}

public sealed partial class RecompiledMachine
{
    internal bool InterruptPending => irqPending || nmiPending;

    internal void UpdateRegisters(ReadOnlySpan<byte> values)
    {
        State = State with { Accumulator = values[0], X = values[1], Y = values[2] };
    }
}
