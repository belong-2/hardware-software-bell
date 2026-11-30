namespace HelpdeskBell.Device;

internal enum HostCommandType : byte
{
    Sync = 1,
    SetIndicatorState = 2
}

internal readonly record struct HostCommand(
    HostCommandType CommandType,
    byte ButtonId,
    byte Value)
{
    public const int PacketSize = 8;

    public byte[] ToPacket()
    {
        return
        [
            ButtonEvent.ProtocolVersion,
            (byte)CommandType,
            ButtonId,
            Value,
            0,
            0,
            0,
            0
        ];
    }

    public static HostCommand Sync()
        => new(
            HostCommandType.Sync,
            0,
            0);

    public static HostCommand SetIndicator(
        byte buttonId,
        IndicatorState state)
        => new(
            HostCommandType.SetIndicatorState,
            buttonId,
            (byte)state);
}
