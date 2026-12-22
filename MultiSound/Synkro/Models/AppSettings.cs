namespace Synkro.Models;

public enum CloseBehavior
{
    Ask = 0,
    MinimizeToTray = 1,
    Exit = 2
}

public class AppSettings
{
    public CloseBehavior CloseBehavior { get; set; } = CloseBehavior.Ask;
    public bool AutoStartPlayback { get; set; }
    public bool VolumeSyncEnabled { get; set; }

    /// <summary>Null means "follow the system default device".</summary>
    public string? CaptureDeviceId { get; set; }
    /// <summary>Shown while the device is unplugged.</summary>
    public string? CaptureDeviceName { get; set; }

    public List<OutputSlotSettings> OutputSlots { get; set; } = new();
}

public class OutputSlotSettings
{
    public string DeviceId { get; set; } = string.Empty;
    /// <summary>Shown while the device is unplugged.</summary>
    public string? DeviceName { get; set; }
    public float Volume { get; set; } = 1.0f;
    public bool IsMuted { get; set; }
    public int FineTuneMs { get; set; }
    public int ChannelMode { get; set; }
}
