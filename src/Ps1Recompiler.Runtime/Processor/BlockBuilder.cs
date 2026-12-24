using System.Linq.Expressions;

namespace Ps1Recompiler.Runtime.Processor;

public sealed class BlockBuilder
{
    public const int MaximumWords = 66;
    private const int MaximumInstructions = 64;
    private const int LoadCost = 4;
    private readonly string[] names =
    [
        "Zero", "At", "V0", "V1", "A0", "A1", "A2", "A3", "T0", "T1", "T2", "T3", "T4", "T5", "T6", "T7",
        "S0", "S1", "S2", "S3", "S4", "S5", "S6", "S7", "T8", "T9", "K0", "K1", "Gp", "Sp", "Fp", "Ra"
    ];

    private readonly ParameterExpression cpu = Expression.Parameter(typeof(Cpu), "cpu");
    private readonly List<Expression> body = [];
    private readonly List<ParameterExpression> locals = [];
    private readonly Dictionary<int, uint> known = [];
    private (int Register, ParameterExpression Value)? pending;
    private LabelTarget result = Expression.Label(typeof(uint));

    public IReadOnlyDictionary<uint, string> Amounts { get; init; } = new Dictionary<uint, string>();

    public BlockPlan Build(uint address, Func<uint, uint?> fetch, uint? limit = null)
    {
        known.Clear();
        body.Clear();
        locals.Clear();
        pending = null;
        result = Expression.Label(typeof(uint));
        var words = new List<uint>();
        var cost = 0;
        var current = address;
        Expression? next = null;
        while (next is null)
        {
            var instruction = new Instruction(fetch(current) ?? 0);
            var following = new Instruction(fetch(current + 4) ?? 0);
            words.Add(instruction.Word);
            cost += Cost(instruction);
            if (instruction.IsBranch)
            {
                next = Branch(instruction, current, following);
                Commit(instruction);
                words.Add(following.Word);
                cost += Cost(following);
                Emit(following, current + 4, true, default);
                break;
            }

            var held = pending;
            pending = null;
            next = Emit(instruction, current, false, following);
            if (held is { } load && !instruction.Writes(load.Register))
            {
                Assign(load.Register, load.Value);
            }

            current += 4;
            if (words.Count == MaximumInstructions || current == limit)
            {
                next ??= Constant(current);
            }
        }

        if (pending is { } last)
        {
            Assign(last.Register, last.Value);
        }

        if (address >> 20 == 0xBFC)
        {
            cost *= 6;
        }

        RemoveReplacedConstants();
        body.Add(Expression.Label(result, next));
        return new BlockPlan(address, [.. words], cost, Expression.Lambda<Func<Cpu, uint>>(Expression.Block(locals, body), cpu));
    }

    private int Cost(Instruction instruction)
    {
        if (instruction.IsGeometryCommand)
        {
            return instruction.Function switch
            {
                0x01 => 15,
                0x06 or 0x12 or 0x10 or 0x11 or 0x29 => 8,
                0x30 => 23,
                0x13 => 19,
                0x16 => 44,
                0x3F => 39,
                0x20 => 30,
                0x1B or 0x1C or 0x1E or 0x2A or 0x14 => 17,
                _ => 6
            };
        }

        return instruction switch
        {
            { Operation: >= 32 and <= 38 or 50 } => 1 + LoadCost,
            { Operation: 0, Function: 26 or 27 } => 20,
            { Operation: 0, Function: 24 or 25 } => 6,
            _ => 1
        };
    }

    private void Commit(Instruction branch)
    {
        if (pending is not { } load)
        {
            return;
        }

        if (!branch.Writes(load.Register))
        {
            Assign(load.Register, load.Value);
        }

        pending = null;
    }

    private Expression Register(int index)
    {
        if (index == 0)
        {
            return Constant(0);
        }

        return Expression.Field(cpu, names[index]);
    }

    private ConstantExpression Constant(uint value)
    {
        return Expression.Constant(value);
    }

    private void Assign(int register, Expression value)
    {
        if (value is MemberExpression member && member.Member.Name == names[register])
        {
            return;
        }

        known.Remove(register);
        if (register != 0 && value is ConstantExpression { Value: uint number })
        {
            known[register] = number;
        }

        if (register != 0)
        {
            body.Add(Expression.Assign(Register(register), value));
        }
        else if (value is MethodCallExpression)
        {
            body.Add(value);
        }
    }

    private MethodCallExpression Call(string method, params Expression[] arguments)
    {
        return Expression.Call(cpu, typeof(Cpu).GetMethod(method)!, arguments);
    }

    private MethodCallExpression GeometryCall(string method, params Expression[] arguments)
    {
        return Expression.Call(Expression.Field(cpu, nameof(Cpu.Geometry)), typeof(GeometryEngine).GetMethod(method)!, arguments);
    }

    private ParameterExpression Local(Type type, string name, Expression value)
    {
        var local = Expression.Variable(type, $"{name}{locals.Count + 1}");
        locals.Add(local);
        body.Add(Expression.Assign(local, value));
        return local;
    }

    private Expression Add(Expression left, uint right)
    {
        if (left is ConstantExpression { Value: uint value })
        {
            return Constant(value + right);
        }

        if (right == 0)
        {
            return left;
        }

        if ((int)right < 0)
        {
            return Expression.Subtract(left, Constant(0 - right));
        }

        return Expression.Add(left, Constant(right));
    }

    private Expression Address(Instruction instruction)
    {
        return Add(Known(instruction.Source), instruction.SignedImmediate);
    }

    private Expression Known(int register)
    {
        if (known.TryGetValue(register, out var value))
        {
            return Constant(value);
        }

        return Register(register);
    }

    private void RemoveReplacedConstants()
    {
        for (var index = body.Count - 1; index >= 0; index--)
        {
            if (body[index] is BinaryExpression { NodeType: ExpressionType.Assign, Left: MemberExpression register, Right: ConstantExpression } &&
                IsReplaced(register.Member.Name, index + 1))
            {
                body.RemoveAt(index);
            }
        }
    }

    private bool IsReplaced(string register, int start)
    {
        for (var index = start; index < body.Count; index++)
        {
            var search = new RegisterSearch(register);
            switch (body[index])
            {
                case GotoExpression:
                    return false;
                case BinaryExpression { NodeType: ExpressionType.Assign, Left: MemberExpression target } assignment:
                    search.Visit(assignment.Right);
                    if (!search.Found && target.Member.Name == register)
                    {
                        return true;
                    }

                    break;
                default:
                    search.Visit(body[index]);
                    break;
            }

            if (search.Found)
            {
                return false;
            }
        }

        return false;
    }

    private sealed class RegisterSearch(string register) : ExpressionVisitor
    {
        public bool Found { get; private set; }

        protected override Expression VisitMember(MemberExpression node)
        {
            Found |= node.Member.Name == register;
            return base.VisitMember(node);
        }
    }

    private Expression Signed(Expression value)
    {
        if (value is ConstantExpression { Value: uint constant })
        {
            return Expression.Constant((int)constant);
        }

        return Expression.Convert(value, typeof(int));
    }

    private Expression Unsigned(Expression value)
    {
        return Expression.Convert(value, typeof(uint));
    }

    private Expression ShiftAmount(int register)
    {
        return Signed(Expression.And(Register(register), Constant(31)));
    }

    private Expression Branch(Instruction instruction, uint address, Instruction delayed)
    {
        var steady = pending is null && !delayed.Writes(instruction.Source);
        var link = 0;
        Expression? condition = null;
        Expression? target = null;
        var source = Register(instruction.Source);
        switch (instruction.Operation)
        {
            case 0:
                target = source;
                if (instruction.Source != 0 && (!steady || instruction.Function == 9))
                {
                    target = Local(typeof(uint), "target", source);
                }

                if (instruction.Function == 9)
                {
                    link = instruction.Destination;
                }

                break;
            case 1:
                condition = Expression.LessThan(Signed(source), Expression.Constant(0));
                if ((instruction.Target & 1) != 0)
                {
                    condition = Expression.GreaterThanOrEqual(Signed(source), Expression.Constant(0));
                }

                if ((instruction.Target & 0x1E) == 0x10)
                {
                    link = 31;
                }

                break;
            case 2 or 3:
                target = Constant(instruction.JumpTarget(address));
                if (instruction.Operation == 3)
                {
                    link = 31;
                }

                break;
            case 4:
                if (instruction.Source == instruction.Target)
                {
                    target = Constant(instruction.BranchTarget(address));
                }

                condition = Expression.Equal(source, Register(instruction.Target));
                break;
            case 5:
                condition = Expression.NotEqual(source, Register(instruction.Target));
                break;
            case 6:
                condition = Expression.LessThanOrEqual(Signed(source), Expression.Constant(0));
                break;
            default:
                condition = Expression.GreaterThan(Signed(source), Expression.Constant(0));
                break;
        }

        if (target is null)
        {
            if (!steady || link != 0 || instruction.Operation is 4 or 5 && delayed.Writes(instruction.Target))
            {
                condition = Local(typeof(bool), "taken", condition!);
            }

            target = Expression.Condition(condition!, Constant(instruction.BranchTarget(address)), Constant(address + 8));
        }

        if (link != 0)
        {
            Assign(link, Constant(address + 8));
        }

        return target;
    }

    private void Load(Instruction instruction, Expression value, Instruction following)
    {
        if (instruction.Target != 0 && following.Reads(instruction.Target))
        {
            pending = (instruction.Target, Local(typeof(uint), "loaded", value));
            return;
        }

        Assign(instruction.Target, value);
    }

    private Expression? Emit(Instruction instruction, uint address, bool delayed, Instruction following)
    {
        var source = Register(instruction.Source);
        var target = Register(instruction.Target);
        switch (instruction.Operation)
        {
            case 0:
                return Special(instruction, address, delayed);
            case 8:
                if (instruction.Source == 0)
                {
                    Assign(instruction.Target, Constant(instruction.SignedImmediate));
                }
                else
                {
                    Assign(instruction.Target, Call(nameof(Cpu.AddChecked), source, Constant(instruction.SignedImmediate), Constant(address), Expression.Constant(delayed)));
                }

                return null;
            case 9 when Amounts.TryGetValue(address, out var amount):
                var change = Expression.Parameter(typeof(uint), amount);
                if ((int)instruction.SignedImmediate < 0)
                {
                    Assign(instruction.Target, Expression.Subtract(source, change));
                }
                else
                {
                    Assign(instruction.Target, Expression.Add(source, change));
                }

                return null;
            case 9:
                Assign(instruction.Target, Address(instruction));
                return null;
            case 10:
                Assign(instruction.Target, Call(nameof(Cpu.LessSigned), source, Constant(instruction.SignedImmediate)));
                return null;
            case 11:
                Assign(instruction.Target, Call(nameof(Cpu.LessUnsigned), source, Constant(instruction.SignedImmediate)));
                return null;
            case 12:
                Assign(instruction.Target, Expression.And(source, Constant(instruction.Immediate)));
                return null;
            case 13:
                if (instruction.Source == 0)
                {
                    Assign(instruction.Target, Constant(instruction.Immediate));
                }
                else
                {
                    var origin = Known(instruction.Source);
                    if (origin is ConstantExpression { Value: uint high })
                    {
                        Assign(instruction.Target, Constant(high | instruction.Immediate));
                    }
                    else
                    {
                        Assign(instruction.Target, Expression.Or(origin, Constant(instruction.Immediate)));
                    }
                }

                return null;
            case 14:
                Assign(instruction.Target, Expression.ExclusiveOr(source, Constant(instruction.Immediate)));
                return null;
            case 15:
                Assign(instruction.Target, Constant(instruction.Immediate << 16));
                return null;
            case 16:
                return Control(instruction, address, following);
            case 18:
                Geometry(instruction, following);
                return null;
            case 32:
                Load(instruction, Call(nameof(Cpu.ReadSigned8), Address(instruction)), following);
                return null;
            case 33:
                Load(instruction, Call(nameof(Cpu.ReadSigned16), Address(instruction)), following);
                return null;
            case 34:
                Load(instruction, Call(nameof(Cpu.ReadLeft), Address(instruction), target), following);
                return null;
            case 35:
                Load(instruction, Call(nameof(Cpu.Read32), Address(instruction)), following);
                return null;
            case 36:
                Load(instruction, Call(nameof(Cpu.Read8), Address(instruction)), following);
                return null;
            case 37:
                Load(instruction, Call(nameof(Cpu.Read16), Address(instruction)), following);
                return null;
            case 38:
                Load(instruction, Call(nameof(Cpu.ReadRight), Address(instruction), target), following);
                return null;
            case 40:
                body.Add(Call(nameof(Cpu.Write8), Address(instruction), target));
                return null;
            case 41:
                body.Add(Call(nameof(Cpu.Write16), Address(instruction), target));
                return null;
            case 42:
                body.Add(Call(nameof(Cpu.WriteLeft), Address(instruction), target));
                return null;
            case 43:
                body.Add(Call(nameof(Cpu.Write32), Address(instruction), target));
                return null;
            case 46:
                body.Add(Call(nameof(Cpu.WriteRight), Address(instruction), target));
                return null;
            case 50:
                body.Add(GeometryCall(nameof(GeometryEngine.WriteData), Expression.Constant(instruction.Target), Call(nameof(Cpu.Read32), Address(instruction))));
                return null;
            case 58:
                body.Add(Call(nameof(Cpu.Write32), Address(instruction), GeometryCall(nameof(GeometryEngine.ReadData), Expression.Constant(instruction.Target))));
                return null;
            default:
                return Exception(10, address, delayed);
        }
    }

    private Expression Exception(uint reason, uint address, bool delayed)
    {
        var vector = Call(nameof(Cpu.Raise), Constant(reason), Constant(address), Expression.Constant(delayed));
        if (delayed)
        {
            body.Add(Expression.Return(result, vector));
        }

        return vector;
    }

    private Expression? Control(Instruction instruction, uint address, Instruction following)
    {
        switch (instruction.Source)
        {
            case 0:
                Load(instruction, Call(nameof(Cpu.ReadControl), Expression.Constant(instruction.Destination)), following);
                return null;
            case 4:
                body.Add(Call(nameof(Cpu.WriteControl), Expression.Constant(instruction.Destination), Register(instruction.Target)));
                return Constant(address + 4);
            default:
                body.Add(Call(nameof(Cpu.ReturnFromException)));
                return null;
        }
    }

    private void Geometry(Instruction instruction, Instruction following)
    {
        var data = Expression.Constant(instruction.Destination);
        var control = Expression.Constant(instruction.Destination + 32);
        var target = Register(instruction.Target);
        switch (instruction.Source)
        {
            case 0:
                Load(instruction, GeometryCall(nameof(GeometryEngine.ReadData), data), following);
                break;
            case 2:
                Load(instruction, GeometryCall(nameof(GeometryEngine.ReadData), control), following);
                break;
            case 4:
                body.Add(GeometryCall(nameof(GeometryEngine.WriteData), data, target));
                break;
            case 6:
                body.Add(GeometryCall(nameof(GeometryEngine.WriteData), control, target));
                break;
            case >= 16:
                body.Add(GeometryCall(nameof(GeometryEngine.Execute), Constant(instruction.Word & 0x1FFFFFF)));
                break;
        }
    }

    private Expression? Special(Instruction instruction, uint address, bool delayed)
    {
        var source = Register(instruction.Source);
        var target = Register(instruction.Target);
        var shift = Expression.Constant(instruction.Shift);
        switch (instruction.Function)
        {
            case 0:
                if (instruction.Shift == 0)
                {
                    Assign(instruction.Destination, target);
                }
                else
                {
                    Assign(instruction.Destination, Expression.LeftShift(target, shift));
                }

                return null;
            case 2:
                Assign(instruction.Destination, Expression.RightShift(target, shift));
                return null;
            case 3:
                Assign(instruction.Destination, Unsigned(Expression.RightShift(Signed(target), shift)));
                return null;
            case 4:
                Assign(instruction.Destination, Expression.LeftShift(target, ShiftAmount(instruction.Source)));
                return null;
            case 6:
                Assign(instruction.Destination, Expression.RightShift(target, ShiftAmount(instruction.Source)));
                return null;
            case 7:
                Assign(instruction.Destination, Unsigned(Expression.RightShift(Signed(target), ShiftAmount(instruction.Source))));
                return null;
            case 12:
                return Exception(8, address, delayed);
            case 13:
                return Exception(9, address, delayed);
            case 16:
                Assign(instruction.Destination, Expression.Field(cpu, nameof(Cpu.Hi)));
                return null;
            case 17:
                body.Add(Expression.Assign(Expression.Field(cpu, nameof(Cpu.Hi)), source));
                return null;
            case 18:
                Assign(instruction.Destination, Expression.Field(cpu, nameof(Cpu.Lo)));
                return null;
            case 19:
                body.Add(Expression.Assign(Expression.Field(cpu, nameof(Cpu.Lo)), source));
                return null;
            case 24:
                body.Add(Call(nameof(Cpu.MultiplySigned), source, target));
                return null;
            case 25:
                body.Add(Call(nameof(Cpu.MultiplyUnsigned), source, target));
                return null;
            case 26:
                body.Add(Call(nameof(Cpu.DivideSigned), source, target));
                return null;
            case 27:
                body.Add(Call(nameof(Cpu.DivideUnsigned), source, target));
                return null;
            case 32:
                Assign(instruction.Destination, Call(nameof(Cpu.AddChecked), source, target, Constant(address), Expression.Constant(delayed)));
                return null;
            case 33:
                Assign(instruction.Destination, Sum(instruction, source, target));
                return null;
            case 34:
                Assign(instruction.Destination, Call(nameof(Cpu.SubtractChecked), source, target, Constant(address), Expression.Constant(delayed)));
                return null;
            case 35:
                Assign(instruction.Destination, Expression.Subtract(source, target));
                return null;
            case 36:
                Assign(instruction.Destination, Expression.And(source, target));
                return null;
            case 37:
                Assign(instruction.Destination, Either(instruction, source, target));
                return null;
            case 38:
                Assign(instruction.Destination, Expression.ExclusiveOr(source, target));
                return null;
            case 39:
                Assign(instruction.Destination, Expression.OnesComplement(Either(instruction, source, target)));
                return null;
            case 42:
                Assign(instruction.Destination, Call(nameof(Cpu.LessSigned), source, target));
                return null;
            case 43:
                Assign(instruction.Destination, Call(nameof(Cpu.LessUnsigned), source, target));
                return null;
            default:
                return Exception(10, address, delayed);
        }
    }

    private Expression Sum(Instruction instruction, Expression source, Expression target)
    {
        if (instruction.Source == 0)
        {
            return target;
        }

        if (instruction.Target == 0)
        {
            return source;
        }

        return Expression.Add(source, target);
    }

    private Expression Either(Instruction instruction, Expression source, Expression target)
    {
        if (instruction.Source == 0)
        {
            return target;
        }

        if (instruction.Target == 0)
        {
            return source;
        }

        return Expression.Or(source, target);
    }
}
