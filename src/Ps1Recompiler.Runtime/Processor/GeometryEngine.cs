using System.Numerics;

namespace Ps1Recompiler.Runtime.Processor;

public sealed class GeometryEngine
{
    private const uint ErrorBits = 0x7F87E000;
    private readonly short[] vectors = new short[9];
    private readonly short[] rotation = new short[9];
    private readonly short[] light = new short[9];
    private readonly short[] lightColor = new short[9];
    private readonly int[] translation = new int[3];
    private readonly int[] background = new int[3];
    private readonly int[] farColor = new int[3];
    private readonly int[] noTranslation = new int[3];
    private readonly short[] special = new short[9];
    private readonly short[] registers = new short[4];
    private readonly int[] accumulators = new int[4];
    private readonly short[] screenX = new short[3];
    private readonly short[] screenY = new short[3];
    private readonly ushort[] depths = new ushort[4];
    private readonly uint[] colors = new uint[3];
    private readonly byte[] reciprocals = new byte[0x101];
    private uint color;
    private uint reserved;
    private uint leadingSource;
    private ushort averageDepth;
    private int offsetX;
    private int offsetY;
    private ushort projection;
    private short depthScale;
    private int depthOffset;
    private short averageThree;
    private short averageFour;
    private uint flags;
    private int fraction;
    private int minimum;

    public GeometryEngine()
    {
        for (var index = 0; index < reciprocals.Length; index++)
        {
            reciprocals[index] = (byte)Math.Clamp((0x40000 / (index + 0x100) + 1) / 2 - 0x101, 0, 0xFF);
        }
    }

    public uint ReadData(int index)
    {
        return index switch
        {
            0 or 2 or 4 => Pack(vectors[index / 2 * 3], vectors[index / 2 * 3 + 1]),
            1 or 3 or 5 => (uint)vectors[index / 2 * 3 + 2],
            6 => color,
            7 => averageDepth,
            >= 8 and <= 11 => (uint)registers[index - 8],
            >= 12 and <= 14 => Pack(screenX[index - 12], screenY[index - 12]),
            15 => Pack(screenX[2], screenY[2]),
            >= 16 and <= 19 => depths[index - 16],
            >= 20 and <= 22 => colors[index - 20],
            23 => reserved,
            >= 24 and <= 27 => (uint)accumulators[index - 24],
            28 or 29 => (uint)(Channel(1) | Channel(2) << 5 | Channel(3) << 10),
            30 => leadingSource,
            31 => (uint)LeadingBits(),
            >= 32 and <= 36 => ReadMatrix(rotation, index - 32),
            >= 37 and <= 39 => (uint)translation[index - 37],
            >= 40 and <= 44 => ReadMatrix(light, index - 40),
            >= 45 and <= 47 => (uint)background[index - 45],
            >= 48 and <= 52 => ReadMatrix(lightColor, index - 48),
            >= 53 and <= 55 => (uint)farColor[index - 53],
            56 => (uint)offsetX,
            57 => (uint)offsetY,
            58 => (uint)(short)projection,
            59 => (uint)depthScale,
            60 => (uint)depthOffset,
            61 => (uint)averageThree,
            62 => (uint)averageFour,
            _ => flags
        };
    }

    public void WriteData(int index, uint value)
    {
        switch (index)
        {
            case 0 or 2 or 4:
                vectors[index / 2 * 3] = (short)value;
                vectors[index / 2 * 3 + 1] = (short)(value >> 16);
                break;
            case 1 or 3 or 5:
                vectors[index / 2 * 3 + 2] = (short)value;
                break;
            case 6:
                color = value;
                break;
            case 7:
                averageDepth = (ushort)value;
                break;
            case >= 8 and <= 11:
                registers[index - 8] = (short)value;
                break;
            case >= 12 and <= 14:
                screenX[index - 12] = (short)value;
                screenY[index - 12] = (short)(value >> 16);
                break;
            case 15:
                PushScreen((short)value, (short)(value >> 16));
                break;
            case >= 16 and <= 19:
                depths[index - 16] = (ushort)value;
                break;
            case >= 20 and <= 22:
                colors[index - 20] = value;
                break;
            case 23:
                reserved = value;
                break;
            case >= 24 and <= 27:
                accumulators[index - 24] = (int)value;
                break;
            case 28:
                registers[1] = (short)((value & 31) << 7);
                registers[2] = (short)((value >> 5 & 31) << 7);
                registers[3] = (short)((value >> 10 & 31) << 7);
                break;
            case 30:
                leadingSource = value;
                break;
            case >= 32 and <= 36:
                WriteMatrix(rotation, index - 32, value);
                break;
            case >= 37 and <= 39:
                translation[index - 37] = (int)value;
                break;
            case >= 40 and <= 44:
                WriteMatrix(light, index - 40, value);
                break;
            case >= 45 and <= 47:
                background[index - 45] = (int)value;
                break;
            case >= 48 and <= 52:
                WriteMatrix(lightColor, index - 48, value);
                break;
            case >= 53 and <= 55:
                farColor[index - 53] = (int)value;
                break;
            case 56:
                offsetX = (int)value;
                break;
            case 57:
                offsetY = (int)value;
                break;
            case 58:
                projection = (ushort)value;
                break;
            case 59:
                depthScale = (short)value;
                break;
            case 60:
                depthOffset = (int)value;
                break;
            case 61:
                averageThree = (short)value;
                break;
            case 62:
                averageFour = (short)value;
                break;
            case 63:
                flags = value & 0x7FFFF000;
                Summarize();
                break;
        }
    }

    public void Execute(uint command)
    {
        flags = 0;
        fraction = (int)(command >> 19 & 1) * 12;
        minimum = -0x8000;
        if ((command & 0x400) != 0)
        {
            minimum = 0;
        }

        switch (command & 63)
        {
            case 0x01:
                Project(0, true);
                break;
            case 0x06:
                Accumulate((long)screenX[0] * screenY[1] + (long)screenX[1] * screenY[2] + (long)screenX[2] * screenY[0]
                    - (long)screenX[0] * screenY[2] - (long)screenX[1] * screenY[0] - (long)screenX[2] * screenY[1]);
                break;
            case 0x0C:
                OuterProduct();
                break;
            case 0x10:
                Interpolate((long)(color & 0xFF) << 16, (long)(color >> 8 & 0xFF) << 16, (long)(color >> 16 & 0xFF) << 16);
                PushColor();
                break;
            case 0x11:
                Interpolate((long)registers[1] << 12, (long)registers[2] << 12, (long)registers[3] << 12);
                PushColor();
                break;
            case 0x12:
                MultiplyVector(command);
                break;
            case 0x13:
                Light(0);
                Shade(true);
                break;
            case 0x14:
                Illuminate();
                Shade(true);
                break;
            case 0x16:
                for (var index = 0; index < 3; index++)
                {
                    Light(index);
                    Shade(true);
                }

                break;
            case 0x1B:
                Light(0);
                Shade(false);
                break;
            case 0x1C:
                Illuminate();
                Shade(false);
                break;
            case 0x1E:
                Light(0);
                PushColor();
                break;
            case 0x20:
                for (var index = 0; index < 3; index++)
                {
                    Light(index);
                    PushColor();
                }

                break;
            case 0x28:
                SetAll((long)registers[1] * registers[1], (long)registers[2] * registers[2], (long)registers[3] * registers[3], minimum);
                break;
            case 0x29:
                Interpolate(ColorProduct(0), ColorProduct(1), ColorProduct(2));
                PushColor();
                break;
            case 0x2A:
                for (var index = 0; index < 3; index++)
                {
                    var first = colors[0];
                    Interpolate((long)(first & 0xFF) << 16, (long)(first >> 8 & 0xFF) << 16, (long)(first >> 16 & 0xFF) << 16);
                    PushColor();
                }

                break;
            case 0x2D:
                Accumulate((long)averageThree * (depths[1] + depths[2] + depths[3]));
                averageDepth = Depth(lastSum >> 12);
                break;
            case 0x2E:
                Accumulate((long)averageFour * (depths[0] + depths[1] + depths[2] + depths[3]));
                averageDepth = Depth(lastSum >> 12);
                break;
            case 0x30:
                Project(0, false);
                Project(1, false);
                Project(2, true);
                break;
            case 0x3D:
                SetAll((long)registers[0] * registers[1], (long)registers[0] * registers[2], (long)registers[0] * registers[3], minimum);
                PushColor();
                break;
            case 0x3E:
                SetAll(((long)accumulators[1] << fraction) + registers[0] * registers[1],
                    ((long)accumulators[2] << fraction) + registers[0] * registers[2],
                    ((long)accumulators[3] << fraction) + registers[0] * registers[3], minimum);
                PushColor();
                break;
            case 0x3F:
                for (var index = 0; index < 3; index++)
                {
                    Light(index);
                    Shade(false);
                }

                break;
        }

        Summarize();
    }

    private long lastSum;

    private uint Pack(short low, short high)
    {
        return (ushort)low | (uint)(ushort)high << 16;
    }

    private int Channel(int index)
    {
        return Math.Clamp(registers[index] >> 7, 0, 31);
    }

    private int LeadingBits()
    {
        var value = leadingSource;
        if ((int)value < 0)
        {
            value = ~value;
        }

        return BitOperations.LeadingZeroCount(value);
    }

    private uint ReadMatrix(short[] matrix, int index)
    {
        if (index == 4)
        {
            return (uint)matrix[8];
        }

        return Pack(matrix[index * 2], matrix[index * 2 + 1]);
    }

    private void WriteMatrix(short[] matrix, int index, uint value)
    {
        matrix[index * 2] = (short)value;
        if (index < 4)
        {
            matrix[index * 2 + 1] = (short)(value >> 16);
        }
    }

    private void Summarize()
    {
        if ((flags & ErrorBits) != 0)
        {
            flags |= 0x80000000;
        }
    }

    private long Extend(int index, long value)
    {
        if (value > 0x7FFFFFFFFFF)
        {
            flags |= 1u << 31 - index;
        }
        else if (value < -0x80000000000)
        {
            flags |= 1u << 28 - index;
        }

        return value << 20 >> 20;
    }

    private void Accumulate(long value)
    {
        if (value > int.MaxValue)
        {
            flags |= 1 << 16;
        }
        else if (value < int.MinValue)
        {
            flags |= 1 << 15;
        }

        lastSum = value;
        accumulators[0] = (int)value;
    }

    private short Saturate(int index, int value, int lowest)
    {
        if (value > 0x7FFF)
        {
            flags |= 1u << 25 - index;
            return 0x7FFF;
        }

        if (value < lowest)
        {
            flags |= 1u << 25 - index;
            return (short)lowest;
        }

        return (short)value;
    }

    private ushort Depth(long value)
    {
        if (value is < 0 or > 0xFFFF)
        {
            flags |= 1 << 18;
        }

        return (ushort)Math.Clamp(value, 0, 0xFFFF);
    }

    private void SetAll(long first, long second, long third, int lowest)
    {
        accumulators[1] = (int)(Extend(1, first) >> fraction);
        accumulators[2] = (int)(Extend(2, second) >> fraction);
        accumulators[3] = (int)(Extend(3, third) >> fraction);
        registers[1] = Saturate(1, accumulators[1], lowest);
        registers[2] = Saturate(2, accumulators[2], lowest);
        registers[3] = Saturate(3, accumulators[3], lowest);
    }

    private long Row(short[] matrix, int row, int offset, int x, int y, int z)
    {
        var index = row * 3;
        var sum = Extend(row + 1, ((long)offset << 12) + matrix[index] * x);
        sum = Extend(row + 1, sum + matrix[index + 1] * y);
        return Extend(row + 1, sum + matrix[index + 2] * z);
    }

    private void Transform(short[] matrix, int[] offset, int x, int y, int z, int lowest)
    {
        SetAll(Row(matrix, 0, offset[0], x, y, z), Row(matrix, 1, offset[1], x, y, z), Row(matrix, 2, offset[2], x, y, z), lowest);
    }

    private void Project(int vector, bool last)
    {
        var x = vectors[vector * 3];
        var y = vectors[vector * 3 + 1];
        var z = vectors[vector * 3 + 2];
        var first = Row(rotation, 0, translation[0], x, y, z);
        var second = Row(rotation, 1, translation[1], x, y, z);
        var third = Row(rotation, 2, translation[2], x, y, z);
        accumulators[1] = (int)(first >> fraction);
        accumulators[2] = (int)(second >> fraction);
        accumulators[3] = (int)(third >> fraction);
        registers[1] = Saturate(1, accumulators[1], minimum);
        registers[2] = Saturate(2, accumulators[2], minimum);
        var depth = (int)(third >> 12);
        Saturate(3, depth, -0x8000);
        registers[3] = (short)Math.Clamp(accumulators[3], minimum, 0x7FFF);
        depths[0] = depths[1];
        depths[1] = depths[2];
        depths[2] = depths[3];
        depths[3] = Depth(depth);
        var ratio = Divide(projection, depths[3]);
        Accumulate((long)registers[1] * ratio + offsetX);
        var screen = Screen(lastSum >> 16, 14);
        Accumulate((long)registers[2] * ratio + offsetY);
        PushScreen(screen, Screen(lastSum >> 16, 13));
        if (!last)
        {
            return;
        }

        Accumulate((long)depthScale * ratio + depthOffset);
        var blend = lastSum >> 12;
        if (blend is < 0 or > 0x1000)
        {
            flags |= 1 << 12;
        }

        registers[0] = (short)Math.Clamp(blend, 0, 0x1000);
    }

    private short Screen(long value, int flag)
    {
        if (value is < -0x400 or > 0x3FF)
        {
            flags |= 1u << flag;
        }

        return (short)Math.Clamp(value, -0x400, 0x3FF);
    }

    private long Divide(ushort numerator, ushort denominator)
    {
        if (numerator >= denominator * 2)
        {
            flags |= 1 << 17;
            return 0x1FFFF;
        }

        var shift = BitOperations.LeadingZeroCount((uint)denominator) - 16;
        var scaled = (long)numerator << shift;
        var divisor = (long)denominator << shift;
        var factor = reciprocals[divisor - 0x7FC0 >> 7] + 0x101L;
        divisor = 0x2000080 - divisor * factor >> 8;
        divisor = 0x80 + divisor * factor >> 8;
        return Math.Min(0x1FFFF, scaled * divisor + 0x8000 >> 16);
    }

    private void PushScreen(short x, short y)
    {
        screenX[0] = screenX[1];
        screenX[1] = screenX[2];
        screenX[2] = x;
        screenY[0] = screenY[1];
        screenY[1] = screenY[2];
        screenY[2] = y;
    }

    private void PushColor()
    {
        colors[0] = colors[1];
        colors[1] = colors[2];
        colors[2] = ColorChannel(1) | ColorChannel(2) << 8 | ColorChannel(3) << 16 | color & 0xFF000000;
    }

    private uint ColorChannel(int index)
    {
        var value = accumulators[index] >> 4;
        if (value is < 0 or > 0xFF)
        {
            flags |= 1u << 22 - index;
        }

        return (uint)Math.Clamp(value, 0, 0xFF);
    }

    private void OuterProduct()
    {
        var first = (long)rotation[4] * registers[3] - (long)rotation[8] * registers[2];
        var second = (long)rotation[8] * registers[1] - (long)rotation[0] * registers[3];
        var third = (long)rotation[0] * registers[2] - (long)rotation[4] * registers[1];
        SetAll(first, second, third, minimum);
    }

    private void Interpolate(long first, long second, long third)
    {
        var lowest = minimum;
        SetAll(((long)farColor[0] << 12) - first, ((long)farColor[1] << 12) - second, ((long)farColor[2] << 12) - third, -0x8000);
        SetAll((long)registers[1] * registers[0] + first, (long)registers[2] * registers[0] + second, (long)registers[3] * registers[0] + third, lowest);
    }

    private long ColorProduct(int channel)
    {
        return (long)(color >> channel * 8 & 0xFF) * registers[channel + 1] << 4;
    }

    private void Light(int vector)
    {
        Transform(light, noTranslation, vectors[vector * 3], vectors[vector * 3 + 1], vectors[vector * 3 + 2], minimum);
        Illuminate();
    }

    private void Illuminate()
    {
        Transform(lightColor, background, registers[1], registers[2], registers[3], minimum);
    }

    private void Shade(bool blendDepth)
    {
        var first = ColorProduct(0);
        var second = ColorProduct(1);
        var third = ColorProduct(2);
        if (blendDepth)
        {
            Interpolate(first, second, third);
        }
        else
        {
            SetAll(first, second, third, minimum);
        }

        PushColor();
    }

    private void MultiplyVector(uint command)
    {
        var matrix = (command >> 17 & 3) switch
        {
            0 => rotation,
            1 => light,
            2 => lightColor,
            _ => SpecialMatrix()
        };
        int x = registers[1];
        int y = registers[2];
        int z = registers[3];
        var vector = (int)(command >> 15 & 3);
        if (vector < 3)
        {
            x = vectors[vector * 3];
            y = vectors[vector * 3 + 1];
            z = vectors[vector * 3 + 2];
        }

        switch (command >> 13 & 3)
        {
            case 0:
                Transform(matrix, translation, x, y, z, minimum);
                break;
            case 1:
                Transform(matrix, background, x, y, z, minimum);
                break;
            case 2:
                FarTransform(matrix, x, y, z);
                break;
            default:
                Transform(matrix, noTranslation, x, y, z, minimum);
                break;
        }
    }

    private short[] SpecialMatrix()
    {
        var red = (short)((color & 0xFF) << 4);
        special[0] = (short)-red;
        special[1] = red;
        special[2] = registers[0];
        special.AsSpan(3, 3).Fill(rotation[2]);
        special.AsSpan(6, 3).Fill(rotation[4]);
        return special;
    }

    private void FarTransform(short[] matrix, int x, int y, int z)
    {
        Span<long> sums = stackalloc long[3];
        for (var row = 0; row < 3; row++)
        {
            var ignored = Extend(row + 1, ((long)farColor[row] << 12) + matrix[row * 3] * x);
            Saturate(row + 1, (int)(ignored >> fraction), -0x8000);
            sums[row] = Extend(row + 1, Extend(row + 1, (long)matrix[row * 3 + 1] * y) + matrix[row * 3 + 2] * z);
        }

        SetAll(sums[0], sums[1], sums[2], minimum);
    }
}
