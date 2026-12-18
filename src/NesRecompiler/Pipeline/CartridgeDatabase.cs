using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using NesRecompiler.Runtime;

namespace NesRecompiler;

public sealed class CartridgeDatabase
{
    private readonly Dictionary<(int Size, string Digest), XElement?> entries = [];

    public CartridgeDatabase(Stream xml)
    {
        using var reader = XmlReader.Create(xml, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            IgnoreComments = true
        });
        try
        {
            var root = XElement.Load(reader);
            if (root.Name != "nes20db")
            {
                throw new InvalidDataException("Expected an NES 2.0 XML database.");
            }
            foreach (var game in root.Elements("game"))
            {
                if (game.Element("rom") is { } rom && rom.Attribute("sha1") is { } digest)
                {
                    var key = (Size(rom), digest.Value.ToUpperInvariant());
                    if (!entries.TryAdd(key, game))
                    {
                        entries[key] = null;
                    }
                }
            }
        }
        catch (XmlException error)
        {
            throw new InvalidDataException("Invalid NES 2.0 XML database.", error);
        }
    }

    public CartridgeLayout? Find(ReadOnlySpan<byte> image)
    {
        if (!image.StartsWith("NES\x1A"u8))
        {
            return Match(image, 0, 0);
        }
        if (image.Length < 16)
        {
            return null;
        }
        var payload = image[16..];
        var match = Match(payload, 16, 0);
        if (match is not null)
        {
            return match;
        }
        var declared = image[4] * 16384 + image[5] * 8192;
        if ((image[6] & 4) == 0 && declared > 0 && declared < payload.Length)
        {
            match = Match(payload[..declared], 16, payload.Length - declared);
            if (match is not null || image[6] is not (0x60 or 0x61) || payload.Length != declared + 256)
            {
                return match;
            }
            var prefixed = Match(payload[256..], 272, 0);
            if (prefixed is not null && prefixed.ValidHeader(image))
            {
                return prefixed;
            }
        }
        return null;
    }

    private CartridgeLayout? Match(ReadOnlySpan<byte> data, int headerSize, int extra)
    {
        if (!entries.TryGetValue((data.Length, Digest(data)), out var game) || game is null ||
            game.Element("pcb") is not { } pcb || game.Element("prgrom") is not { } program ||
            game.Element("trainer") is not null)
        {
            return null;
        }
        var programSize = Size(program);
        var character = game.Element("chrrom");
        var characterSize = Size(character);
        var footerSize = Size(game.Element("footer"));
        if (programSize <= 0 || characterSize < 0 || footerSize < 0 ||
            (long)programSize + characterSize + footerSize != data.Length ||
            !Matches(program, data[..programSize]) ||
            character is not null && !Matches(character, data.Slice(programSize, characterSize)))
        {
            return null;
        }
        var mapper = (int?)pcb.Attribute("mapper") ?? -1;
        var submapper = (int?)pcb.Attribute("submapper") ?? 0;
        var console = (int?)game.Element("console")?.Attribute("type") ?? 0;
        if (console != 0 && !(mapper == 256 && console is 6 or 7))
        {
            throw new NotSupportedException($"Database identifies console type {console} on mapper {mapper}.{submapper}.");
        }
        var flags = (string?)pcb.Attribute("mirroring") switch
        {
            "H" => 0,
            "V" => 1,
            "4" => 8,
            _ => throw new NotSupportedException("Unsupported database mirroring.")
        };
        if ((int?)pcb.Attribute("battery") == 1)
        {
            flags |= 2;
        }
        return new CartridgeLayout(headerSize, programSize, characterSize, mapper, submapper,
            checked(Size(game.Element("prgram")) + Size(game.Element("prgnvram"))),
            checked(Size(game.Element("chrram")) + Size(game.Element("chrnvram"))),
            (byte)flags, footerSize + extra)
        {
            Timing = (int?)game.Element("console")?.Attribute("region")
        };
    }

    private int Size(XElement? section) => (int?)section?.Attribute("size") ?? 0;

    private string Digest(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA1.HashData(data));

    private bool Matches(XElement section, ReadOnlySpan<byte> data) =>
        string.Equals((string?)section.Attribute("sha1"), Digest(data), StringComparison.OrdinalIgnoreCase);
}
