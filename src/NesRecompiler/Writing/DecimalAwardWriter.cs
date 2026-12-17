using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteDecimalAwards(Dictionary<string, string> files)
    {
        foreach (var routine in new DecimalAwardRecovery().Discover(map))
        {
            if (routine.Body.Concat(routine.Callers).Any(site =>
                Operations.ContainsKey(site.Code) || routineBodies.ContainsKey(site.Code)))
            {
                continue;
            }
            var entry = routine.Entry;
            var key = $"DecimalAward_{entry.Id}";
            var name = Symbol(key, key);
            var rule = $"{name}.DecimalAward.Apply";
            files[$"Rules/{name}/DecimalAward.cs"] = $$"""
                using System;

                namespace Recovered.{{name}};

                public sealed class DecimalAward
                {
                    public (int Written, bool Overflow, bool CheckLives, bool Bonus) Apply(
                        Span<byte> digits, byte amount, byte mode, byte lives)
                    {
                        if (mode == {{routine.Disabled}} || digits.IsEmpty)
                        {
                            return default;
                        }
                        var checkLives = false;
                        var written = 0;
                        var carry = false;
                        for (var index = digits.Length - 1; index >= 0; index--)
                        {
                            if (index == {{routine.BonusIndex}})
                            {
                                checkLives = (digits[index] & 1) != 0;
                            }
                            var sum = unchecked((byte)(digits[index] + amount));
                            written++;
                            carry = sum >= 10;
                            if (!carry)
                            {
                                digits[index] = sum;
                                break;
                            }
                            digits[index] = (byte)(sum - 10);
                            amount = 1;
                        }
                        return (written, carry, checkLives, checkLives && lives != {{routine.Limit}});
                    }
                }
                """;
            files[$"Recompiled/{name}/DecimalAwardAdapter.cs"] = $$"""
                using NesRecompiler.Runtime;

                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.DecimalAward Rule_{{entry.Id}} = new();

                    private void Call_{{entry.Id}}(RecompiledMachine machine)
                    {
                        machine.JumpToSubroutine(0x{{entry.Pc:X4}});
                        machine.RunDecimalAward(this, 0x{{entry.Pc:X4}}, 0x{{entry.Code.ProgramOffset:X5}},
                            new DecimalAwardLayout(0x{{routine.Mode:X4}}, {{routine.Disabled}}, {{routine.BonusIndex}},
                                0x{{routine.Digits:X4}}, 0x{{routine.Lives:X4}}, {{routine.Limit}}, 0x{{routine.Sound:X2}}, 0x{{routine.SoundCall:X4}}),
                            Rule_{{entry.Id}}.Apply, "{{rule}}");
                    }
                }
                """;
            BindCallers(name, "DecimalAward.Apply", entry, routine.Callers, routine.Body);
        }
    }
}
