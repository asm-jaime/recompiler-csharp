namespace Ps1Recompiler;

public interface ICodeImage
{
    bool Contains(uint address);

    uint? ReadWord(uint address);
}
