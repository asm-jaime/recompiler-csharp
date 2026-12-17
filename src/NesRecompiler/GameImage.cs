using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class GameImage
{
    public byte[] Create(int mapper, bool vertical, ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters,
        int? entry = null, int submapper = 0)
    {
        if (mapper is < 0 or > 4095 || submapper is < 0 or > 15 || program.IsEmpty || program.Length % 16384 != 0 ||
            program.Length / 16384 > 255 || characters.Length % 8192 != 0 || characters.Length / 8192 > 255)
        {
            throw new InvalidDataException("Invalid cartridge sections for extracted game.");
        }
        var data = new byte[16 + program.Length + characters.Length];
        "NES\x1A"u8.CopyTo(data);
        data[4] = (byte)(program.Length / 16384);
        data[5] = (byte)(characters.Length / 8192);
        data[6] = (byte)(mapper << 4);
        data[7] = (byte)(mapper & 0xF0);
        if (mapper > 255 || submapper != 0)
        {
            data[7] |= 8;
            data[8] = (byte)((submapper << 4) | (mapper >> 8));
            if (characters.IsEmpty)
            {
                data[11] = 7;
            }
        }
        if (vertical)
        {
            data[6] |= 1;
        }
        program.CopyTo(data.AsSpan(16));
        characters.CopyTo(data.AsSpan(16 + program.Length));
        var end = program.Length;
        if (mapper is 141 or 178 or 234 or 235 or 241)
        {
            end = 32768;
        }
        if (mapper == 221)
        {
            end = 16384;
        }
        var reset = data.AsSpan(16 + end - 4, 2);
        var target = entry ?? BinaryPrimitives.ReadUInt16LittleEndian(reset);
        if (target is < 0x8000 or >= 0xFFFA)
        {
            throw new InvalidDataException("No safe reset entry in the selected program.");
        }
        BinaryPrimitives.WriteUInt16LittleEndian(reset, (ushort)target);
        return data;
    }
}
