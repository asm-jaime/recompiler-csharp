namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public void DiscardImplied(byte opcode) => Implied(opcode);
    public void Discard(byte value) { }

    public byte ShiftLeftOr(byte value)
    {
        var result = ShiftLeft(value);
        Or(result);
        return result;
    }

    public byte RotateLeftAnd(byte value)
    {
        var result = RotateLeft(value);
        And(result);
        return result;
    }

    public byte ShiftRightExclusiveOr(byte value)
    {
        var result = ShiftRight(value);
        ExclusiveOr(result);
        return result;
    }

    public byte RotateRightAdd(byte value)
    {
        var result = RotateRight(value);
        AddWithCarry(result);
        return result;
    }

    public byte DecrementCompare(byte value)
    {
        var result = (byte)(value - 1);
        CompareAccumulator(result);
        return result;
    }

    public byte IncrementSubtract(byte value)
    {
        var result = (byte)(value + 1);
        SubtractWithCarry(result);
        return result;
    }

    public void AndCarry(byte value)
    {
        And(value);
        SetFlag(Carry, Negative);
    }

    public void AndShiftRight(byte value) => LoadAccumulator(ShiftRight((byte)(Accumulator & value)));

    public void AndRotateRight(byte value)
    {
        var result = RotateRight((byte)(Accumulator & value));
        LoadAccumulator(result);
        SetFlag(Carry, (result & 64) != 0);
        SetFlag(Overflow, ((result ^ (result << 1)) & 64) != 0);
    }

    public void LoadAccumulatorAndX(byte value)
    {
        State = State with { Accumulator = value, X = value, Status = LoadStatus(value) };
    }

    public void LoadMaskedStack(byte value)
    {
        LoadAccumulatorAndX((byte)(State.StackPointer & value));
        State = State with { StackPointer = Accumulator };
    }

    public void SubtractFromAccumulatorAndX(byte value)
    {
        var result = (Accumulator & State.X) - value;
        SetFlag(Carry, result >= 0);
        LoadX((byte)result);
    }

    public void UnstableAndX(byte value) => LoadAccumulator((byte)((Accumulator | 0xEE) & State.X & value));
    public void UnstableLoad(byte value) => LoadAccumulatorAndX((byte)((Accumulator | 0xEE) & value));

    public ushort ZeroPagePointer(byte opcode, byte pointer) => ReadPointer(ZeroPage(opcode, pointer));

    public void StoreHighAccumulatorAndX(ushort address) => StoreHigh(address, State.Y, (byte)(Accumulator & State.X));

    public void StoreHighStack(ushort address)
    {
        State = State with { StackPointer = (byte)(Accumulator & State.X) };
        StoreHigh(address, State.Y, State.StackPointer);
    }

    public void StoreHighY(ushort address) => StoreHigh(address, State.X, State.Y);
    public void StoreHighX(ushort address) => StoreHigh(address, State.Y, State.X);

    private void StoreHigh(ushort address, byte index, byte register)
    {
        var destination = Indexed(address, index, true);
        var value = (byte)(register & ((address >> 8) + 1));
        if ((address >> 8) != (destination >> 8))
        {
            destination = (ushort)((value << 8) | (destination & 255));
        }
        Store(destination, value);
    }
}
