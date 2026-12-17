using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class CompressedPatterns(NromCartridge cartridge, CartridgeMapper mapper)
{
    private int position;
    private byte bank;
    private int remaining;

    public byte[] Decode(byte graphicsBank, ushort address)
    {
        if (address < 0x8000 || (graphicsBank & 0x20) != 0)
        {
            throw new InvalidDataException("Invalid compressed pattern source.");
        }
        position = address;
        bank = graphicsBank;
        remaining = 32768;
        mapper.Write(0x8000, bank, 0);
        var characters = new byte[8192];
        var destination = Destination();
        var copied = false;
        while (remaining > 0)
        {
            var token = Next();
            if (token == 0xFF)
            {
                if (!copied)
                {
                    throw new InvalidDataException("Empty compressed graphics.");
                }
                return characters;
            }
            if (token == 0x7F)
            {
                destination = Destination();
                continue;
            }
            var count = token & 0x7F;
            if (count == 0)
            {
                count = 256;
            }
            var literal = (token & 0x80) != 0;
            byte value = 0;
            if (!literal)
            {
                value = Next();
            }
            for (var index = 0; index < count; index++)
            {
                if (literal)
                {
                    value = Next();
                }
                if (destination < characters.Length)
                {
                    characters[destination] = value;
                    copied = true;
                }
                destination++;
            }
            if (destination > 0x4000)
            {
                throw new InvalidDataException("Unterminated graphics transfer.");
            }
        }
        throw new InvalidDataException("Unterminated compressed graphics.");
    }

    private int Destination()
    {
        var address = Next() | (Next() << 8);
        if (address >= 8192)
        {
            throw new InvalidDataException("Destination outside pattern memory.");
        }
        return address;
    }

    private byte Next()
    {
        if (remaining-- <= 0)
        {
            throw new InvalidDataException("Truncated compressed graphics.");
        }
        if (position > 0xFFFF)
        {
            if ((bank & 31) < 2)
            {
                throw new InvalidDataException("Compressed graphics cross the chip boundary.");
            }
            bank -= 2;
            mapper.Write(0x8000, bank, 0);
            position = 0x8000;
        }
        return cartridge.ProgramRom.Span[mapper.ProgramOffset((ushort)position++)];
    }
}
