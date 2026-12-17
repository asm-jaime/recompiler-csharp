using System;

public sealed class CartridgeProfile
{
    public string Board(byte[] image)
    {
        if (image.Length < 16 || image[0] != 'N' || image[1] != 'E' || image[2] != 'S' || image[3] != 0x1A)
        {
            throw new FormatException("Expected an iNES header.");
        }
        var mapper = (image[6] >> 4) | (image[7] & 0xF0);
        if ((image[7] & 12) == 8)
        {
            mapper |= (image[8] & 15) << 8;
        }
        switch (mapper)
        {
            case 0: return "NROM";
            case 1:
                if ((image[7] & 12) != 8 && image[4] == 32 && image[5] == 0)
                {
                    return "SuROM";
                }
                return "SxROM";
            case 2: return "UxROM";
            case 3: return "CNROM";
            case 4: return "TxROM";
            case 7: return "AxROM";
            case 71 when image[4] == 16 && image[5] == 0: return "Camerica_Mapper071";
            default: throw new NotSupportedException($"Unsupported comparison mapper {mapper}.");
        }
    }

    public (byte First, byte Second) Buttons(string input)
    {
        var pads = input.Split(',');
        if (pads.Length > 2)
        {
            throw new FormatException("Expected one or two gamepad bytes.");
        }
        byte second = 0;
        if (pads.Length == 2)
        {
            second = Convert.ToByte(pads[1], 16);
        }
        return (Convert.ToByte(pads[0], 16), second);
    }
}
