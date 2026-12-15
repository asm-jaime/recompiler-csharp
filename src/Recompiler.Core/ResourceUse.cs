namespace Recompiler.Core;

public readonly record struct ResourceUse(long Frame, string Layer, int X, int Y, int Tile,
    string Source, int Palette, string Colors, bool FlipX, bool FlipY, bool Priority,
    int Object = -1, int Columns = 1, int Rows = 1, int Part = 0, int? VisiblePixels = null)
{
    public const string Header = "Frame\tLayer\tX\tY\tTile\tSource\tPalette\tColors\tFlipX\tFlipY\tPriority\tObject\tColumns\tRows\tPart\tVisiblePixels";

    public string Row() =>
        $"{Frame}\t{Layer}\t{X}\t{Y}\t{Tile}\t{Source}\t{Palette}\t{Colors}\t{FlipX}\t{FlipY}\t{Priority}\t{Object}\t{Columns}\t{Rows}\t{Part}\t{VisiblePixels}";
}
