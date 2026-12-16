namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    private const byte Carry = 1;
    private const byte Overflow = 0x40;

    public void LoadAccumulator(byte value)
    {
        State = State with { Accumulator = value, Status = LoadStatus(value) };
    }

    public void LoadX(byte value)
    {
        State = State with { X = value, Status = LoadStatus(value) };
    }

    public void LoadY(byte value)
    {
        State = State with { Y = value, Status = LoadStatus(value) };
    }

    public void Or(byte value) => LoadAccumulator((byte)(Accumulator | value));
    public void And(byte value) => LoadAccumulator((byte)(Accumulator & value));
    public void ExclusiveOr(byte value) => LoadAccumulator((byte)(Accumulator ^ value));

    public void AddWithCarry(byte value)
    {
        ApplySum(value, Accumulator + value + (State.Status & Carry));
    }

    private void ApplySum(byte value, int sum)
    {
        SetFlag(Carry, sum > 255);
        SetFlag(Overflow, (~(Accumulator ^ value) & (Accumulator ^ sum) & 0x80) != 0);
        LoadAccumulator(unchecked((byte)sum));
    }

    public void SubtractWithCarry(byte value) => AddWithCarry((byte)~value);

    public void TestBits(byte value)
    {
        var status = (State.Status & 0x3D) | (value & 0xC0);
        if ((Accumulator & value) == 0)
        {
            status |= 2;
        }
        State = State with { Status = (byte)status };
    }

    public void CompareAccumulator(byte value) => Compare(Accumulator, value);
    public void CompareX(byte value) => Compare(State.X, value);
    public void CompareY(byte value) => Compare(State.Y, value);

    private void Compare(byte register, byte operand)
    {
        SetFlag(Carry, register >= operand);
        UpdateFlags((byte)(register - operand));
    }

    private void SetFlag(byte mask, bool set)
    {
        var status = (byte)(State.Status & ~mask);
        if (set)
        {
            status |= mask;
        }
        State = State with { Status = status };
    }

    private byte UpdateFlags(byte value)
    {
        State = State with { Status = LoadStatus(value) };
        return value;
    }

    public byte ApplyUpdate(byte result) => UpdateFlags(result);
    public byte Increment(byte value) => UpdateFlags((byte)(value + 1));
    public byte Decrement(byte value) => UpdateFlags((byte)(value - 1));

    public byte ShiftLeft(byte value) => Left(value, 0);
    public byte RotateLeft(byte value) => Left(value, State.Status & Carry);
    public byte ShiftRight(byte value) => Right(value, 0);
    public byte RotateRight(byte value) => Right(value, State.Status & Carry);

    private byte Left(byte value, int carryIn)
    {
        SetFlag(Carry, (value & 0x80) != 0);
        return UpdateFlags((byte)((value << 1) | carryIn));
    }

    private byte Right(byte value, int carryIn)
    {
        SetFlag(Carry, (value & 1) != 0);
        return UpdateFlags((byte)((value >> 1) | (carryIn << 7)));
    }

    private void Implied(byte opcode)
    {
        Fetch(opcode);
        PollIrq();
        Read(ProgramCounter);
    }

    public void NoOperation() => Implied(0xEA);

    public void ClearCarry()
    {
        Implied(0x18);
        SetFlag(Carry, false);
    }

    public void SetCarry()
    {
        Implied(0x38);
        SetFlag(Carry, true);
    }

    public void ClearInterruptDisable()
    {
        Implied(0x58);
        SetFlag(InterruptDisable, false);
    }

    public void ClearOverflow()
    {
        Implied(0xB8);
        SetFlag(Overflow, false);
    }

    public void SetDecimal()
    {
        Implied(0xF8);
        SetFlag(DecimalFlag, true);
    }

    public byte ReadCounter(byte opcode)
    {
        Implied(opcode);
        return opcode switch
        {
            0xE8 or 0xCA => State.X,
            0xC8 or 0x88 => State.Y,
            _ => throw new ArgumentOutOfRangeException(nameof(opcode))
        };
    }

    public void IncrementX()
    {
        Implied(0xE8);
        LoadX((byte)(State.X + 1));
    }

    public void IncrementY()
    {
        Implied(0xC8);
        LoadY((byte)(State.Y + 1));
    }

    public void DecrementX()
    {
        Implied(0xCA);
        LoadX((byte)(State.X - 1));
    }

    public void DecrementY()
    {
        Implied(0x88);
        LoadY((byte)(State.Y - 1));
    }

    public void TransferAccumulatorToX()
    {
        Implied(0xAA);
        LoadX(Accumulator);
    }

    public void TransferAccumulatorToY()
    {
        Implied(0xA8);
        LoadY(Accumulator);
    }

    public void TransferXToAccumulator()
    {
        Implied(0x8A);
        LoadAccumulator(State.X);
    }

    public void TransferYToAccumulator()
    {
        Implied(0x98);
        LoadAccumulator(State.Y);
    }

    public void TransferStackPointerToX()
    {
        Implied(0xBA);
        LoadX(State.StackPointer);
    }
}
