using System.IO;
using System.Text.Json;
using Synkro.Models;

namespace Synkro.Services;

public class SettingsService
{
    private readonly string _filePath;
    private readonly object _writeLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public SettingsService(string directory)
    {
        _filePath = Path.Combine(directory, "settings.json");
    }

    public SettingsService()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Synkro"))
    {
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return new AppSettings();

            var json = File.ReadAllText(_filePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                           ?? new AppSettings();
            settings.OutputSlots ??= new();
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        lock (_writeLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            // Write to a temp file first so a crash cannot leave a half-written settings file
            var tempPath = _filePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _filePath, overwrite: true);
        }
    }
}
