using Synkro.Models;
using Synkro.Services;
using Xunit;

namespace Synkro.Tests.Services;

public class SettingsServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SettingsService _service;

    public SettingsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"multisound-test-{Guid.NewGuid()}");
        Directory.CreateDirectory(_tempDir);
        _service = new SettingsService(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void Load_NoFile_ReturnsDefaults()
    {
        var settings = _service.Load();

        Assert.NotNull(settings);
        Assert.Empty(settings.OutputSlots);
    }

    [Fact]
    public void SaveAndLoad_RoundTrip()
    {
        var settings = new AppSettings
        {
            CloseBehavior = CloseBehavior.Exit,
            VolumeSyncEnabled = true,
            OutputSlots = { new() { DeviceId = "id-1", DeviceName = "Speaker", Volume = 0.5f, IsMuted = true } }
        };

        _service.Save(settings);
        var loaded = _service.Load();

        Assert.Equal(CloseBehavior.Exit, loaded.CloseBehavior);
        Assert.True(loaded.VolumeSyncEnabled);
        var slot = Assert.Single(loaded.OutputSlots);
        Assert.Equal("Speaker", slot.DeviceName);
        Assert.Equal(0.5f, slot.Volume);
        Assert.True(slot.IsMuted);
    }

    [Fact]
    public void Load_CorruptedFile_ReturnsDefaults()
    {
        File.WriteAllText(Path.Combine(_tempDir, "settings.json"), "NOT JSON{{{");

        var settings = _service.Load();

        Assert.Empty(settings.OutputSlots);
    }

    [Fact]
    public void Load_NullSlots_ReturnsEmptyList()
    {
        File.WriteAllText(Path.Combine(_tempDir, "settings.json"), "{\"OutputSlots\": null}");

        Assert.Empty(_service.Load().OutputSlots);
    }
}
