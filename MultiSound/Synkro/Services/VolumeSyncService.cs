using NAudio.CoreAudioApi;

namespace Synkro.Services;

/// <summary>
/// Follows the volume and mute state of the default output device. Uses change notifications,
/// plus slow polling for virtual devices (e.g. VB-Audio) that do not send them.
/// </summary>
public class VolumeSyncService : IDisposable
{
    private const int PollIntervalMs = 250;
    private const float ChangeThreshold = 0.001f;

    private readonly object _lock = new();
    private MMDevice? _device;
    private AudioEndpointVolume? _endpointVolume;
    private Timer? _pollTimer;
    private float _level = 1f;

    /// <summary>System volume 0..1, or 0 while muted.</summary>
    public float Level { get { lock (_lock) return _level; } }

    /// <summary>The device being followed; null when stopped.</summary>
    public string? DeviceId { get; private set; }

    /// <summary>Raised on a background thread.</summary>
    public event Action? LevelChanged;

    public void Start()
    {
        Stop();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var endpoint = device.AudioEndpointVolume;
            lock (_lock)
            {
                _device = device;
                _endpointVolume = endpoint;
                _level = ReadLevel(endpoint);
            }
            DeviceId = device.ID;
            endpoint.OnVolumeNotification += OnVolumeNotification;
            _pollTimer = new Timer(_ => Poll(), null, PollIntervalMs, PollIntervalMs);
        }
        catch
        {
            Stop(); // no default device: outputs play at their own volume
        }
    }

    public void Stop()
    {
        _pollTimer?.Dispose();
        _pollTimer = null;
        DeviceId = null;

        MMDevice? device;
        AudioEndpointVolume? endpoint;
        lock (_lock)
        {
            device = _device;
            endpoint = _endpointVolume;
            _device = null;
            _endpointVolume = null;
            _level = 1f;
        }

        try
        {
            if (endpoint != null) endpoint.OnVolumeNotification -= OnVolumeNotification;
            device?.Dispose();
        }
        catch { }
    }

    private static float ReadLevel(AudioEndpointVolume endpoint)
        => endpoint.Mute ? 0f : endpoint.MasterVolumeLevelScalar;

    private void OnVolumeNotification(AudioVolumeNotificationData data)
        => SetLevel(data.Muted ? 0f : data.MasterVolume);

    private void Poll()
    {
        AudioEndpointVolume? endpoint;
        lock (_lock) endpoint = _endpointVolume;
        if (endpoint == null) return;
        try { SetLevel(ReadLevel(endpoint)); } catch { }
    }

    private void SetLevel(float level)
    {
        lock (_lock)
        {
            if (_endpointVolume == null || Math.Abs(level - _level) < ChangeThreshold) return;
            _level = level;
        }
        LevelChanged?.Invoke();
    }

    public void Dispose() => Stop();
}
