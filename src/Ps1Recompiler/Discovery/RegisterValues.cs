using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Discovery;

public sealed record DataAccess(uint Address, int Stride);

public sealed class RegisterValues
{
    private readonly Dictionary<int, uint> constants = [];
    private readonly Dictionary<int, int> scales = [];
    private readonly Dictionary<int, DataAccess> places = [];

    public uint? Constant(int register)
    {
        if (register == 0)
        {
            return 0;
        }

        if (constants.TryGetValue(register, out var value))
        {
            return value;
        }

        return null;
    }

    public DataAccess? Access(Instruction instruction)
    {
        if (instruction.Source != 0 && Constant(instruction.Source) is { } value)
        {
            return new DataAccess(value + instruction.SignedImmediate, 0);
        }

        if (places.GetValueOrDefault(instruction.Source) is { } place)
        {
            return place with { Address = place.Address + instruction.SignedImmediate };
        }

        return null;
    }

    public void Apply(Instruction instruction)
    {
        uint? constant = null;
        int? scale = null;
        DataAccess? place = null;
        switch (instruction)
        {
            case { Operation: 15 }:
                constant = instruction.Immediate << 16;
                break;
            case { Operation: 9 }:
                constant = Constant(instruction.Source) + instruction.SignedImmediate;
                if (places.GetValueOrDefault(instruction.Source) is { } moved)
                {
                    place = moved with { Address = moved.Address + instruction.SignedImmediate };
                }

                break;
            case { Operation: 13 }:
                constant = Constant(instruction.Source) | instruction.Immediate;
                break;
            case { Operation: 0, Function: 0, Shift: > 0 and < 12 }:
                scale = 1 << instruction.Shift;
                break;
            case { Operation: 0, Function: 33 }:
                place = Combine(instruction.Source, instruction.Target) ?? Combine(instruction.Target, instruction.Source);
                break;
        }

        for (var register = 1; register < 32; register++)
        {
            if (instruction.Writes(register))
            {
                Set(register, constant, scale, place);
            }
        }
    }

    private void Set(int register, uint? constant, int? scale, DataAccess? place)
    {
        constants.Remove(register);
        scales.Remove(register);
        places.Remove(register);
        if (constant is { } value)
        {
            constants.Add(register, value);
        }

        if (scale is { } step)
        {
            scales.Add(register, step);
        }

        if (place is not null)
        {
            places.Add(register, place);
        }
    }

    private DataAccess? Combine(int start, int index)
    {
        if (start == 0 || index == 0 || !constants.TryGetValue(start, out var address))
        {
            return null;
        }

        return new DataAccess(address, scales.GetValueOrDefault(index, 1));
    }
}
