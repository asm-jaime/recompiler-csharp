namespace Ps1Recompiler.Runtime.Hardware;

public sealed class SerialPort
{
    private const int AcknowledgeLength = 100;
    private readonly Scheduler scheduler;
    private readonly Interrupts interrupts;
    private readonly DigitalPad[] pads;
    private readonly MemoryCard[] cards;
    private ISerialDevice? selected;
    private byte outgoing;
    private byte incoming = 0xFF;
    private bool received;
    private long acknowledgeEnd;
    private bool interruptFlag;
    private bool addressed;
    private ushort control;
    private ushort mode;
    private ushort baud = 0x88;

    public SerialPort(Scheduler scheduler, Interrupts interrupts, DigitalPad[] pads, MemoryCard[] cards)
    {
        this.scheduler = scheduler;
        this.interrupts = interrupts;
        this.pads = pads;
        this.cards = cards;
        scheduler.Bind(Activity.PadTransfer, Transfer);
        scheduler.Bind(Activity.PadAcknowledge, Acknowledge);
    }

    public uint Read(uint offset)
    {
        switch (offset)
        {
            case 0:
                received = false;
                return incoming | 0xFFFFFF00;
            case 4:
                return ReadStatus();
            case 8:
                return mode;
            case 10:
                return control;
            case 14:
                return baud;
            default:
                return 0;
        }
    }

    public void Write(uint offset, uint value)
    {
        switch (offset)
        {
            case 0:
                outgoing = (byte)value;
                received = false;
                scheduler.After(Activity.PadTransfer, Math.Max(200, baud * 8));
                break;
            case 8:
                mode = (ushort)value;
                break;
            case 10:
                SetControl((ushort)value);
                break;
            case 14:
                baud = (ushort)value;
                break;
        }
    }

    private uint ReadStatus()
    {
        var status = 1u;
        if (received)
        {
            status |= 2;
        }

        if (!scheduler.IsPending(Activity.PadTransfer))
        {
            status |= 4;
        }

        if (scheduler.Now < acknowledgeEnd)
        {
            status |= 0x80;
        }

        if (interruptFlag)
        {
            status |= 0x200;
        }

        return status;
    }

    private void SetControl(ushort value)
    {
        var changedSlot = ((control ^ value) & 0x2000) != 0;
        control = value;
        if ((value & 0x10) != 0)
        {
            interruptFlag = false;
            control &= 0xFFEF;
        }

        if ((value & 0x40) != 0)
        {
            control = 0;
            mode = 0;
            received = false;
            interruptFlag = false;
        }

        if ((control & 2) == 0 || changedSlot)
        {
            foreach (var pad in pads)
            {
                pad.Deselect();
            }

            foreach (var card in cards)
            {
                card.Deselect();
            }

            selected = null;
            addressed = false;
            acknowledgeEnd = 0;
            scheduler.Cancel(Activity.PadAcknowledge);
            scheduler.Cancel(Activity.PadTransfer);
        }
    }

    private void Transfer()
    {
        received = true;
        incoming = 0xFF;
        acknowledgeEnd = 0;
        if ((control & 2) == 0)
        {
            return;
        }

        if (!addressed)
        {
            addressed = true;
            var slot = control >> 13 & 1;
            selected = outgoing switch
            {
                1 => pads[slot],
                0x81 => cards[slot],
                _ => null
            };
        }

        if (selected is null)
        {
            return;
        }

        var (reply, more) = selected.Exchange(outgoing);
        incoming = reply;
        if (!more)
        {
            return;
        }

        var delay = 450;
        if (selected is MemoryCard)
        {
            delay = 170;
        }

        scheduler.After(Activity.PadAcknowledge, delay);
    }

    private void Acknowledge()
    {
        acknowledgeEnd = scheduler.Now + AcknowledgeLength;
        if ((control & 0x1000) != 0 && !interruptFlag)
        {
            interruptFlag = true;
            interrupts.Request(InterruptSource.Pad);
        }
    }
}
