using Microsoft.Win32;

namespace Synkro.Services;

/// <summary>Registers the app to start with Windows for the current user.</summary>
public class StartupService
{
    public const string MinimizedArgument = "--minimized";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Synkro";

    private static string Command => $"\"{Environment.ProcessPath}\" {MinimizedArgument}";

    public bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) != null;
            }
            catch
            {
                return false;
            }
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, Command);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>Synkro is a portable exe, so follow it when the user has moved it.</summary>
    public void RefreshPath()
    {
        try { if (IsEnabled) SetEnabled(true); } catch { }
    }
}
