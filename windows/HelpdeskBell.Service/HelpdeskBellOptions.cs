namespace HelpdeskBell.Service;

public sealed class HelpdeskBellOptions
{
    public const string SectionName = "HelpdeskBell";

    public Uri BackendUrl { get; set; } = new("http://127.0.0.1:3980/");

    public int StatePollIntervalMilliseconds { get; set; } = 5_000;

    public int DeviceReconnectDelayMilliseconds { get; set; } = 5_000;

    public List<BellDeviceOptions> Devices { get; set; } = [];
}

public sealed class BellDeviceOptions
{
    public required string DeviceId { get; set; }

    public List<BellButtonOptions> Buttons { get; set; } = [];
}

public sealed class BellButtonOptions
{
    public required byte ButtonId { get; set; }

    public required string StationId { get; set; }
}
