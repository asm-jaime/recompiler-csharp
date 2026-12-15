using NesRecompiler.Decoding;
using NesRecompiler.Runtime;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record MovementTest(TraceSite Load, TraceSite Branch, string Condition, byte Value, bool Taken);

internal sealed record Movement(int Frame, byte Index, byte X, byte Y, byte InitialProposalX, byte InitialProposalY, byte Buttons, byte InitialStack, byte DirectionIndex)
{
    public byte Stack { get; set; } = InitialStack;
    public byte ProposedX { get; set; } = InitialProposalX;
    public byte ProposedY { get; set; } = InitialProposalY;
    public int? DisplacementX { get; set; }
    public int? DisplacementY { get; set; }
    public string Direction => (ProposedX - X, ProposedY - Y) switch
    {
        (1, 0) => "Right",
        (-1, 0) => "Left",
        (0, 1) => "Down",
        (0, -1) => "Up",
        _ => "Unknown"
    };

    public string Request => (Buttons & 0xF0) switch
    {
        0 => "None",
        0x10 => "Up",
        0x20 => "Down",
        0x40 => "Left",
        0x80 => "Right",
        _ => "Unknown"
    };

    public List<MovementTest> Tests { get; } = [];
    public string Outcome { get; set; } = "Unknown";
    public bool Unsupported { get; set; }
    public bool SavedX { get; set; }
    public int Steps { get; set; }
}

internal sealed class MovementReplay(ActorStorage storage, IRecompiledProgram program, DendyConsole console,
    IEnumerable<TraceSite> sites) : IRecompiledProgram
{
    private readonly ILookup<ushort, TraceSite> byPc = sites.ToLookup(site => site.Pc);
    private readonly TraceSite stageX = storage.X.Scratch!;
    private readonly TraceSite stageY = storage.Y.Scratch!;
    private (TraceSite Site, byte Index, int Frame)? staged;
    private Movement? pending;

    public void Step(RecompiledMachine machine)
    {
        var pc = machine.ProgramCounter;
        if (pending == null && pc != stageX.Pc && pc != stageY.Pc)
        {
            program.Step(machine);
            return;
        }
        if (machine.TryEnterInterrupt())
        {
            staged = null;
            pending = null;
            return;
        }
        var before = machine.State;
        var site = byPc[pc].FirstOrDefault(candidate => Mapped(candidate.Code, machine));
        program.Step(machine);
        if (site == null)
        {
            pending = null;
            staged = null;
            return;
        }
        if (site == stageX || site == stageY)
        {
            Stage(site, before.X, before.StackPointer);
            return;
        }
        if (pending is not { } step)
        {
            return;
        }
        if (++step.Steps > 512 || console.Frame + 1 != step.Frame)
        {
            pending = null;
            return;
        }
        if (before.StackPointer != step.Stack)
        {
            return;
        }
        if (site == storage.SaveX || site == storage.SaveY)
        {
            if (before.X != step.Index)
            {
                pending = null;
            }
            else if (site == storage.SaveX)
            {
                step.SavedX = true;
                step.ProposedX = before.Accumulator;
            }
            else
            {
                step.ProposedY = before.Accumulator;
                if (step.SavedX)
                {
                    Complete(step, "Committed");
                }
                pending = null;
            }
        }
        else if (site.Code.Operation == ReturnFromSubroutine)
        {
            var continuation = site.At(machine.ProgramCounter);
            if (continuation is { Callers.Count: > 0 } && Mapped(continuation.Code, machine) &&
                continuation.Block().Contains(storage.Selector))
            {
                step.Stack = machine.State.StackPointer;
                return;
            }
            if (!step.SavedX)
            {
                Complete(step, "SkippedPair");
            }
            pending = null;
        }
        else if (site.Code.Mode == AddressMode.Relative && !step.Unsupported)
        {
            var test = Test(site, before.Accumulator, machine.ProgramCounter);
            if (test == null || step.Tests.Count >= 12)
            {
                step.Unsupported = true;
                return;
            }
            step.Tests.Add(test);
        }
    }

    private void Complete(Movement step, string outcome)
    {
        step.Outcome = outcome;
        step.DisplacementX = console.Peek((ushort)(storage.X.Base + step.Index)) - step.X;
        step.DisplacementY = console.Peek((ushort)(storage.Y.Base + step.Index)) - step.Y;
    }

    private void Stage(TraceSite site, byte index, byte stack)
    {
        pending = null;
        var frame = console.Frame + 1;
        if (staged is not { } other || other.Site == site || other.Index != index || other.Frame != frame)
        {
            staged = (site, index, frame);
            return;
        }
        staged = null;
        if (storage.Movements.Count >= 8192 || index > storage.Indices[^1] ||
            console.Peek(storage.Selector.Code.Operand) != index)
        {
            return;
        }
        pending = new Movement(frame, index, console.Peek((ushort)(storage.X.Base + index)),
            console.Peek((ushort)(storage.Y.Base + index)), console.Peek(stageX.Code.Operand),
            console.Peek(stageY.Code.Operand), console.PlayerOne, stack, console.Cpu.State.Y);
        storage.Movements.Add(pending);
    }

    private MovementTest? Test(TraceSite branch, byte value, ushort destination)
    {
        var source = branch;
        while (source.Predecessors is [var previous] && previous.Next == source)
        {
            if (previous.Code.Operation is LoadAccumulator or LoadAccumulatorAbsolute)
            {
                var condition = branch.Code.Operation switch
                {
                    BranchIfNegative => ">= 128",
                    BranchIfPositive => "< 128",
                    BranchIfEqual => "== 0",
                    BranchIfNotEqual => "!= 0",
                    _ => null
                };
                if (branch.Predecessors is [{ Code: { Operation: CompareAccumulator, Mode: AddressMode.Immediate } compare }])
                {
                    var relation = new IndexedRecovery().Relation(branch.Code.Operation);
                    if (relation == null)
                    {
                        return null;
                    }
                    condition = $"{relation} {compare.Operand}";
                }
                if (condition == null || branch.NextPc == branch.TakenPc)
                {
                    return null;
                }
                return new MovementTest(previous, branch, condition, value, destination == branch.TakenPc);
            }
            if (previous.Code.Mode != AddressMode.Relative &&
                !(source == branch && previous.Code is { Operation: CompareAccumulator, Mode: AddressMode.Immediate }))
            {
                break;
            }
            source = previous;
        }
        return null;
    }

    private bool Mapped(Instruction instruction, RecompiledMachine machine) =>
        instruction.ProgramOffset == machine.ProgramOffset(0) &&
        (instruction.OperandOffset == null || instruction.OperandOffset == machine.ProgramOffset(1)) &&
        (instruction.HighOffset == null || instruction.HighOffset == machine.ProgramOffset(2));
}
