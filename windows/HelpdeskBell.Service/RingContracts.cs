namespace HelpdeskBell.Service;

public sealed record RingRequest(
    string StationId,
    string DeviceId,
    byte ButtonId,
    uint ButtonSequence);

public sealed record RingResponse(
    Guid RequestId,
    string StationId,
    string State,
    uint Version,
    DateTimeOffset RequestedAt);

public sealed record StationStateResponse(
    string StationId,
    string State,
    uint Version,
    string? AssignedToName);
