namespace NesRecompiler.Runtime;

public readonly record struct DecimalAwardLayout(ushort Mode, byte Disabled, byte BonusIndex, ushort Digits,
    ushort Lives, byte Limit, byte Sound, ushort SoundCall);

public sealed partial class RecompiledMachine
{
    public void RunDecimalAward(IRecompiledProgram program, ushort pc, int offset, DecimalAwardLayout layout,
        Func<Span<byte>, byte, byte, byte, (int Written, bool Overflow, bool CheckLives, bool Bonus)> apply,
        string rule)
    {
        if (!CanContinue(program) || ProgramCounter != pc || ProgramOffset(0) != offset)
        {
            return;
        }
        bool Ready()
        {
            if (!ContinueRule(program, pc, offset, rule))
            {
                return false;
            }
            if (ProgramOffset(0) == offset + ProgramCounter - pc)
            {
                return true;
            }
            RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, "Changed mapping"));
            return false;
        }

        LoadY(ReadOperand(Absolute(0xAC, layout.Mode)));
        if (!Ready())
        {
            return;
        }
        CompareY(Immediate(0xC0, layout.Disabled));
        if (!Ready())
        {
            return;
        }
        var ram = InternalRamFrom(0);
        Span<byte> digits = stackalloc byte[State.X + 1];
        ram.Slice(layout.Digits, digits.Length).CopyTo(digits);
        var award = apply(digits, Accumulator, State.Y, ram[layout.Lives]);
        Branch(0xF0, 55, award.Written == 0);
        for (var written = 0; written < award.Written; written++)
        {
            if (!Ready())
            {
                return;
            }
            CompareX(Immediate(0xE0, layout.BonusIndex));
            if (!Ready())
            {
                return;
            }
            Branch(0xD0, 24, State.X != layout.BonusIndex);
            if (State.X == layout.BonusIndex && !CheckBonus())
            {
                return;
            }
            var carry = written + 1 < award.Written || award.Overflow;
            if (!WriteDigit(digits[State.X], carry))
            {
                return;
            }
            if (!carry)
            {
                break;
            }
            if (!Ready())
            {
                return;
            }
            LoadAccumulatorImmediate(1);
            if (!Ready())
            {
                return;
            }
            CompareX(Immediate(0xE0, 0));
            if (!Ready())
            {
                return;
            }
            Branch(0xF0, 7, State.X == 0);
            if (State.X == 0)
            {
                break;
            }
            if (!Ready())
            {
                return;
            }
            DecrementX();
            if (!Ready())
            {
                return;
            }
            JumpAbsolute((ushort)(pc + 7));
        }
        if (Ready())
        {
            ReturnFromSubroutine();
            CompleteRule(pc, offset, rule);
        }

        bool WriteDigit(byte digit, bool carry)
        {
            if (!Ready())
            {
                return false;
            }
            ClearCarry();
            if (!Ready())
            {
                return false;
            }
            ReadOperand(AbsoluteX(0x7D, layout.Digits));
            var sum = (int)digit;
            if (carry)
            {
                sum += 10;
            }
            AddWithCarry(unchecked((byte)(sum - Accumulator)));
            if (!Ready())
            {
                return false;
            }
            CompareAccumulator(Immediate(0xC9, 10));
            if (!Ready())
            {
                return false;
            }
            Branch(0x90, 16, !carry);
            if (!Ready())
            {
                return false;
            }
            if (carry)
            {
                SetCarry();
                if (!Ready())
                {
                    return false;
                }
                SubtractWithCarry(Immediate(0xE9, 10));
                if (!Ready())
                {
                    return false;
                }
            }
            Store(AbsoluteX(0x9D, layout.Digits, alwaysRead: true), Accumulator);
            return true;
        }

        bool CheckBonus()
        {
            if (!Ready())
            {
                return false;
            }
            PushAccumulator();
            if (!Ready())
            {
                return false;
            }
            LoadAccumulator(ReadOperand(AbsoluteX(0xBD, layout.Digits)));
            if (!Ready())
            {
                return false;
            }
            And(Immediate(0x29, 1));
            if (!Ready())
            {
                return false;
            }
            Branch(0xF0, 15, !award.CheckLives);
            if (award.CheckLives)
            {
                if (!Ready())
                {
                    return false;
                }
                LoadAccumulatorAbsolute(layout.Lives);
                if (!Ready())
                {
                    return false;
                }
                CompareAccumulator(Immediate(0xC9, layout.Limit));
                if (!Ready())
                {
                    return false;
                }
                Branch(0xF0, 8, !award.Bonus);
                if (award.Bonus)
                {
                    if (!Ready())
                    {
                        return false;
                    }
                    ModifyMemory(Absolute(0xEE, layout.Lives), Increment);
                    if (!Ready())
                    {
                        return false;
                    }
                    LoadAccumulatorImmediate(layout.Sound);
                    if (!Ready())
                    {
                        return false;
                    }
                    JumpToSubroutine(layout.SoundCall);
                    RuleCompleted?.Invoke(new RuleVisit(pc, offset, rule, "Bonus call"));
                    return false;
                }
            }
            if (!Ready())
            {
                return false;
            }
            PullAccumulator();
            return true;
        }
    }
}
