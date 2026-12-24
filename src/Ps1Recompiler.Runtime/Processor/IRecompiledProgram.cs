namespace Ps1Recompiler.Runtime.Processor;

public interface IRecompiledProgram
{
    string[] AmountTargets => [];

    void Register(CodeCache code);

    void BindAmounts(Func<string, uint, uint, uint> amount)
    {
    }
}
