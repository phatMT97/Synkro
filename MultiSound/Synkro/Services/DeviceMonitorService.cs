using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Synkro.Models;

namespace Synkro.Services;

/// <summary>
/// Lists render devices and reports changes. The events are raised on a Windows audio thread;
/// handlers must return quickly and must not wait for the UI thread.
/// </summary>
public class DeviceMonitorService : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator;

    /// <summary>A device (render or capture) was plugged in, unplugged, enabled or disabled.</summary>
    public event Action<string>? DeviceChanged;
    public event Action<string?>? DefaultDeviceChanged;

    public DeviceMonitorService()
    {
        _enumerator = new MMDeviceEnumerator();
        _enumerator.RegisterEndpointNotificationCallback(this);
    }

    public List<DeviceInfo> GetOutputDevices()
    {
        var devices = new List<DeviceInfo>();
        foreach (var device in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                // A device can vanish or have a broken driver; that must not hide the others
                try { devices.Add(new DeviceInfo { Id = device.ID, FriendlyName = device.FriendlyName }); }
                catch { }
            }
        }
        return devices;
    }

    /// <summary>Returns the device if it is a render device that is currently usable.</summary>
    public MMDevice? GetActiveOutput(string id)
    {
        try
        {
            var device = _enumerator.GetDevice(id);
            if (device.DataFlow == DataFlow.Render && device.State == DeviceState.Active)
                return device;
            device.Dispose();
        }
        catch { }
        return null;
    }

    public string? GetDefaultOutputId()
    {
        try
        {
            using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.ID;
        }
        catch
        {
            return null;
        }
    }

    // IMMNotificationClient
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => DeviceChanged?.Invoke(deviceId);
    public void OnDeviceAdded(string pwstrDeviceId) => DeviceChanged?.Invoke(pwstrDeviceId);
    public void OnDeviceRemoved(string deviceId) => DeviceChanged?.Invoke(deviceId);
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string? defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia)
            DefaultDeviceChanged?.Invoke(defaultDeviceId);
    }

    public void Dispose()
    {
        try
        {
            _enumerator.UnregisterEndpointNotificationCallback(this);
            _enumerator.Dispose();
        }
        catch { }
    }
}
