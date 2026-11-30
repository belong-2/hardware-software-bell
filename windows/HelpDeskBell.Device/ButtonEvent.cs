using System.Buffers.Binary;

namespace HelpdeskBell.Device;

public enum ButtonEventType : byte
{
    Sync = 1,
    Pressed = 2,
    Released = 3
}

public readonly record struct ButtonEvent(
    byte Version,
    ButtonEventType EventType,
    byte ButtonId,
    bool State,
    uint Sequence)
{
    public const int PacketSize = 8;
    public const byte ProtocolVersion = 2;

    public static ButtonEvent Parse(
        ReadOnlySpan<byte> packet)
    {
        if (packet.Length != PacketSize)
        {
            throw new InvalidDataException(
                $"Expected {PacketSize} bytes, received {packet.Length}.");
        }

        var version = packet[0];

        if (version != ProtocolVersion)
        {
            throw new InvalidDataException(
                $"Unsupported Helpdesk Bell protocol version {version}. " +
                $"Expected {ProtocolVersion}.");
        }

        var eventType =
            (ButtonEventType)packet[1];

        if (!Enum.IsDefined(eventType))
        {
            throw new InvalidDataException(
                $"Unknown Helpdesk Bell event type 0x{packet[1]:X2}.");
        }

        var buttonId = packet[2];

        if (buttonId is < 1 or > 5)
        {
            throw new InvalidDataException(
                $"Invalid button ID {buttonId}.");
        }

        var state = packet[3] switch
        {
            0 => false,
            1 => true,

            _ => throw new InvalidDataException(
                $"Invalid button state {packet[3]}.")
        };

        var sequence =
            BinaryPrimitives.ReadUInt32LittleEndian(
                packet[4..8]);

        return new ButtonEvent(
            version,
            eventType,
            buttonId,
            state,
            sequence);
    }
}
