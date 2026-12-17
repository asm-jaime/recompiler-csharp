using Recompiler.Core;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public sealed class Scene
{
    private sealed class Observation
    {
        public int VisiblePixels { get; set; }
    }

    private readonly Dictionary<(int Frame, TileSample Sample), Observation> observations = [];
    private (int Frame, int X, int Y) lastDot;
    private Observation? winner;

    public IEnumerable<ResourceUse> Uses => observations.Select(item =>
    {
        var sample = item.Key.Sample;
        var layer = sample.Object switch { -1 => "Background", _ => "Sprite" };
        return new ResourceUse(item.Key.Frame, layer, sample.Left, sample.Top, sample.Pattern / 16,
            $"chr-{sample.Offset / 1024:D3}+{sample.Offset % 1024:X3}", sample.Palette % 4,
            $"{sample.Ink1:X2},{sample.Ink2:X2},{sample.Ink3:X2}", (sample.Flags & 64) != 0,
            (sample.Flags & 128) != 0, sample.Object >= 0 && (sample.Flags & 32) == 0,
            sample.Object, 1, sample.Rows, sample.Pattern / 16 % sample.Rows, item.Value.VisiblePixels);
    });

    public bool Observe(TileSample sample, int frame)
    {
        var key = (frame, sample with { X = 0, Y = 0 });
        if (!observations.TryGetValue(key, out var use))
        {
            use = new Observation();
            observations.Add(key, use);
        }
        var dot = (frame, sample.X, sample.Y);
        if (dot == lastDot && winner != null)
        {
            if ((sample.Flags & 32) != 0)
            {
                return false;
            }
            winner.VisiblePixels--;
        }
        use.VisiblePixels++;
        lastDot = dot;
        winner = use;
        return true;
    }

    public int[] Tiles { get; } = new int[256 * 240];
    public byte[] Colors { get; } = new byte[256 * 240];
}

public sealed class TileUse(TileSample sample, int frame, int id)
{
    public int Id { get; } = id;
    public TileSample Sample { get; } = sample;
    public int FirstFrame { get; } = frame;
    public int LastFrame { get; set; } = frame;
}

public sealed partial class ExecutionMap
{
    private readonly NromCartridge cartridge;
    internal NromCartridge Cartridge => cartridge;
    internal Dictionary<(ushort Origin, ushort Target, int Offset), long> RamJumps { get; } = [];
    internal Dictionary<(ushort Origin, ushort Port), long> RamAudio { get; } = [];
    internal Dictionary<(CopiedRoutine Routine, ushort Pc), long> RamCode { get; } = [];
    internal Instruction? FixedInstruction(ushort address)
    {
        if (cartridge.HasBankedProgram || address < 0x8000 ||
            !candidates.TryGetValue(cartridge.ProgramOffset(address), out var instructions))
        {
            return null;
        }
        return instructions.FirstOrDefault(code => code.Address == address);
    }
    internal List<ActorStorage> ActorTables { get; } = [];
    private ActorTrace Actors { get; } = new();
    private readonly Dictionary<int, List<Instruction>> candidates;
    private readonly DendyConsole console;
    private readonly Dictionary<Instruction, HashSet<Instruction>> links = [];
    private readonly Dictionary<Instruction, string> entries = [];
    private Instruction? current;
    private int frame;
    private Scene? scene;

    public Dictionary<int, Scene> Scenes { get; } = [];

    public Dictionary<Instruction, HashSet<ushort>> Visited { get; } = [];
    public Dictionary<int, HashSet<int>> Data { get; } = [];
    public Dictionary<TileSample, TileUse> Tiles { get; } = [];
    public Dictionary<Instruction, HashSet<Instruction>> Transfers { get; } = [];

    public ExecutionMap(NromCartridge cartridge, IReadOnlyList<Instruction> instructions)
    {
        this.cartridge = cartridge;
        console = DendyConsole.PowerOn(cartridge);
        candidates = instructions.GroupBy(i => i.ProgramOffset).ToDictionary(group => group.Key, group => group.ToList());
        console.Cpu.DataRead += ObserveData;
        console.Cpu.BusAccessed += ObserveBus;
        if (!cartridge.CharacterRom.IsEmpty)
        {
            console.TileSampled = ObserveTile;
        }
    }

    private void ObserveTile(TileSample sample)
    {
        var key = sample with { X = 0, Y = 0, Object = -1, Left = 0, Top = 0, Rows = 1 };
        if (Tiles.TryGetValue(key, out var tile))
        {
            tile.LastFrame = frame;
        }
        else
        {
            tile = new TileUse(sample, frame, Tiles.Count + 1);
            Tiles.Add(key, tile);
        }
        if (scene is not null && scene.Observe(sample, frame))
        {
            scene.Tiles[sample.Y * 256 + sample.X] = tile.Id;
        }
    }

    private void ObserveData(ushort address)
    {
        operandRead = true;
        if (current is null || !console.IsProgramRom(address))
        {
            return;
        }
        Role(current, "RomRead");
        var offset = console.ProgramOffset(address);
        if (!Data.TryGetValue(offset, out var readers))
        {
            readers = [];
            Data.Add(offset, readers);
        }
        readers.Add(current.ProgramOffset);
    }

    private Instruction? At(ushort address)
    {
        if (!console.IsProgramRom(address) || !candidates.TryGetValue(console.ProgramOffset(address), out var choices))
        {
            return null;
        }
        foreach (var choice in choices)
        {
            if (!cartridge.HasBankedProgram && choice.Address != address)
            {
                continue;
            }
            if (choices.Count == 1)
            {
                return choice;
            }
            if (choice.OperandOffset is int low && console.ProgramOffset((ushort)(address + 1)) != low)
            {
                continue;
            }
            if (choice.HighOffset is int high && console.ProgramOffset((ushort)(address + 2)) != high)
            {
                continue;
            }
            return choice;
        }
        return null;
    }

    private void Visit(Instruction instruction, ushort pc)
    {
        if (!Visited.TryGetValue(instruction, out var addresses))
        {
            addresses = [];
            Visited.Add(instruction, addresses);
        }
        addresses.Add(pc);
    }

    private void MarkEntry(Instruction? instruction, string name)
    {
        if (instruction is not null)
        {
            entries.TryAdd(instruction, name);
        }
    }

    private void Link(Instruction source, Instruction? target)
    {
        if (target is null)
        {
            return;
        }
        if (!links.TryGetValue(source, out var successors))
        {
            successors = [];
            links.Add(source, successors);
        }
        successors.Add(target);
    }

    private void Connect(Instruction source, Instruction target)
    {
        if (source.Operation is Operation.JumpToSubroutine or Operation.JumpIndirect or Operation.Break)
        {
            MarkEntry(target, "Routine");
        }
        else if (source.Operation is not (Operation.ReturnFromInterrupt or Operation.ReturnFromSubroutine))
        {
            Link(source, target);
        }
        if (source.Operation is Operation.JumpToSubroutine or Operation.JumpAbsolute or Operation.JumpIndirect)
        {
            if (!Transfers.TryGetValue(source, out var targets))
            {
                targets = [];
                Transfers.Add(source, targets);
            }
            targets.Add(target);
        }
    }

    public void UseStaticEntries()
    {
        MarkEntry(At(cartridge.ResetVector), "Reset");
        MarkEntry(At(cartridge.NmiVector), "Nmi");
        MarkEntry(At(cartridge.IrqVector), "Irq");
        if (cartridge.HasBankedProgram)
        {
            foreach (var pc in new[] { cartridge.ResetVector, cartridge.NmiVector, cartridge.IrqVector })
            {
                if (At(pc) is { } instruction)
                {
                    Visit(instruction, pc);
                }
            }
            return;
        }
        foreach (var instruction in candidates.Values.SelectMany(group => group))
        {
            Visit(instruction, instruction.Address);
            if (instruction.Operation is Operation.ReturnFromInterrupt or Operation.ReturnFromSubroutine or Operation.Break or Operation.JumpIndirect)
            {
                continue;
            }
            if (instruction.Operation is Operation.JumpAbsolute or Operation.JumpToSubroutine && At(instruction.Operand) is { } target)
            {
                Connect(instruction, target);
            }
            if (instruction.Operation != Operation.JumpAbsolute)
            {
                Link(instruction, At(instruction.NextAddress));
            }
            if (instruction.Mode is AddressMode.Relative)
            {
                Link(instruction, At((ushort)(instruction.NextAddress + (sbyte)instruction.Operand)));
            }
        }
    }

    public void Run(IRecompiledProgram program, int frames, Dictionary<int, byte> buttons, Dictionary<int, byte>? second = null,
        int? probeFrame = null, IReadOnlyDictionary<int, SuborKeys>? keyboard = null, IReadOnlySet<int>? resets = null)
    {
        ProbeStart = probeFrame ?? Math.Max(1, frames - 59);
        if (ProbeStart < 1 || ProbeStart > frames)
        {
            throw new ArgumentOutOfRangeException(nameof(probeFrame));
        }
        TraceFrames(program, frames, buttons, second, keyboard, resets);
        foreach (var storage in Actors.Find(this))
        {
            ActorTables.Add(storage);
            var replay = DendyConsole.PowerOn(cartridge);
            var movement = new MovementReplay(storage, program, replay, Sites);
            foreach (var pads in Script)
            {
                replay.PlayerOne = pads.First;
                replay.PlayerTwo = pads.Second;
                replay.Keys = pads.Keys;
                replay.ResetPressed = resetFrames.Contains(replay.Frame + 1);
                var reset = replay.ResetPressed;
                replay.RunFrame(movement);
                if (reset)
                {
                    movement = new MovementReplay(storage, program, replay, Sites);
                }
            }
        }
        if (ReadController && frames >= 2)
        {
            Experiment(program);
        }
    }

    private void TraceFrames(IRecompiledProgram program, int frames, IReadOnlyDictionary<int, byte> buttons,
        IReadOnlyDictionary<int, byte>? second, IReadOnlyDictionary<int, SuborKeys>? keyboard, IReadOnlySet<int>? resets)
    {
        if (resets != null)
        {
            resetFrames.UnionWith(resets);
        }
        var observer = new Observer(this, program);
        var interval = Math.Max(1, frames / 12);
        for (frame = 1; frame <= frames; frame++)
        {
            if (buttons.TryGetValue(frame, out var next))
            {
                console.PlayerOne = next;
                console.PlayerTwo = second?.GetValueOrDefault(frame) ?? 0;
                console.Keys = keyboard?.GetValueOrDefault(frame) ?? default;
            }
            console.ResetPressed = resetFrames.Contains(frame);
            Script.Add((console.PlayerOne, console.PlayerTwo, console.Keys));
            if (frame == frames || frame == 60 || frame % interval == 0)
            {
                scene = new Scene();
            }
            FrameSites.Add(new HashSet<Instruction>(ReferenceEqualityComparer.Instance));
            console.RunFrame(observer);
            if (resetFrames.Contains(frame))
            {
                current = null;
                site = null;
                active = null;
                loaded = null;
                copySource = null;
                operandRead = false;
                dmaRemaining = 0;
                dmaSource = null;
                Actors.Interrupt();
                observer = new Observer(this, program);
            }
            if (scene is not null)
            {
                console.Pixels.CopyTo(scene.Colors, 0);
                if (scene.Tiles.Any(id => id != 0))
                {
                    Scenes.Add(frame, scene);
                }
                scene = null;
            }
        }
    }

    private sealed class Observer(ExecutionMap map, IRecompiledProgram program) : IRecompiledProgram
    {
        private string entry = "Reset";

        public void Step(RecompiledMachine machine)
        {
            map.active = null;
            map.copySource = null;
            map.registers = machine.State;
            if (machine.TryEnterInterrupt())
            {
                map.site = null;
                map.Actors.Interrupt();
                map.loaded = null;
                entry = (machine.ProgramCounter == map.cartridge.NmiVector) switch
                {
                    true => "Nmi",
                    false => "Irq"
                };
                return;
            }
            var pc = machine.ProgramCounter;
            if (!machine.ExecutingProgramRom)
            {
                map.site = null;
                map.current = null;
                map.loaded = null;
                map.Actors.Interrupt();
                if (program is ICopiedCodeTrace trace && trace.StepCopy(machine) is { } copy)
                {
                    var site = (copy, pc);
                    map.RamCode[site] = map.RamCode.GetValueOrDefault(site) + 1;
                }
                else if (machine.StepRamRoutine() is { } port)
                {
                    var write = (pc, port);
                    map.RamAudio[write] = map.RamAudio.GetValueOrDefault(write) + 1;
                }
                if (machine.ExecutingProgramRom && map.console.Peek(pc) is 0x4C or 0x6C)
                {
                    var jump = (pc, machine.ProgramCounter, machine.ProgramOffset(0));
                    map.RamJumps[jump] = map.RamJumps.GetValueOrDefault(jump) + 1;
                }
                if (entry.Length == 0)
                {
                    entry = "Routine";
                }
                return;
            }
            var instruction = map.At(pc) ?? throw new InvalidOperationException(
                $"{machine.MissingInstruction().Message} Dendy frame {map.frame}.");
            map.FrameSites[^1].Add(instruction);
            map.Visit(instruction, pc);
            map.Follow(instruction, pc);
            if (entry.Length != 0)
            {
                map.MarkEntry(instruction, entry);
                entry = "";
            }
            else if (map.current is not null)
            {
                map.Connect(map.current, instruction);
            }
            if (instruction.Operation == Operation.JumpToSubroutine)
            {
                map.Link(instruction, map.At((ushort)(pc + 3)));
            }
            map.current = instruction;
            map.active = instruction;
            map.pointerReads = 0;
            if (instruction.Operation is Operation.StoreAccumulator or Operation.StoreAccumulatorAbsolute or Operation.StoreAccumulatorZeroPage)
            {
                map.copySource = map.loaded;
            }
            map.loaded = null;
            program.Step(machine);
            map.Actors.Finish(instruction);
        }
    }

    public IEnumerable<(string Name, List<Instruction> Body)> Routines()
    {
        var assigned = new HashSet<Instruction>();
        var names = new HashSet<string>();
        foreach (var root in entries.Keys.Concat(Visited.Keys.OrderBy(i => i.ProgramOffset)))
        {
            if (!Visited.ContainsKey(root) || !assigned.Add(root))
            {
                continue;
            }
            var body = new List<Instruction>();
            var pending = new Stack<Instruction>();
            pending.Push(root);
            while (pending.TryPop(out var instruction))
            {
                body.Add(instruction);
                if (!links.TryGetValue(instruction, out var targets))
                {
                    continue;
                }
                foreach (var target in targets)
                {
                    if (!entries.ContainsKey(target) && Visited.ContainsKey(target) && assigned.Add(target))
                    {
                        pending.Push(target);
                    }
                }
            }
            var name = entries.GetValueOrDefault(root, "Block");
            if (name is "Block" or "Routine")
            {
                name += $"_{root.ProgramOffset:X5}_{Visited[root].Min():X4}";
            }
            if (!names.Add(name))
            {
                name += $"_{root.ProgramOffset:X5}_{root.OperandOffset:X5}_{root.HighOffset:X5}";
            }
            yield return (name, body);
        }
    }
}
