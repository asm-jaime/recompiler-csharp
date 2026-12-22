using System.Linq.Expressions;
using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class OnDemandCompiler(GenesisBus bus, RecompiledMachine machine, IRecompiledProgram program) : IInstructionMemory
{
    private const uint RamStart = 0xE00000;
    private const uint AddressMask = 0xFFFFFF;
    private const int MaximumVersions = 8;
    private const int MaximumBlockLength = 32;
    private readonly InstructionDecoder decoder = new();
    private readonly InstructionExpressions expressions = new(machine, program);
    private readonly Dictionary<uint, List<Block>> blocks = [];
    private readonly Dictionary<uint, uint> nextAddresses = [];

    private bool IsWritable(uint address)
    {
        return address >= RamStart || bus.IsExpansionRam(address);
    }

    internal void MappingChanged()
    {
        blocks.Clear();
        nextAddresses.Clear();
    }

    internal ushort Prefetch()
    {
        var address = machine.ProgramCounter & AddressMask;
        if (!nextAddresses.TryGetValue(address, out var next))
        {
            next = decoder.Decode(this, address).Next;
            if (!IsWritable(address))
            {
                nextAddresses[address] = next;
            }
        }

        if (!IsWritable(next) && bus.Banks.Translate(next) + 1 >= bus.Cartridge.Length)
        {
            return 0;
        }
        return ReadWord(next);
    }

    public void Call(uint target)
    {
        var address = machine.InstructionAddress(target) & AddressMask;
        var next = FindBlock(address).Execute();
        if (next != InstructionExpressions.Returned)
        {
            machine.JumpTo(next);
        }
    }

    private Block FindBlock(uint address)
    {
        if (!blocks.TryGetValue(address, out var versions))
        {
            versions = [];
            blocks.Add(address, versions);
        }

        foreach (var version in versions)
        {
            if (Matches(version.Words))
            {
                return version;
            }
        }

        var block = Compile(address);
        machine.Profile?.Compiled(address);
        if (versions.Count == MaximumVersions)
        {
            versions.RemoveAt(0);
        }

        versions.Add(block);
        return block;
    }

    public ushort ReadWord(uint address)
    {
        address &= AddressMask;
        if (!IsWritable(address) && bus.Banks.Translate(address) + 1 >= bus.Cartridge.Length
            && !(bus.Cartridge.Length == 0x200000 && address < 0x400000))
        {
            throw new NotSupportedException($"Cannot compile 68000 instructions outside ROM or work RAM at {address:X6}");
        }

        return bus.ReadWord(address, M68000AccessKind.Read, true);
    }

    private bool Matches(InstructionWord[] words)
    {
        foreach (var word in words)
        {
            if (ReadWord(word.Address) != word.Value)
            {
                return false;
            }
        }

        return true;
    }

    private Block Compile(uint address)
    {
        var body = new List<Expression>();
        var words = new List<InstructionWord>();
        for (var index = 0; index < MaximumBlockLength; index++)
        {
            var instruction = decoder.Decode(this, address);
            var sourceBytes = 0u;
            if (IsWritable(address))
            {
                sourceBytes = instruction switch
                {
                    { Operation: Operation.Move, Source.Mode: AddressingMode.AbsoluteShort } => 2u,
                    { Operation: Operation.Move, Source.Mode: AddressingMode.AbsoluteLong } => 4u,
                    _ => 0u
                };
                words.Add(new InstructionWord(address, ReadWord(address)));
                for (var offset = address + 2 + sourceBytes; offset < instruction.Next; offset += 2)
                {
                    words.Add(new InstructionWord(offset, ReadWord(offset)));
                }
            }

            body.Add(expressions.Begin(address));
            var operation = expressions.Emit(instruction, sourceBytes > 0);
            body.Add(operation);
            if (operation.Type == typeof(uint))
            {
                break;
            }

            address = instruction.Next;
            if (words.Count > 0 || index + 1 == MaximumBlockLength)
            {
                body.Add(Expression.Constant(address));
                break;
            }
        }

        var execute = Expression.Lambda<Func<uint>>(Expression.Block(body)).Compile();
        return new Block(execute, words.ToArray());
    }

    private readonly record struct InstructionWord(uint Address, ushort Value);

    private sealed record Block(Func<uint> Execute, InstructionWord[] Words);
}
