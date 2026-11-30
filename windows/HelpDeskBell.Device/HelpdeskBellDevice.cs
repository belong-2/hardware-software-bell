using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HelpdeskBell.Device;

public sealed class HelpdeskBellDevice : IDisposable
{
    public static readonly Guid InterfaceGuid = new("6B89673F-283D-4B1E-AF38-8D6464B64800");
    private const byte ButtonInPipe = 0x81;
    private const byte ButtonOutPipe = 0x01;

    public const int ButtonCount = 5;

    private readonly SafeFileHandle _deviceHandle;
    private IntPtr _winUsbHandle;
    private bool _disposed;
    private bool _synchronized;

    public string DeviceId { get; }
    public string DevicePath { get; }
    public IReadOnlyDictionary<byte, bool> InitialButtonStates { get; private set; }
        = new Dictionary<byte, bool>();

    private HelpdeskBellDevice(
        HelpdeskBellDeviceInfo device,
        SafeFileHandle deviceHandle,
        IntPtr winUsbHandle)
    {
        DeviceId = device.DeviceId;
        DevicePath = device.DevicePath;
        _deviceHandle = deviceHandle;
        _winUsbHandle = winUsbHandle;
    }

    public static IReadOnlyList<HelpdeskBellDeviceInfo> FindAll()
    {
        var guid = InterfaceGuid;
        var infoSet = NativeMethods.SetupDiGetClassDevs(
            ref guid,
            null,
            IntPtr.Zero,
            NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);

        if (infoSet == NativeMethods.INVALID_HANDLE_VALUE)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "SetupDiGetClassDevs failed");
        }

        try
        {
            var devices = new List<HelpdeskBellDeviceInfo>();

            for (uint index = 0; ; index++)
            {
                var interfaceData = new NativeMethods.SP_DEVICE_INTERFACE_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.SP_DEVICE_INTERFACE_DATA>()
                };

                if (!NativeMethods.SetupDiEnumDeviceInterfaces(
                        infoSet,
                        IntPtr.Zero,
                        ref guid,
                        index,
                        ref interfaceData))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == NativeMethods.ERROR_NO_MORE_ITEMS) break;

                    throw new Win32Exception(
                        error,
                        "SetupDiEnumDeviceInterfaces failed");
                }

                var path = GetDevicePath(infoSet, interfaceData);
                devices.Add(new HelpdeskBellDeviceInfo(
                    CreateDeviceId(path),
                    path));
            }

            return devices;
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(infoSet);
        }
    }

    public static HelpdeskBellDevice Open(HelpdeskBellDeviceInfo device)
    {
        var file = NativeMethods.CreateFile(
            device.DevicePath,
            NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
            NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
            IntPtr.Zero,
            NativeMethods.OPEN_EXISTING,
            NativeMethods.FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (file.IsInvalid)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                $"Could not open {device.DevicePath}");
        }

        if (!NativeMethods.WinUsb_Initialize(file, out var winUsb))
        {
            var error = Marshal.GetLastWin32Error();
            file.Dispose();
            throw new Win32Exception(error, "WinUsb_Initialize failed");
        }

        var helpdeskBellDevice = new HelpdeskBellDevice(device, file, winUsb);

        try
        {
            helpdeskBellDevice.InitialButtonStates = helpdeskBellDevice.Synchronize();

            return helpdeskBellDevice;
        }
        catch
        {
            helpdeskBellDevice.Dispose();
            throw;
        }
    }

    private ButtonEvent ReadRawEvent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var packet = new byte[ButtonEvent.PacketSize];

        while (true)
        {
            if (!NativeMethods.WinUsb_ReadPipe(
                    _winUsbHandle,
                    ButtonInPipe,
                    packet,
                    (uint)packet.Length,
                    out var transferred,
                    IntPtr.Zero))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "WinUsb_ReadPipe failed");
            }

            if (transferred == 0) continue;

            if (transferred != ButtonEvent.PacketSize)
            {
                throw new InvalidDataException(
                    $"Expected {ButtonEvent.PacketSize} bytes, " +
                    $"received {transferred}.");
            }

            return ButtonEvent.Parse(packet);
        }
    }

    public IReadOnlyDictionary<byte, bool> Synchronize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _synchronized = false;

        WriteCommand(HostCommand.Sync());

        var baseline = new Dictionary<byte, bool>(ButtonCount);

        while (baseline.Count < ButtonCount)
        {
            var buttonEvent = ReadRawEvent();

            /*
             * Anything preceding our full synchronization baseline
             * belongs to the previous logical session.
             *
             * Throw it away.
             */
            if (buttonEvent.EventType != ButtonEventType.Sync) continue;

            baseline[buttonEvent.ButtonId] = buttonEvent.State;
        }

        _synchronized = true;

        return baseline;
    }

    private void WriteCommand(HostCommand command)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var packet = command.ToPacket();

        if (!NativeMethods.WinUsb_WritePipe(
                _winUsbHandle,
                ButtonOutPipe,
                packet,
                (uint)packet.Length,
                out var transferred,
                IntPtr.Zero))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "WinUsb_WritePipe failed");
        }

        if (transferred != packet.Length)
        {
            throw new IOException(
                $"Expected to write {packet.Length} bytes, " +
                $"but WinUSB wrote {transferred}.");
        }
    }

    public ButtonEvent ReadEvent()
    {
        ObjectDisposedException.ThrowIf(
            _disposed,
            this);

        if (!_synchronized)
        {
            throw new InvalidOperationException(
                "Helpdesk Bell device has not been synchronized.");
        }

        while (true)
        {
            var buttonEvent =
                ReadRawEvent();

            if (
                buttonEvent.EventType ==
                ButtonEventType.Sync)
            {
                continue;
            }

            return buttonEvent;
        }
    }

    private static string GetDevicePath(
        IntPtr infoSet,
        NativeMethods.SP_DEVICE_INTERFACE_DATA interfaceData)
    {
        NativeMethods.SetupDiGetDeviceInterfaceDetail(
            infoSet,
            ref interfaceData,
            IntPtr.Zero,
            0,
            out var requiredSize,
            IntPtr.Zero);

        var buffer = Marshal.AllocHGlobal((int)requiredSize);
        try
        {
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);

            if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(
                    infoSet,
                    ref interfaceData,
                    buffer,
                    requiredSize,
                    out _,
                    IntPtr.Zero))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "SetupDiGetDeviceInterfaceDetail failed");
            }

            const int devicePathOffset = 4;
            return Marshal.PtrToStringUni(IntPtr.Add(buffer, devicePathOffset))
                   ?? throw new InvalidOperationException(
                       "Windows returned an empty device path.");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string CreateDeviceId(string devicePath)
    {
        var normalized = devicePath.Trim().ToUpperInvariant();
        var bytes = Encoding.UTF8.GetBytes(normalized);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash.AsSpan(0, 16));
    }

    private static void ValidateButtonId(byte buttonId)
    {
        if (buttonId is < 1 or > ButtonCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(buttonId),
                buttonId,
                $"Button ID must be between 1 and {ButtonCount}.");
        }
    }

    public void SetIndicatorState(byte buttonId, IndicatorState state)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_synchronized)
        {
            throw new InvalidOperationException(
                "Helpdesk Bell device has not been synchronized.");
        }

        ValidateButtonId(buttonId);

        WriteCommand(HostCommand.SetIndicator(buttonId, state));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_winUsbHandle != IntPtr.Zero)
        {
            NativeMethods.WinUsb_Free(_winUsbHandle);
            _winUsbHandle = IntPtr.Zero;
        }

        _deviceHandle.Dispose();
    }
}
