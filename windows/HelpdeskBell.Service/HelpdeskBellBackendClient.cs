using System.Net;
using System.Net.Http.Json;

namespace HelpdeskBell.Service;

public sealed class HelpdeskBellBackendClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<HelpdeskBellBackendClient> _logger;

    public HelpdeskBellBackendClient(HttpClient httpClient, ILogger<HelpdeskBellBackendClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<RingResult> RingAsync(RingRequest request, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.PostAsJsonAsync(
                "api/helpdesk-bell/v1/rings",
                request,
                cancellationToken);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            _logger.LogInformation("Station {StationId} already has an active request", request.StationId);

            return RingResult.AlreadyActive;
        }

        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<RingResponse>(
                    cancellationToken: cancellationToken);

        if (result is null)
        {
            throw new InvalidDataException("Backend returned an empty ring response.");
        }

        return RingResult.Created;
    }

    public async Task<StationStateResponse>
        GetStationStateAsync(string stationId, CancellationToken cancellationToken)
    {
        var escapedStationId = Uri.EscapeDataString(stationId);

        var state = await _httpClient.GetFromJsonAsync<StationStateResponse>(
                $"api/helpdesk-bell/v1/stations/" +
                $"{escapedStationId}/state",
                cancellationToken);

        return state ?? throw new InvalidDataException(
                   $"Backend returned no state for {stationId}.");
    }
}

public enum RingResult
{
    Created,
    AlreadyActive
}
