using System.Text.Json;
using Synkro.Models;
using Xunit;

namespace Synkro.Tests.Models;

public class AppSettingsTests
{
    [Fact]
    public void Defaults_AreReasonable()
    {
        var settings = new AppSettings();

        Assert.Equal(CloseBehavior.Ask, settings.CloseBehavior);
        Assert.False(settings.AutoStartPlayback);
        Assert.False(settings.VolumeSyncEnabled);
        Assert.Null(settings.CaptureDeviceId);
        Assert.Empty(settings.OutputSlots);
    }

    [Fact]
    public void ReadsSettingsWrittenByOlderVersions()
    {
        const string json = """
            {
              "MinimizeToTray": true,
              "CaptureDeviceId": "src",
              "OutputSlots": [ { "DeviceId": "a", "Volume": 1.5, "FineTuneMs": -20, "ChannelMode": 2 } ]
            }
            """;

        var settings = JsonSerializer.Deserialize<AppSettings>(json)!;

        Assert.Equal("src", settings.CaptureDeviceId);
        var slot = Assert.Single(settings.OutputSlots);
        Assert.Equal(1.5f, slot.Volume);
        Assert.Equal(-20, slot.FineTuneMs);
        Assert.Equal(2, slot.ChannelMode);
        Assert.False(slot.IsMuted);
    }
}
