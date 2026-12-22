using Synkro.ViewModels;

namespace Synkro.Models;

/// <summary>An audio device as shown in the pickers. Stays listed while unplugged if it is in use.</summary>
public class DeviceInfo : ObservableObject
{
    private bool _isActive = true;

    public required string Id { get; init; }
    public required string FriendlyName { get; init; }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetProperty(ref _isActive, value))
                OnPropertyChanged(nameof(DisplayName));
        }
    }

    public string DisplayName => IsActive ? FriendlyName : $"{FriendlyName} (disconnected)";

    public override string ToString() => DisplayName;
}
