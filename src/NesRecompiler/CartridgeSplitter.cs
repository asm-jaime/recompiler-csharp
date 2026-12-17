using NesRecompiler.Runtime;

namespace NesRecompiler;

public sealed class CartridgeSplitter
{
    public byte[][] Split(ReadOnlySpan<byte> image, CartridgeLayout? layout = null)
    {
        if (layout is null)
        {
            if (image.Length < 16 || !image.StartsWith("NES\x1A"u8))
            {
                return [];
            }
            var mapper = (image[6] >> 4) | (image[7] & 0xF0);
            if ((image[7] & 12) == 8)
            {
                mapper |= (image[8] & 15) << 8;
            }
            if (mapper is not (71 or 104) || mapper == 71 && image[4] <= 16)
            {
                return [];
            }
            if ((image[7] & 15) is not (0 or 8) || (image[7] & 8) != 0 && (image[8] | image[9]) != 0)
            {
                throw new InvalidDataException("Unsupported Camerica collection header.");
            }
            layout = new CartridgeLayout(16, image[4] * 16384, image[5] * 8192, mapper, 0, 0, 8192, image[6],
                image.Length - 16 - image[4] * 16384 - image[5] * 8192);
        }
        if (layout.Mapper == 104 || layout.Mapper == 71 && layout.ProgramSize > 262144)
        {
            if (layout.HeaderSize is not (0 or 16) || layout.FooterSize < 0 ||
                (long)layout.HeaderSize + layout.ProgramSize + layout.FooterSize != image.Length ||
                layout.CharacterSize != 0 || layout.Submapper != 0 || (layout.Flags & 14) != 0)
            {
                throw new InvalidDataException("Invalid Camerica collection layout.");
            }
            return new CamericaSplit().Discover(image.Slice(layout.HeaderSize, layout.ProgramSize), layout.Flags);
        }
        return [];
    }
}
