using System.Linq.Expressions;
using System.Text;
using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler;

public sealed class BlockWriter(SourceNames names)
{
    private readonly Dictionary<ParameterExpression, string> locals = [];
    private int count;

    public BlockWriter() : this(new SourceNames())
    {
    }

    public string Write(BlockPlan plan)
    {
        Start();
        var text = new StringBuilder();
        text.Append($"    private uint Block{plan.Address:X8}(Cpu cpu)\n    {{\n");
        var next = Statements(plan, out var lines);
        lines.AddRange(Leave(next));
        foreach (var line in lines)
        {
            text.Append($"        {line}\n".Replace("        \n", "\n"));
        }

        text.Append("    }\n");
        return text.ToString();
    }

    public void Start()
    {
        locals.Clear();
        count = 0;
    }

    public Expression Statements(BlockPlan plan, out List<string> lines)
    {
        lines = [];
        foreach (var expression in ((BlockExpression)plan.Body.Body).Expressions)
        {
            switch (expression)
            {
                case BinaryExpression { NodeType: ExpressionType.Assign, Left: ParameterExpression local } assignment:
                    var value = Value(assignment.Right);
                    count++;
                    locals[local] = $"{local.Name!.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')}{count}";
                    lines.Add($"var {locals[local]} = {value};");
                    break;
                case BinaryExpression { NodeType: ExpressionType.Assign } assignment:
                    lines.Add($"{Value(assignment.Left)} = {Value(assignment.Right)};");
                    break;
                case MethodCallExpression call:
                    lines.Add($"{Value(call)};");
                    break;
                case GotoExpression { Value: { } early }:
                    return early;
                case LabelExpression { DefaultValue: { } last }:
                    return last;
                default:
                    throw new NotSupportedException($"No C# form for {expression.NodeType}.");
            }
        }

        throw new InvalidDataException($"The block at {plan.Address:X8} has no end.");
    }

    public IEnumerable<string> Leave(Expression next)
    {
        if (next is ConditionalExpression choice)
        {
            return [$"if ({Value(choice.Test)})", "{", $"    return {Target(choice.IfTrue)};", "}", "", $"return {Target(choice.IfFalse)};"];
        }

        return [$"return {Target(next)};"];
    }

    public string Target(Expression next)
    {
        if (next is ConstantExpression { Value: uint address })
        {
            return names.Code(address);
        }

        return Value(next);
    }

    public string Opposite(Expression test)
    {
        if (test is BinaryExpression binary)
        {
            var type = binary.NodeType switch
            {
                ExpressionType.Equal => ExpressionType.NotEqual,
                ExpressionType.NotEqual => ExpressionType.Equal,
                ExpressionType.LessThan => ExpressionType.GreaterThanOrEqual,
                ExpressionType.GreaterThanOrEqual => ExpressionType.LessThan,
                ExpressionType.LessThanOrEqual => ExpressionType.GreaterThan,
                ExpressionType.GreaterThan => ExpressionType.LessThanOrEqual,
                _ => throw new NotSupportedException($"No opposite for {binary.NodeType}.")
            };
            return Value(Expression.MakeBinary(type, binary.Left, binary.Right));
        }

        return $"!{Value(test)}";
    }

    public string Value(Expression expression)
    {
        return expression switch
        {
            ConstantExpression { Value: uint number } => Number(number),
            ConstantExpression { Value: int number } => number.ToString(),
            ConstantExpression { Value: false } => "false",
            ConstantExpression { Value: true } => "true",
            ParameterExpression local => locals.GetValueOrDefault(local, local.Name!),
            MemberExpression { Expression: { } owner } member => $"{Value(owner)}.{member.Member.Name}",
            MethodCallExpression { Object: { } owner, Method.Name: var method, Arguments: [ConstantExpression { Value: uint address }, ..] arguments } when IsAccess(method) =>
                $"{Value(owner)}.{method}({string.Join(", ", arguments.Skip(1).Select(Value).Prepend(names.Data(address)))})",
            MethodCallExpression { Object: { } owner } call => $"{Value(owner)}.{call.Method.Name}({string.Join(", ", call.Arguments.Select(Value))})",
            UnaryExpression { NodeType: ExpressionType.OnesComplement } unary => $"~{Operand(unary.Operand)}",
            UnaryExpression { NodeType: ExpressionType.Convert } unary when unary.Type == typeof(int) => $"(int){Operand(unary.Operand)}",
            UnaryExpression { NodeType: ExpressionType.Convert } unary => $"(uint){Operand(unary.Operand)}",
            BinaryExpression binary => $"{Operand(binary.Left)} {Operator(binary.NodeType)} {Operand(binary.Right)}",
            _ => throw new NotSupportedException($"No C# form for {expression.NodeType}.")
        };
    }

    private bool IsAccess(string method)
    {
        return method.StartsWith("Read") && method != nameof(Cpu.ReadControl) && method != nameof(GeometryEngine.ReadData) ||
            method.StartsWith("Write") && method != nameof(Cpu.WriteControl) && method != nameof(GeometryEngine.WriteData);
    }

    private string Operand(Expression expression)
    {
        if (expression is BinaryExpression)
        {
            return $"({Value(expression)})";
        }

        return Value(expression);
    }

    private string Operator(ExpressionType type)
    {
        return type switch
        {
            ExpressionType.Add => "+",
            ExpressionType.Subtract => "-",
            ExpressionType.And => "&",
            ExpressionType.Or => "|",
            ExpressionType.ExclusiveOr => "^",
            ExpressionType.LeftShift => "<<",
            ExpressionType.RightShift => ">>",
            ExpressionType.Equal => "==",
            ExpressionType.NotEqual => "!=",
            ExpressionType.LessThan => "<",
            ExpressionType.LessThanOrEqual => "<=",
            ExpressionType.GreaterThan => ">",
            ExpressionType.GreaterThanOrEqual => ">=",
            _ => throw new NotSupportedException($"No C# operator for {type}.")
        };
    }

    private string Number(uint value)
    {
        if (value < 10)
        {
            return $"{value}u";
        }

        return $"0x{value:X}u";
    }
}
