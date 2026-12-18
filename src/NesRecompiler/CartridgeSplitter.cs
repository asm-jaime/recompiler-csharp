using NesRecompiler.Runtime;
using NesRecompiler.Splitting;

namespace NesRecompiler;

public sealed record CartridgeSplit(byte[][] Games, bool FromController, int Frames, int Handoffs, string Reason);

public sealed class CartridgeSplitter
{
    private readonly MenuProgram compiler = new();

    public byte[][] Split(ReadOnlySpan<byte> image, CartridgeLayout? layout = null) => Inspect(image, layout).Games;

    public CartridgeSplit Inspect(ReadOnlySpan<byte> image, CartridgeLayout? layout = null)
    {
        MenuSession? session = null;
        var reason = "No banked controller menu.";
        try
        {
            var cartridge = NromCartridge.FromImage(image, layout);
            if (Candidate(cartridge))
            {
                var program = compiler.Bind(cartridge);
                session = new MenuSession(cartridge, program, new NesPipeline().UsesNtsc(image, layout));
                var games = new ControllerMenu(session).Explore();
                return new CartridgeSplit(games, true, session.Frames, session.Handoffs, "");
            }
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or InvalidOperationException
            or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            reason = error.Message;
        }
        var fallback = new LegacySplitter().Split(image, layout);
        return new CartridgeSplit(fallback, false, session?.Frames ?? 0, session?.Handoffs ?? 0, reason);
    }

    private bool Candidate(NromCartridge cartridge)
    {
        var program = cartridge.ProgramRom.Span;
        return cartridge.HasBankedProgram && program.Length >= 32768 &&
            program.IndexOf((ReadOnlySpan<byte>)[0x16, 0x40]) >= 0;
    }
}
