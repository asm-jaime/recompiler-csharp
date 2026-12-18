using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class SwitchableGraphics(NromCartridge cartridge, int availableGraphics = int.MaxValue)
{
    public byte[] Extract(CartridgeMapper mapper, ReadOnlySpan<byte> code)
    {
        var lower = mapper.ProgramOffset(0x8000);
        var upper = mapper.ProgramOffset(0xC000);
        var banks = new HashSet<int> { mapper.CharacterOffset(0) / 8192 };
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
            mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(code[(offset + 1)..]), value, 0);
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
