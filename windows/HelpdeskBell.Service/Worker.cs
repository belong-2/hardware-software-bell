using HelpdeskBell.Device;
using Microsoft.Extensions.Options;

namespace HelpdeskBell.Service;

public sealed class Worker(
    IOptions<HelpdeskBellOptions> options,
    HelpdeskBellBackendClient backendClient,
    ILogger<Worker> logger) : BackgroundService
{
    private readonly HelpdeskBellOptions _options = options.Value;

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        ValidateConfiguration();

        logger.LogInformation(
            "Helpdesk Bell service starting with {DeviceCount} configured device(s).",
            _options.Devices.Count);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var discovered =
                    HelpdeskBellDevice.FindAll();

                var tasks = new List<Task>();

                foreach (var configuredDevice in _options.Devices)
                {
                    var deviceInfo =
                        discovered.FirstOrDefault(
                            device =>
                                string.Equals(
                                    device.DeviceId,
                                    configuredDevice.DeviceId,
                                    StringComparison.OrdinalIgnoreCase));

                    if (deviceInfo is null)
                    {
                        logger.LogWarning(
                            "Configured device {DeviceId} is not connected.",
                            configuredDevice.DeviceId);

                        continue;
                    }

                    tasks.Add(
                        RunDeviceAsync(
                            deviceInfo,
                            configuredDevice,
                            stoppingToken));
                }

                if (tasks.Count == 0)
                {
                    logger.LogWarning(
                        "No configured Helpdesk Bell devices are connected.");

                    await Task.Delay(
                        _options.DeviceReconnectDelayMilliseconds,
                        stoppingToken);

                    continue;
                }

                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Device supervision failed.");

                await Task.Delay(
                    _options.DeviceReconnectDelayMilliseconds,
                    stoppingToken);
            }
        }
    }

    private async Task RunDeviceAsync(
    HelpdeskBellDeviceInfo deviceInfo,
    BellDeviceOptions configuredDevice,
    CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Opening device {DeviceId}.",
            deviceInfo.DeviceId);

        using var device =
            HelpdeskBellDevice.Open(deviceInfo);

        using var sessionCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                stoppingToken);

        var sessionToken =
            sessionCancellation.Token;

        logger.LogInformation(
            "Device {DeviceId} synchronized.",
            device.DeviceId);

        foreach (
            var (buttonId, pressed) in
            device.InitialButtonStates
                .OrderBy(item => item.Key))
        {
            logger.LogInformation(
                "Button {ButtonId}: initial state {State}.",
                buttonId,
                pressed ? "Pressed" : "Released");
        }

        var buttonMap =
            configuredDevice.Buttons.ToDictionary(
                button => button.ButtonId);

        var indicatorCache =
            new Dictionary<byte, IndicatorState>();

        await ReconcileIndicatorsAsync(
            device,
            buttonMap,
            indicatorCache,
            sessionToken);

        var readTask =
            RunReadLoopAsync(
                device,
                buttonMap,
                sessionToken);

        var stateTask =
            RunStateLoopAsync(
                device,
                buttonMap,
                indicatorCache,
                sessionToken);

        var completedTask =
            await Task.WhenAny(
                readTask,
                stateTask);

        // Prevent the sibling loop from continuing to use this session.
        await sessionCancellation.CancelAsync();

        try
        {
            // Observe the task that triggered session termination.
            await completedTask;
        }
        finally
        {
            /*
             * Ensure the timer/state loop has exited before the device
             * reaches the end of its using scope and gets disposed.
             *
             * ReadEvent may still require explicit WinUSB cancellation,
             * discussed below.
             */
            try
            {
                await stateTask;
            }
            catch (OperationCanceledException)
                when (sessionToken.IsCancellationRequested)
            {
                // Expected during device-session shutdown.
            }
        }
    }

    private async Task RunReadLoopAsync(
        HelpdeskBellDevice device,
        IReadOnlyDictionary<byte, BellButtonOptions> buttonMap,
        CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var buttonEvent =
                await Task.Run(
                    device.ReadEvent,
                    stoppingToken);

            logger.LogInformation(
                "Device {DeviceId}: button={ButtonId}, event={EventType}, sequence={Sequence}.",
                device.DeviceId,
                buttonEvent.ButtonId,
                buttonEvent.EventType,
                buttonEvent.Sequence);

            // Releases and any future non-press events do not
            // create Helpdesk requests.
            if (
                buttonEvent.EventType !=
                ButtonEventType.Pressed)
            {
                continue;
            }

            if (
                !buttonMap.TryGetValue(
                    buttonEvent.ButtonId,
                    out var button))
            {
                logger.LogWarning(
                    "Ignoring unconfigured button {ButtonId} on device {DeviceId}.",
                    buttonEvent.ButtonId,
                    device.DeviceId);

                // Pico automatically entered Waiting when the press
                // was emitted. Nothing is mapped to this button,
                // so immediately re-arm it.
                device.SetIndicatorState(
                    buttonEvent.ButtonId,
                    IndicatorState.Idle);

                continue;
            }

            var request =
                new RingRequest(
                    button.StationId,
                    device.DeviceId,
                    buttonEvent.ButtonId,
                    buttonEvent.Sequence);

            try
            {
                var result =
                    await backendClient.RingAsync(
                        request,
                        stoppingToken);

                logger.LogInformation(
                    "Ring {Result}: station={StationId}, device={DeviceId}, button={ButtonId}, sequence={Sequence}.",
                    result,
                    button.StationId,
                    device.DeviceId,
                    buttonEvent.ButtonId,
                    buttonEvent.Sequence);

                // Pico already put itself into Waiting immediately
                // after successfully transmitting the press.
                // Reasserting it here is harmless and explicit.
                device.SetIndicatorState(
                    buttonEvent.ButtonId,
                    IndicatorState.Waiting);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Failed to submit ring for station {StationId}.",
                    button.StationId);

                // Backend did not establish a workflow request.
                // Don't leave the physical button permanently locked.
                device.SetIndicatorState(
                    buttonEvent.ButtonId,
                    IndicatorState.Idle);
            }
        }
    }

    private async Task RunStateLoopAsync(
        HelpdeskBellDevice device,
        IReadOnlyDictionary<byte, BellButtonOptions> buttonMap,
        IDictionary<byte, IndicatorState> indicatorCache,
        CancellationToken stoppingToken)
    {
        using var timer =
            new PeriodicTimer(
                TimeSpan.FromMilliseconds(
                    _options.StatePollIntervalMilliseconds));

        while (
            await timer.WaitForNextTickAsync(
                stoppingToken))
        {
            await ReconcileIndicatorsAsync(
                device,
                buttonMap,
                indicatorCache,
                stoppingToken);
        }
    }

    private async Task ReconcileIndicatorsAsync(
        HelpdeskBellDevice device,
        IReadOnlyDictionary<byte, BellButtonOptions> buttonMap,
        IDictionary<byte, IndicatorState> indicatorCache,
        CancellationToken stoppingToken)
    {
        foreach (var (buttonId, button) in buttonMap)
        {
            try
            {
                var state =
                    await backendClient.GetStationStateAsync(
                        button.StationId,
                        stoppingToken);

                var indicator =
                    state.State.ToLowerInvariant()
                    switch
                    {
                        "idle" =>
                            IndicatorState.Idle,

                        "waiting" =>
                            IndicatorState.Waiting,

                        "assigned" =>
                            IndicatorState.Assigned,

                        _ => throw new InvalidDataException(
                            $"Unsupported workflow state '{state.State}' " +
                            $"for station {button.StationId}.")
                    };

                if (
                    indicatorCache.TryGetValue(
                        buttonId,
                        out var previous) &&
                    previous == indicator)
                {
                    continue;
                }

                device.SetIndicatorState(
                    buttonId,
                    indicator);

                indicatorCache[buttonId] =
                    indicator;

                logger.LogInformation(
                    "Station {StationId}: indicator={Indicator}, backend version={Version}.",
                    button.StationId,
                    indicator,
                    state.Version);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Preserve the last known indicator state when the
                // backend temporarily disappears.
                logger.LogWarning(
                    ex,
                    "Unable to reconcile station {StationId}.",
                    button.StationId);
            }
        }
    }

    private void ValidateConfiguration()
    {
        if (_options.Devices.Count == 0)
        {
            throw new InvalidOperationException(
                "No Helpdesk Bell devices are configured.");
        }

        var deviceIds =
            new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

        var stationIds =
            new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

        foreach (var device in _options.Devices)
        {
            if (!deviceIds.Add(device.DeviceId))
            {
                throw new InvalidOperationException(
                    $"Duplicate device ID '{device.DeviceId}'.");
            }

            var buttonIds =
                new HashSet<byte>();

            foreach (var button in device.Buttons)
            {
                if (
                    button.ButtonId is < 1 or
                    > HelpdeskBellDevice.ButtonCount)
                {
                    throw new InvalidOperationException(
                        $"Device {device.DeviceId} has invalid " +
                        $"button ID {button.ButtonId}.");
                }

                if (!buttonIds.Add(button.ButtonId))
                {
                    throw new InvalidOperationException(
                        $"Device {device.DeviceId} maps button " +
                        $"{button.ButtonId} more than once.");
                }

                if (!stationIds.Add(button.StationId))
                {
                    throw new InvalidOperationException(
                        $"Station '{button.StationId}' is mapped more than once.");
                }
            }
        }
    }
}
