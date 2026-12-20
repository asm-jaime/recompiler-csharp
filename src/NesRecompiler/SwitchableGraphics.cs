using System.Buffers.Binary;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class SwitchableGraphics(NromCartridge cartridge, int availableGraphics = int.MaxValue)
{
    public byte[] Extract(CartridgeMapper mapper, ReadOnlySpan<byte> code)
    {
        var writes = new List<(ushort Address, byte Value)>();
        for (var offset = 0; offset + 3 <= code.Length; offset++)
        {
            if (code.Slice(offset, 3) is not [0x8D, _, >= 0x80])
            {
                continue;
            }
            byte value = 0;
            if (cartridge.MapperNumber == 228)
            {
                if (offset < 2 || code[offset - 2] != 0xA9)
                {
                    continue;
                }
                value = code[offset - 1];
            }
            writes.Add((BinaryPrimitives.ReadUInt16LittleEndian(code[(offset + 1)..]), value));
        }
        return SelectBanks(mapper, writes);
    }

    public byte[] FromProgram(CartridgeMapper mapper, NromCartridge game, ushort selection)
    {
        var writes = ProgramStores(game, includeAllCalls: true)
            .Where(address => (address & 0xFFC0) == (selection & 0xFFC0));
        return SelectBanks(mapper, writes.Select(address => (address, (byte)0)));
    }

    public IReadOnlySet<ushort> ProgramStores(NromCartridge game, bool includeAllCalls = false)
    {
        var decoder = new InstructionDecoder(game);
        var pending = new Stack<ushort>([game.NmiVector, game.IrqVector, game.ResetVector]);
        if (includeAllCalls)
        {
            var program = game.ProgramRom.Span;
            for (var offset = 0; offset + 3 <= program.Length; offset++)
            {
                if (program[offset..] is [0x20, _, >= 0x80, ..])
                {
                    pending.Push(BinaryPrimitives.ReadUInt16LittleEndian(program[(offset + 1)..]));
                }
            }
        }
        var visited = new HashSet<ushort>();
        var writes = new HashSet<ushort>();
        while (pending.TryPop(out var address))
        {
            if (address < 0x8000 || !visited.Add(address) ||
                decoder.DecodeCopy(address, game.ProgramOffset(address), game.ProgramRom) is not { } instruction)
            {
                continue;
            }
            if (instruction.Opcode is 0x8C or 0x8D or 0x8E)
            {
                writes.Add(instruction.Operand);
            }
            if (instruction.Operation is Operation.JumpAbsolute or Operation.JumpToSubroutine)
            {
                pending.Push(instruction.Operand);
            }
            if (instruction.Mode == AddressMode.Relative)
            {
                pending.Push((ushort)(instruction.NextAddress + (sbyte)instruction.Operand));
            }
            if (instruction.Operation is not (Operation.Break or Operation.JumpAbsolute or Operation.JumpIndirect or
                Operation.ReturnFromSubroutine or Operation.ReturnFromInterrupt))
            {
                pending.Push(instruction.NextAddress);
            }
        }
        return writes;
    }

    private byte[] SelectBanks(CartridgeMapper mapper, IEnumerable<(ushort Address, byte Value)> writes)
    {
        var lower = mapper.ProgramOffset(0x8000);
        var upper = mapper.ProgramOffset(0xC000);
        var banks = new HashSet<int> { mapper.CharacterOffset(0) / 8192 };
        foreach (var (address, value) in writes)
        {
            mapper.Write(address, value, 0);
            if (mapper.ProgramOffset(0x8000) == lower && mapper.ProgramOffset(0xC000) == upper)
            {
                banks.Add(mapper.CharacterOffset(0) / 8192);
            }
        }
        var count = 1;
        while (banks.Select(bank => bank % count).Distinct().Count() < banks.Count)
        {
            count *= 2;
        }
        var graphics = new byte[count * 8192];
        foreach (var bank in banks)
        {
            if ((bank + 1) * 8192 > availableGraphics)
            {
                return [];
            }
            cartridge.CharacterRom.Span.Slice(bank * 8192, 8192).CopyTo(graphics.AsSpan(bank % count * 8192));
        }
        return graphics;
    }
}
