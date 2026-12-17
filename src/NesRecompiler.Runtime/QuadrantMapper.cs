namespace NesRecompiler.Runtime;

internal abstract class QuadrantMapper(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private readonly int[] quadrants = new int[4];

    protected void SetNamePage(int quadrant, int page)
    {
        if (Mirroring != Mirroring.Custom)
        {
            for (var index = 0; index < 4; index++)
            {
                quadrants[index] = CurrentPage(index);
            }
        }
        quadrants[quadrant & 3] = page & 1;
        SetNamePages(quadrants[0], quadrants[1], quadrants[2], quadrants[3]);
    }

    private int CurrentPage(int quadrant) => Mirroring switch
    {
        Mirroring.ScreenLow => 0,
        Mirroring.ScreenHigh => 1,
        _ when Vertical => quadrant & 1,
        _ => quadrant >> 1
    };
}
