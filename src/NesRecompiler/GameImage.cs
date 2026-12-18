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
        if (mapper is 46 or 49 or 51 or 61 or 141 or 178 or 234 or 235 or 241)
        {
            end = 32768;
        }
        if (mapper is 221 or 289)
        {
            end = 16384;
        }
        if (mapper == 285 && end > 131072)
        {
            end = 131072;
        }
        if (mapper == 281 && end > 262144)
        {
            end = 262144;
        }
        if (mapper == 256 && end > 524288)
        {
            end = 524288;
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

    public void ConfigureInput(byte[] image, ReadOnlySpan<byte> program)
    {
        if (ScansKeyboard(program))
        {
            image[7] |= 8;
            image[10] = 7;
            if (image[5] == 0)
            {
                image[11] = 7;
            }
            image[15] = 0x26;
        }
    }

    private bool ScansKeyboard(ReadOnlySpan<byte> program)
    {
        ReadOnlySpan<byte> lower = [0xA9, 4, 0x8D, 0x16, 0x40];
        ReadOnlySpan<byte> read = [0xAD, 0x17, 0x40, 0x4A, 0x29, 15];
        ReadOnlySpan<byte> upper = [0xA9, 6, 0x8D, 0x16, 0x40];
        ReadOnlySpan<byte> combine = [0xAD, 0x17, 0x40, 0x2A, 0x2A, 0x2A, 0x29, 0xF0];
        for (var offset = 0; offset + 29 <= program.Length; offset++)
        {
            if (program[offset..] is not [0xA9, 5, 0x8D, 0x16, 0x40, ..])
            {
                continue;
            }
            var scan = program.Slice(offset + 5, Math.Min(program.Length - offset - 5, 64));
            var low = scan.IndexOf(lower);
            var lowRead = scan.IndexOf(read);
            var high = scan.IndexOf(upper);
            var highRead = scan.IndexOf(combine);
            if (low >= 0 && lowRead > low && high > lowRead && highRead > high)
            {
                return true;
            }
        }
        return false;
    }
}
