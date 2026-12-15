namespace GenesisRecompiler.Runtime;

public interface IRecompiledProgram
{
    void Call(uint target);

    void Run(uint address, uint stopAt);

    string[] AmountTargets => [];
    void BindAmounts(Func<string, uint, uint, uint> amount) { }
}
