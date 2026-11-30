using HelpdeskBell.Device;

Console.WriteLine("Helpdesk Bell V2 Monitor");

var devices = HelpdeskBellDevice.FindAll();

Console.WriteLine(
    $"Found {devices.Count} device(s).");

if (devices.Count == 0)
{
    return 1;
}

var deviceInfo = devices[0];

Console.WriteLine(
    $"Opening {deviceInfo.DeviceId}...");

using var device =
    HelpdeskBellDevice.Open(deviceInfo);

Console.WriteLine(
    "Device synchronized.");

foreach (
    var state in
    device.InitialButtonStates
        .OrderBy(x => x.Key))
{
    Console.WriteLine(
        $"Button {state.Key}: " +
        $"{(state.Value ? "pressed" : "released")}");
}

Console.WriteLine();
Console.WriteLine(
    "Button 1 is IDLE. Press BTN-C.");
Console.WriteLine(
    "Ctrl+C to quit.");

while (true)
{
    var buttonEvent = device.ReadEvent();

    Console.WriteLine(
        $"EVENT  " +
        $"type={buttonEvent.EventType}  " +
        $"button={buttonEvent.ButtonId}  " +
        $"state={buttonEvent.State}  " +
        $"sequence={buttonEvent.Sequence}");

    if (buttonEvent.EventType != ButtonEventType.Pressed)
    {
        continue;
    }

    var buttonId = buttonEvent.ButtonId;

    Console.WriteLine();
    Console.WriteLine(
        $"BUTTON {buttonId} PRESSED");

    // The Pico automatically enters Waiting immediately
    // after successfully transmitting the Pressed event.
    Console.WriteLine(
        $"Button {buttonId}: WAITING for 10 seconds. " +
        "Indicator should be flashing.");

    await Task.Delay(
        TimeSpan.FromSeconds(10));

    Console.WriteLine(
        $"Button {buttonId}: ASSIGNED for 10 seconds. " +
        "Indicator should be solid.");

    device.SetIndicatorState(
        buttonId,
        IndicatorState.Assigned);

    await Task.Delay(
        TimeSpan.FromSeconds(10));

    Console.WriteLine(
        $"Button {buttonId}: IDLE. " +
        "Indicator should turn off.");

    device.SetIndicatorState(
        buttonId,
        IndicatorState.Idle);

    Console.WriteLine(
        $"Button {buttonId} is ready for another press.");

    Console.WriteLine();
}

