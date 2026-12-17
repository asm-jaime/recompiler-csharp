using System.Buffers.Binary;
using System.Numerics;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class Mmc3Game(NromCartridge cartridge)
{
    public byte[] Extract(CartridgeMapper mapper, int? entry, int vector = 0xFFFC)
    {
        var first = mapper.ProgramOffset(0x8000);
        var end = mapper.ProgramOffset(0xFFFF) + 1;
        var program = Group(cartridge.ProgramRom.Span, first, end);
        var characters = cartridge.CharacterRom.Span;
        if (!characters.IsEmpty)
        {
            var start = mapper.CharacterOffset(0);
            mapper.Write(0x8000, 2, 0);
            mapper.Write(0x8001, 0xFF, 1);
            var limit = (mapper.CharacterOffset(0x13FF) | 8191) + 1;
            if (limit > start && !BitOperations.IsPow2(limit - start))
            {
                characters = CharacterPages(mapper, characters, limit - start);
            }
            else
            {
                characters = Group(characters, start, limit);
            }
        }
        if (program.Length == 8192)
        {
            var mirrored = new byte[16384];
            program.CopyTo(mirrored);
            program.CopyTo(mirrored.AsSpan(8192));
            program = mirrored;
        }
        if (entry is null)
        {
            entry = BinaryPrimitives.ReadUInt16LittleEndian(program[(program.Length + vector - 65536)..]);
        }
        var board = (program.Length, characters.Length) switch
        {
            (<= 32768, <= 8192) => 0,
            (<= 32768, <= 32768) when cartridge.MapperNumber == 176 => 3,
            _ => 4
        };
        return new GameImage().Create(board, mapper.Vertical, program, characters, entry);
    }

    private byte[] CharacterPages(CartridgeMapper mapper, ReadOnlySpan<byte> data, int extent)
    {
        var size = BitOperations.RoundUpToPowerOf2((uint)extent);
        if (size is < 8192 or > 262144)
        {
            throw new InvalidDataException("Invalid outer CHR address mask.");
        }
        var result = new byte[size];
        for (var offset = 0; offset < size; offset += 1024)
        {
            mapper.Write(0x8001, (byte)(offset >> 10), 2 + offset);
            data.Slice(mapper.CharacterOffset(0x1000), 1024).CopyTo(result.AsSpan(offset));
        }
        return result;
    }

    private ReadOnlySpan<byte> Group(ReadOnlySpan<byte> data, int start, int end)
    {
        var size = end - start;
        if (size < 8192 || !BitOperations.IsPow2(size) || start % size != 0 || end > data.Length)
        {
            throw new InvalidDataException("Game banks do not form an aligned group.");
        }
        return data.Slice(start, size);
    }
}
