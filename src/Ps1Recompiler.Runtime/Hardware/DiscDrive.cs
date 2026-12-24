using Ps1Recompiler.Runtime.Disc;

namespace Ps1Recompiler.Runtime.Hardware;

public sealed class DiscDrive
{
    private const int CommandDelay = 25000;
    private const int SeekDelay = 300000;
    private const int SectorDelay = VideoTiming.ProcessorClock / 75;
    private const byte MotorOn = 2;
    private const byte Reading = 0x20;
    private const byte Seeking = 0x40;
    private const byte Playing = 0x80;
    private readonly IDiscImage? disc;
    private readonly Scheduler scheduler;
    private readonly Interrupts interrupts;
    private readonly Spu spu;
    private readonly string region;
    private readonly SectorHeader positions = new();
    private readonly AudioSectorDecoder audio = new();
    private readonly Queue<byte> parameters = [];
    private readonly Queue<byte> response = [];
    private readonly Queue<(int Kind, byte[] Data)> waiting = [];
    private readonly byte[] sector = new byte[RawDisc.SectorSize];
    private readonly byte[] lastHeader = new byte[8];
    private byte[] data = [];
    private int dataPosition;
    private int index;
    private byte command;
    private byte secondCommand;
    private byte interruptEnable;
    private byte interruptFlag;
    private byte status = MotorOn;
    private byte mode;
    private byte filterFile;
    private byte filterChannel;
    private int requested;
    private bool seekPending;
    private int position;
    private bool muted;
    private bool audioMuted;
    private bool sectorWaiting;
    private byte[] volumes = [0x80, 0, 0x80, 0];
    private readonly byte[] nextVolumes = [0x80, 0, 0x80, 0];

    public DiscDrive(IDiscImage? disc, string region, Scheduler scheduler, Interrupts interrupts, Spu spu)
    {
        this.disc = disc;
        this.region = region;
        this.scheduler = scheduler;
        this.interrupts = interrupts;
        this.spu = spu;
        scheduler.Bind(Activity.DiscCommand, Execute);
        scheduler.Bind(Activity.DiscResponse, FinishCommand);
        scheduler.Bind(Activity.DiscSector, ReadNext);
    }

    public Action<int, byte[]>? SectorFilter { get; set; }

    public long SectorsRead { get; private set; }

    public byte Read(uint register)
    {
        switch (register)
        {
            case 0:
                return ReadState();
            case 1:
                if (response.TryDequeue(out var value))
                {
                    return value;
                }

                return 0;
            case 2:
                return ReadByte();
            default:
                if ((index & 1) == 0)
                {
                    return (byte)(interruptEnable | 0xE0);
                }

                return (byte)(interruptFlag | 0xE0);
        }
    }

    public void Write(uint register, byte value)
    {
        if (register == 0)
        {
            index = value & 3;
            return;
        }

        switch (index * 4 + (int)register)
        {
            case 1:
                command = value;
                scheduler.After(Activity.DiscCommand, CommandDelay);
                break;
            case 2:
                if (parameters.Count < 16)
                {
                    parameters.Enqueue(value);
                }

                break;
            case 3:
                if ((value & 0x80) != 0)
                {
                    LoadData();
                }
                else
                {
                    dataPosition = data.Length;
                }

                break;
            case 6:
                interruptEnable = (byte)(value & 31);
                Notify();
                break;
            case 7:
                Acknowledge(value);
                break;
            case 10:
                nextVolumes[0] = value;
                break;
            case 11:
                nextVolumes[1] = value;
                break;
            case 13:
                nextVolumes[2] = value;
                break;
            case 14:
                nextVolumes[3] = value;
                break;
            case 15:
                audioMuted = (value & 1) != 0;
                if ((value & 0x20) != 0)
                {
                    volumes = [.. nextVolumes];
                }

                break;
        }
    }

    public uint ReadWord()
    {
        return (uint)(ReadByte() | ReadByte() << 8 | ReadByte() << 16 | ReadByte() << 24);
    }

    private byte ReadState()
    {
        var state = index;
        if (parameters.Count == 0)
        {
            state |= 8;
        }

        if (parameters.Count < 16)
        {
            state |= 16;
        }

        if (response.Count > 0)
        {
            state |= 32;
        }

        if (dataPosition < data.Length)
        {
            state |= 64;
        }

        if (scheduler.IsPending(Activity.DiscCommand))
        {
            state |= 128;
        }

        return (byte)state;
    }

    private byte ReadByte()
    {
        if (dataPosition >= data.Length)
        {
            return 0;
        }

        return data[dataPosition++];
    }

    private void LoadData()
    {
        if (dataPosition < data.Length)
        {
            return;
        }

        var start = 24;
        var length = 2048;
        if ((mode & 0x20) != 0)
        {
            start = 12;
            length = 2340;
        }

        data = sector.AsSpan(start, length).ToArray();
        dataPosition = 0;
    }

    private void Acknowledge(byte value)
    {
        interruptFlag &= (byte)~(value & 31);
        if ((value & 0x40) != 0)
        {
            parameters.Clear();
        }

        if (interruptFlag == 0)
        {
            response.Clear();
            DeliverNext();
        }
    }

    private void Notify()
    {
        if ((interruptFlag & interruptEnable) != 0)
        {
            interrupts.Request(InterruptSource.Disc);
        }
    }

    private void Respond(int kind, params byte[] bytes)
    {
        waiting.Enqueue((kind, bytes));
        if (interruptFlag == 0)
        {
            DeliverNext();
        }
    }

    private void DeliverNext()
    {
        if (!waiting.TryDequeue(out var next))
        {
            if (!sectorWaiting)
            {
                return;
            }

            sectorWaiting = false;
            next = (1, [status]);
        }

        response.Clear();
        foreach (var value in next.Data)
        {
            response.Enqueue(value);
        }

        interruptFlag = (byte)next.Kind;
        Notify();
    }

    private void Fail(byte reason)
    {
        Respond(5, (byte)(status | 1), reason);
    }

    private void Execute()
    {
        if (interruptFlag != 0)
        {
            scheduler.After(Activity.DiscCommand, 2000);
            return;
        }

        var arguments = parameters.ToArray();
        parameters.Clear();
        var needed = command switch
        {
            2 => 3,
            0x0D => 2,
            0x0E or 0x12 or 0x14 or 0x19 => 1,
            _ => 0
        };
        if (arguments.Length < needed)
        {
            Fail(0x20);
            return;
        }

        if (disc is null && command is 3 or 6 or 0x1B or 0x15 or 0x16 or 0x13 or 0x14)
        {
            Fail(0x80);
            return;
        }

        switch (command)
        {
            case 1:
                Respond(3, status);
                break;
            case 2:
                requested = (positions.FromBcd(arguments[0]) * 60 + positions.FromBcd(arguments[1])) * 75 + positions.FromBcd(arguments[2]) - 150;
                seekPending = true;
                Respond(3, status);
                break;
            case 3:
                Play(arguments);
                break;
            case 6 or 0x1B:
                Respond(3, status);
                Start(Reading);
                break;
            case 7:
                status |= MotorOn;
                Respond(3, status);
                Later(CommandDelay);
                break;
            case 8:
                Halt();
                Respond(3, status);
                status = 0;
                Later(CommandDelay);
                break;
            case 9:
                Pause();
                break;
            case 0x0A:
                Respond(3, status);
                Halt();
                mode = 0x20;
                status = MotorOn;
                Later(CommandDelay * 4);
                break;
            case 0x0B:
                muted = true;
                Respond(3, status);
                break;
            case 0x0C:
                muted = false;
                Respond(3, status);
                break;
            case 0x0D:
                filterFile = arguments[0];
                filterChannel = arguments[1];
                Respond(3, status);
                break;
            case 0x0E:
                mode = arguments[0];
                Respond(3, status);
                break;
            case 0x0F:
                Respond(3, status, mode, 0, filterFile, filterChannel);
                break;
            case 0x10:
                Respond(3, [.. lastHeader]);
                break;
            case 0x11:
                ReportPosition();
                break;
            case 0x12:
                Respond(3, status);
                Later(SeekDelay);
                break;
            case 0x13:
                Respond(3, status, 1, positions.ToBcd(disc!.Tracks[^1].Number));
                break;
            case 0x14:
                ReportTrack(positions.FromBcd(arguments[0]));
                break;
            case 0x15 or 0x16:
                Halt();
                status |= Seeking;
                Respond(3, status);
                Later(SeekTime());
                break;
            case 0x19:
                Test(arguments[0]);
                break;
            case 0x1A:
                Respond(3, status);
                Later(CommandDelay);
                break;
            case 0x1C or 0x1E:
                Respond(3, status);
                Later(SeekDelay);
                break;
            default:
                Fail(0x40);
                break;
        }
    }

    private void Later(int cycles)
    {
        secondCommand = command;
        scheduler.After(Activity.DiscResponse, cycles);
    }

    private void FinishCommand()
    {
        switch (secondCommand)
        {
            case 0x15 or 0x16:
                position = requested;
                seekPending = false;
                status &= unchecked((byte)~Seeking);
                disc!.ReadSector(position, sector);
                sector.AsSpan(12, 8).CopyTo(lastHeader);
                Respond(2, status);
                break;
            case 0x1A when disc is null:
                Respond(5, 8, 0x40, 0, 0, 0, 0, 0, 0);
                break;
            case 0x1A:
                Respond(2, status, 0, 0x20, 0, (byte)'S', (byte)'C', (byte)'E', (byte)region[0]);
                break;
            default:
                Respond(2, status);
                break;
        }
    }

    private int SeekTime()
    {
        var distance = Math.Abs(requested - position);
        if (distance < 32)
        {
            return 30000;
        }

        return SeekDelay + distance * 20;
    }

    private int SectorTime()
    {
        if ((mode & 0x80) != 0 && (status & Playing) == 0)
        {
            return SectorDelay / 2;
        }

        return SectorDelay;
    }

    private void Halt()
    {
        scheduler.Cancel(Activity.DiscSector);
        status &= MotorOn;
        sectorWaiting = false;
    }

    private void Start(byte activity)
    {
        Halt();
        status |= (byte)(MotorOn | activity);
        var delay = SectorTime();
        if (seekPending)
        {
            delay += SeekTime();
            position = requested;
            seekPending = false;
        }

        audio.Reset();
        scheduler.After(Activity.DiscSector, delay);
    }

    private void Play(byte[] arguments)
    {
        if (arguments.Length > 0 && arguments[0] != 0)
        {
            var number = positions.FromBcd(arguments[0]);
            if (disc!.Tracks.FirstOrDefault(track => track.Number == number) is { } track)
            {
                requested = track.Start;
                seekPending = true;
            }
        }

        Respond(3, status);
        Start(Playing);
    }

    private void Pause()
    {
        Respond(3, status);
        var delay = CommandDelay;
        if ((status & (Reading | Playing)) != 0)
        {
            delay = SectorTime() * 2;
        }

        Halt();
        Later(delay);
    }

    private DiscTrack TrackAt(int sectorNumber)
    {
        return disc!.Tracks.LastOrDefault(track => sectorNumber >= track.Start) ?? disc.Tracks[0];
    }

    private byte[] Position()
    {
        if (disc is null)
        {
            return new byte[8];
        }

        var track = TrackAt(position);
        var relative = Math.Max(0, position - track.Start);
        var absolute = position + 150;
        return
        [
            positions.ToBcd(track.Number), 1,
            positions.ToBcd(relative / 4500), positions.ToBcd(relative / 75 % 60), positions.ToBcd(relative % 75),
            positions.ToBcd(absolute / 4500), positions.ToBcd(absolute / 75 % 60), positions.ToBcd(absolute % 75)
        ];
    }

    private void ReportPosition()
    {
        Respond(3, Position());
    }

    private void ReportTrack(int number)
    {
        var start = disc!.SectorCount;
        if (number > 0)
        {
            if (disc.Tracks.FirstOrDefault(track => track.Number == number) is not { } found)
            {
                Fail(0x10);
                return;
            }

            start = found.Start;
        }

        start += 150;
        Respond(3, status, positions.ToBcd(start / 4500), positions.ToBcd(start / 75 % 60));
    }

    private void Test(byte argument)
    {
        switch (argument)
        {
            case 0x20:
                Respond(3, 0x94, 0x09, 0x19, 0xC0);
                break;
            case 0x22:
                Respond(3, [.. "for Europe"u8]);
                break;
            default:
                Respond(3, status);
                break;
        }
    }

    private void ReadNext()
    {
        if (position >= disc!.SectorCount)
        {
            Halt();
            Respond(4, status);
            return;
        }

        scheduler.After(Activity.DiscSector, SectorTime());
        if ((status & Playing) != 0)
        {
            PlaySector();
            position++;
            return;
        }

        var next = new byte[RawDisc.SectorSize];
        disc.ReadSector(position, next);
        SectorsRead++;
        SectorFilter?.Invoke(position, next);
        position++;
        next.AsSpan(12, 8).CopyTo(lastHeader);
        var submode = next[18];
        if ((mode & 0x40) != 0 && next[15] == 2 && (submode & 0x44) == 0x44)
        {
            if ((mode & 8) == 0 || next[16] == filterFile && next[17] == filterChannel)
            {
                if (!muted && !audioMuted)
                {
                    audio.Decode(next, volumes, spu.QueueDiscAudio);
                }
            }

            return;
        }

        next.CopyTo(sector, 0);
        if (interruptFlag != 0 || waiting.Count > 0)
        {
            sectorWaiting = true;
            return;
        }

        Respond(1, status);
    }

    private void PlaySector()
    {
        var track = TrackAt(position);
        if ((mode & 2) != 0 && position + 1 >= track.Start + track.Length)
        {
            Halt();
            Respond(4, status);
            return;
        }

        var samples = new byte[RawDisc.SectorSize];
        disc!.ReadSector(position, samples);
        if (track.IsAudio && !muted)
        {
            for (var offset = 0; offset < samples.Length; offset += 4)
            {
                int left = BitConverter.ToInt16(samples, offset);
                int right = BitConverter.ToInt16(samples, offset + 2);
                audio.Mix(left, right, volumes, spu.QueueDiscAudio);
            }
        }

        if ((mode & 4) != 0 && position % 10 == 0 && interruptFlag == 0)
        {
            var place = Position();
            if (position / 10 % 2 == 0)
            {
                Respond(1, status, place[0], place[1], place[5], place[6], place[7], 0, 0);
            }
            else
            {
                Respond(1, status, place[0], place[1], place[2], (byte)(place[3] | 0x80), place[4], 0, 0);
            }
        }
    }
}
