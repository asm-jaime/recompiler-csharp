namespace GenesisRecompiler.Runtime;

public interface IRecompiledExternalRoutines
{
    bool IsRemapped(uint address);

    void Call(RecompiledMachine machine, uint target);
}
