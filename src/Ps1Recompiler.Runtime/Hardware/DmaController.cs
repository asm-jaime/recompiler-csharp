using System.Buffers.Binary;

namespace Ps1Recompiler.Runtime.Hardware;

public sealed class DmaController
{
    private const uint Busy = 0x01000000;
    private const uint AddressMask = 0x1FFFFC;
    private readonly uint[] addresses = new uint[7];
    private readonly uint[] blocks = new uint[7];
    private readonly uint[] controls = new uint[7];
    private readonly byte[] ram;
    private readonly byte[] codeWords;
    private readonly Action<uint> invalidate;
    private readonly Scheduler scheduler;
    private readonly Interrupts interrupts;
    private readonly Gpu gpu;
    private readonly VideoDecoder decoder;
    private readonly DiscDrive drive;
    private readonly Spu spu;
    private uint enabled = 0x07654321;
    private uint interruptControl;
    private int decoderWords;
    private uint decoderAddress;

    public DmaController(byte[] ram, byte[] codeWords, Action<uint> invalidate, Scheduler scheduler, Interrupts interrupts,
        Gpu gpu, VideoDecoder decoder, DiscDrive drive, Spu spu)
    {
        this.ram = ram;
        this.codeWords = codeWords;
        this.invalidate = invalidate;
        this.scheduler = scheduler;
        this.interrupts = interrupts;
        this.gpu = gpu;
        this.decoder = decoder;
        this.drive = drive;
        this.spu = spu;
        for (var index = 0; index < controls.Length; index++)
        {
            var channel = index;
            scheduler.Bind(Activity.Dma0 + index, () => Finish(channel));
        }
    }

    public uint Read(uint offset)
    {
        var channel = (int)(offset >> 4);
        if (channel == 7)
        {
            return (offset & 12) switch
            {
                0 => enabled,
                4 => interruptControl,
                _ => 0
            };
        }

        return (offset & 12) switch
        {
            0 => addresses[channel],
            4 => blocks[channel],
            _ => controls[channel]
        };
    }

    public void Write(uint offset, uint value)
    {
        var channel = (int)(offset >> 4);
        if (channel == 7)
        {
            if ((offset & 12) == 0)
            {
                enabled = value;
                for (var index = 0; index < controls.Length; index++)
                {
                    Start(index);
                }
            }
            else if ((offset & 12) == 4)
            {
                var flags = interruptControl & 0x7F000000 & ~value;
                interruptControl = value & 0x00FF803F | flags;
                UpdateMaster(false);
            }

            return;
        }

        switch (offset & 12)
        {
            case 0:
                addresses[channel] = value & 0xFFFFFF;
                break;
            case 4:
                blocks[channel] = value;
                break;
            default:
                controls[channel] = value & 0x71770703;
                if (channel == 6)
                {
                    controls[channel] = value & 0x51000000 | 2;
                }

                if ((value & Busy) == 0)
                {
                    scheduler.Cancel(Activity.Dma0 + channel);
                    if (channel == 1)
                    {
                        decoderWords = 0;
                    }
                }

                Start(channel);
                break;
        }
    }

    private uint ReadRam(uint address)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(ram.AsSpan((int)(address & AddressMask)));
    }

    private void WriteRam(uint address, uint value)
    {
        address &= AddressMask;
        BinaryPrimitives.WriteUInt32LittleEndian(ram.AsSpan((int)address), value);
        if (codeWords[address >> 2] != 0)
        {
            invalidate(address);
        }
    }

    private void Start(int channel)
    {
        var control = controls[channel];
        if ((control & Busy) == 0 || (enabled >> channel * 4 & 8) == 0 || scheduler.IsPending(Activity.Dma0 + channel) || channel == 1 && decoderWords > 0)
        {
            return;
        }

        var mode = control >> 9 & 3;
        if (mode == 0 && (control & 0x10000000) == 0)
        {
            return;
        }

        controls[channel] &= ~0x10000000u;
        if (mode == 2)
        {
            var list = SendList(addresses[channel]);
            scheduler.After(Activity.Dma0 + channel, 20 + list);
            return;
        }

        var words = (int)(blocks[channel] & 0xFFFF);
        if (words == 0)
        {
            words = 0x10000;
        }

        if (mode == 1)
        {
            words *= Math.Max(1, (int)(blocks[channel] >> 16));
        }

        if (channel == 1)
        {
            decoderWords = words;
            decoderAddress = addresses[1];
            ReceiveVideo();
            return;
        }

        Copy(channel, words);
        if (mode == 1)
        {
            addresses[channel] += (uint)words * 4;
            blocks[channel] &= 0xFFFF;
        }

        var cost = channel switch
        {
            3 => 24,
            4 => 4,
            _ => 1
        };
        scheduler.After(Activity.Dma0 + channel, 20 + words * cost);
        if (channel == 0)
        {
            ReceiveVideo();
        }
    }

    private void ReceiveVideo()
    {
        if (decoderWords == 0)
        {
            return;
        }

        while (decoderWords > 0 && decoder.TryRead(out var value))
        {
            WriteRam(decoderAddress, value);
            decoderAddress += 4;
            decoderWords--;
        }

        if (decoderWords == 0)
        {
            var words = (blocks[1] & 0xFFFF) * Math.Max(1, blocks[1] >> 16);
            addresses[1] = decoderAddress;
            blocks[1] &= 0xFFFF;
            scheduler.After(Activity.Dma1, 20 + words * 8);
        }
    }

    private void Copy(int channel, int words)
    {
        var address = addresses[channel];
        var step = 4u;
        if ((controls[channel] & 2) != 0)
        {
            step = 0xFFFFFFFC;
        }

        if (channel == 6)
        {
            for (; words > 1; words--)
            {
                WriteRam(address, address - 4 & 0xFFFFFF);
                address -= 4;
            }

            WriteRam(address, 0xFFFFFF);
            return;
        }

        var toDevice = (controls[channel] & 1) != 0;
        for (; words > 0; words--)
        {
            if (toDevice)
            {
                Send(channel, ReadRam(address));
            }
            else
            {
                WriteRam(address, Receive(channel));
            }

            address += step;
        }
    }

    private void Send(int channel, uint value)
    {
        switch (channel)
        {
            case 0:
                decoder.WriteData(value);
                break;
            case 2:
                gpu.WriteCommand(value);
                break;
            case 4:
                spu.WriteMemory((ushort)value);
                spu.WriteMemory((ushort)(value >> 16));
                break;
        }
    }

    private uint Receive(int channel)
    {
        return channel switch
        {
            2 => gpu.ReadData(),
            3 => drive.ReadWord(),
            4 => (uint)(spu.ReadMemory() | spu.ReadMemory() << 16),
            _ => 0xFFFFFFFF
        };
    }

    private int SendList(uint address)
    {
        var cost = 0;
        for (var nodes = 0; nodes < 0x80000; nodes++)
        {
            var header = ReadRam(address);
            var count = header >> 24;
            for (var index = 1u; index <= count; index++)
            {
                gpu.WriteCommand(ReadRam(address + index * 4));
            }

            cost += (int)count + 5;
            address = header & 0xFFFFFF;
            if ((address & 0x800000) != 0)
            {
                break;
            }
        }

        return cost;
    }

    private void Finish(int channel)
    {
        controls[channel] &= ~Busy;
        if ((interruptControl >> 16 + channel & 1) != 0)
        {
            interruptControl |= 1u << 24 + channel;
            UpdateMaster(true);
        }
    }

    private void UpdateMaster(bool mayRequest)
    {
        var before = interruptControl & 0x80000000;
        interruptControl &= 0x7FFFFFFF;
        var active = (interruptControl >> 16 & interruptControl >> 24 & 0x7F) != 0;
        if ((interruptControl & 0x8000) != 0 || (interruptControl & 0x800000) != 0 && active)
        {
            interruptControl |= 0x80000000;
            if (before == 0 || mayRequest && active)
            {
                interrupts.Request(InterruptSource.Dma);
            }
        }
    }
}
