using System.Linq.Expressions;
using GenesisRecompiler.Decoding;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class OnDemandCompiler(GenesisBus bus, RecompiledMachine machine, IRecompiledProgram program) : IInstructionMemory
{
    private const uint RamStart = 0xE00000;
    private const uint AddressMask = 0xFFFFFF;
    private const int MaximumBlockLength = 32;
    private readonly InstructionDecoder decoder = new();
    private readonly InstructionExpressions expressions = new(machine, program);
    private readonly Dictionary<uint, Block> blocks = [];

    public void Call(uint target)
    {
        var address = machine.InstructionAddress(target) & AddressMask;
        if (!blocks.TryGetValue(address, out var block) || !Matches(address, block.Words))
        {
            block = Compile(address);
            blocks[address] = block;
        }

        var next = block.Execute();
        if (next != InstructionExpressions.Returned)
        {
            machine.JumpTo(next);
        }
    }

    public ushort ReadWord(uint address)
    {
        address &= AddressMask;
        if (address < RamStart && address + 1 >= bus.Cartridge.Length
            && !(bus.Cartridge.Length == 0x200000 && address < 0x400000))
        {
            throw new NotSupportedException($"Cannot compile 68000 instructions outside ROM or work RAM at {address:X6}");
        }

        return bus.ReadWord(address, M68000AccessKind.Read, true);
    }

    private bool Matches(uint address, ushort[] words)
    {
        foreach (var word in words)
        {
            if (ReadWord(address) != word)
            {
                return false;
            }

            address += 2;
        }

        return true;
    }

    private Block Compile(uint address)
    {
        var body = new List<Expression>();
        var words = new List<ushort>();
        for (var index = 0; index < MaximumBlockLength; index++)
        {
            var instruction = decoder.Decode(this, address);
            if (address >= RamStart)
            {
                for (var offset = address; offset < instruction.Next; offset += 2)
                {
                    words.Add(ReadWord(offset));
                }
            }

            body.Add(expressions.Begin(address));
            var operation = expressions.Emit(instruction);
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

    private sealed record Block(Func<uint> Execute, ushort[] Words);
}
