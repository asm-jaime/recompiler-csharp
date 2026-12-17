using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public sealed partial class ExecutionMap
{
    internal List<Dictionary<(CopiedRoutine Routine, ushort Pc), long>> RamTraces { get; } = [];

    public void RunRamTrace(IRecompiledProgram program, int frames, IReadOnlyDictionary<int, byte> buttons,
        IReadOnlyDictionary<int, byte>? second = null, IReadOnlyDictionary<int, SuborKeys>? keyboard = null,
        IReadOnlySet<int>? resets = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
        if (program is not ICopiedCodeTrace trace)
        {
            throw new ArgumentException("RAM discovery requires a trace program.", nameof(program));
        }
        var replay = DendyConsole.PowerOn(cartridge);
        var observer = new RamObserver(program, trace);
        for (var number = 1; number <= frames; number++)
        {
            if (buttons.TryGetValue(number, out var next))
            {
                replay.PlayerOne = next;
                replay.PlayerTwo = second?.GetValueOrDefault(number) ?? 0;
                replay.Keys = keyboard?.GetValueOrDefault(number) ?? default;
            }
            replay.ResetPressed = resets?.Contains(number) == true;
            replay.RunFrame(observer);
        }
        RamTraces.Add(observer.Visits);
        foreach (var site in observer.Visits.Keys)
        {
            RamCode.TryAdd(site, 0);
        }
    }

    private sealed class RamObserver(IRecompiledProgram program, ICopiedCodeTrace trace) : IRecompiledProgram
    {
        public Dictionary<(CopiedRoutine Routine, ushort Pc), long> Visits { get; } = [];

        public void Step(RecompiledMachine machine)
        {
            var pc = machine.ProgramCounter;
            if (machine.ExecutingProgramRom)
            {
                program.Step(machine);
                return;
            }
            if (machine.TryEnterInterrupt())
            {
                return;
            }
            if (trace.StepCopy(machine) is not { } copy)
            {
                machine.StepRamRoutine();
                return;
            }
            var site = (copy, pc);
            Visits[site] = Visits.GetValueOrDefault(site) + 1;
        }
    }
}
