namespace NesRecompiler.Splitting;

internal sealed class ControllerMenu(MenuSession session)
{
    private const byte A = 1;
    private const byte B = 2;
    private const byte Select = 4;
    private const byte Start = 8;
    private const byte Up = 16;
    private const byte Down = 32;
    private const byte Left = 64;
    private const byte Right = 128;
    private readonly List<CapturedGame> games = [];
    private readonly Dictionary<Position, int> positions = [];
    private int[] cursor = [];
    private byte confirm;
    private int extraRelease;

    private sealed class RetryNavigation : Exception
    {
    }

    private readonly record struct Position(string Selection, string Banks);
    private sealed record Choice(MenuCheckpoint Point, Position Position, CapturedGame Game);

    public byte[][] Explore()
    {
        if (!session.WaitForController())
        {
            throw new InvalidDataException("No controller polling.");
        }
        var root = session.Save();
        MenuCheckpoint? opened = null;
        foreach (var button in new byte[] { Start, A })
        {
            confirm = button;
            root.Restore();
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var point = session.Save();
                if (session.Launch(button) is { } first)
                {
                    return Walk(point, first);
                }
                if (attempt == 0 && button == Start)
                {
                    opened = session.Save();
                }
            }
        }
        if (opened is not null)
        {
            opened.Restore();
            confirm = A;
            if (session.Launch(confirm) is { } first)
            {
                return Walk(opened, first, Start);
            }
        }
        throw new InvalidDataException("No transfer to a game.");
    }

    private byte[][] Walk(MenuCheckpoint root, CapturedGame first, byte opener = 0)
    {
        var reads = session.LaunchReads.ToArray();
        try
        {
            return Navigate(root, first, opener, reads);
        }
        catch (RetryNavigation)
        {
            games.Clear();
            positions.Clear();
            extraRelease = 16;
            return Navigate(root, first, opener, reads);
        }
    }

    private byte[][] Navigate(MenuCheckpoint root, CapturedGame first, byte opener, int[] reads)
    {
        var directions = FindControls(root, first, opener, reads);
        root.Restore();
        var head = new Choice(root, new Position(Selection(), first.Identity), first);
        Add(head);
        byte row = 0;
        foreach (var direction in directions)
        {
            var next = TryMove(head, direction);
            if (next is null || positions.ContainsKey(next.Position))
            {
                continue;
            }
            if (row == 0)
            {
                row = direction;
                ScanLine(head, next, row);
                continue;
            }
            ScanPages(head, next, direction, row);
        }
        if (games.All(game => game.VectorBank == first.VectorBank))
        {
            throw new InvalidDataException("Only one independent program observed.");
        }
        return games.Select(game => game.Image).ToArray();
    }

    private byte[] FindControls(MenuCheckpoint root, CapturedGame first, byte opener, int[] reads)
    {
        root.Restore();
        var initial = session.WorkRam.ToArray();
        if (!session.Move(0, extraRelease))
        {
            throw new InvalidDataException("Cannot verify neutral controller input.");
        }
        var stable = reads.Where(address => address is < 256 or >= 512 &&
            session.WorkRam[address] == initial[address]).ToArray();
        if (session.Launch(confirm)?.Identity != first.Identity)
        {
            throw new InvalidDataException("Selection changed without controller input.");
        }
        var fields = new HashSet<int>();
        var directions = new List<byte>();
        foreach (var direction in new byte[] { Down, Right, Select, Up, Left, A, B, Start })
        {
            if (direction == confirm || direction == opener)
            {
                continue;
            }
            root.Restore();
            if (!session.Move(direction, extraRelease))
            {
                continue;
            }
            var changed = false;
            foreach (var address in stable)
            {
                if (session.WorkRam[address] != initial[address])
                {
                    fields.Add(address);
                    changed = true;
                }
            }
            if (changed || direction is not (A or B or Start))
            {
                directions.Add(direction);
            }
        }
        cursor = fields.ToArray();
        return directions.ToArray();
    }

    private string Selection()
    {
        var values = new byte[cursor.Length];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = session.WorkRam[cursor[index]];
        }
        return Convert.ToHexString(values);
    }

    private Choice? TryMove(Choice from, byte direction)
    {
        from.Point.Restore();
        if (!session.Move(direction, extraRelease))
        {
            return null;
        }
        var point = session.Save();
        var selection = Selection();
        var game = session.Launch(confirm);
        if (game is null)
        {
            point.Restore();
            session.Release();
            point = session.Save();
            selection = Selection();
            game = session.Launch(confirm);
            if (game is null)
            {
                if (extraRelease == 0)
                {
                    throw new RetryNavigation();
                }
                throw new InvalidDataException("Missing game handover.");
            }
        }
        return new Choice(point, new Position(selection, game.Identity), game);
    }

    private Choice Move(Choice from, byte direction) =>
        TryMove(from, direction) ?? throw new InvalidDataException("Controller stopped during navigation.");

    private Choice NextRow(Choice current, byte direction)
    {
        var next = Move(current, direction);
        if (next.Position != current.Position)
        {
            return next;
        }
        if (extraRelease == 0)
        {
            throw new RetryNavigation();
        }
        return Move(next, direction);
    }

    private void ScanLine(Choice first, Choice second, byte direction)
    {
        var current = second;
        while (true)
        {
            var next = NextRow(current, direction);
            if (current.Position != second.Position && next.Position == second.Position &&
                SameLaunch(current, first.Game) && SameLaunch(next, second.Game))
            {
                session.ConfirmCycle();
                return;
            }
            Add(current);
            if (next.Position == first.Position)
            {
                if (NextRow(next, direction).Position != second.Position)
                {
                    throw new InvalidDataException("Menu cycle did not repeat.");
                }
                session.ConfirmCycle();
                return;
            }
            if (next.Position == current.Position)
            {
                return;
            }
            current = next;
        }
    }

    private void ScanPages(Choice first, Choice page, byte direction, byte row)
    {
        while (true)
        {
            var second = Move(page, row);
            if (positions.TryGetValue(second.Position, out var index) && index > 0 &&
                SameLaunch(page, games[index - 1]) && SameLaunch(second, games[index]))
            {
                return;
            }
            Add(page);
            if (second.Position != page.Position)
            {
                ScanLine(page, second, row);
            }
            var next = Move(page, direction);
            if (next.Position == first.Position || next.Position == page.Position)
            {
                return;
            }
            page = next;
        }
    }

    private bool SameLaunch(Choice choice, CapturedGame game) =>
        choice.Game.VectorBank == game.VectorBank && choice.Game.Image.AsSpan().SequenceEqual(game.Image);

    private void Add(Choice choice)
    {
        if (!positions.TryAdd(choice.Position, games.Count))
        {
            throw new InvalidDataException("Unresolved menu cycle.");
        }
        games.Add(choice.Game);
    }
}
