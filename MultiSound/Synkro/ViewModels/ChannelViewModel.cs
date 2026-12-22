using System.Collections.ObjectModel;
using System.Windows.Input;
using Synkro.Core;
using Synkro.Models;

namespace Synkro.ViewModels;

/// <summary>
/// One output card. Holds the user's settings itself, so they survive the device being
/// switched, unplugged or restarted; the audio channel is just the current playback instance.
/// </summary>
public class ChannelViewModel : ObservableObject
{
    private const int MaxFineTuneMs = 300;
    private const int FineTuneStepMs = 5;
    private const float VolumeStep = 0.05f;
    private const int MaxRetries = 5;

    private readonly MainViewModel _owner;
    private AudioOutputChannel? _channel;
    private DeviceInfo _device;
    private float _volume;
    private bool _isMuted;
    private int _fineTuneMs;
    private ChannelMode _channelMode;
    private float _systemGain = 1f;
    private bool _allowEndpointBoost = true;
    private double _level;
    private int _retries;

    public ChannelViewModel(MainViewModel owner, DeviceInfo device, OutputSlotSettings settings)
    {
        _owner = owner;
        _device = device;
        _volume = float.IsFinite(settings.Volume) ? Math.Clamp(settings.Volume, 0f, VolumeScale.MaxVolume) : 1f;
        _isMuted = settings.IsMuted;
        _fineTuneMs = Math.Clamp(settings.FineTuneMs, -MaxFineTuneMs, MaxFineTuneMs);
        _channelMode = Enum.IsDefined((ChannelMode)settings.ChannelMode)
            ? (ChannelMode)settings.ChannelMode
            : ChannelMode.Stereo;

        RemoveCommand = new RelayCommand(() => _owner.RemoveSlot(this));
        VolumeDownCommand = new RelayCommand(() => Volume -= VolumeStep);
        VolumeUpCommand = new RelayCommand(() => Volume += VolumeStep);
        ResetVolumeCommand = new RelayCommand(() => Volume = 1f);
        TuneDownCommand = new RelayCommand(() => FineTuneMs -= FineTuneStepMs);
        TuneUpCommand = new RelayCommand(() => FineTuneMs += FineTuneStepMs);
        ResetTuneCommand = new RelayCommand(() => FineTuneMs = 0);
    }

    public ICommand RemoveCommand { get; }
    public ICommand VolumeDownCommand { get; }
    public ICommand VolumeUpCommand { get; }
    public ICommand ResetVolumeCommand { get; }
    public ICommand TuneDownCommand { get; }
    public ICommand TuneUpCommand { get; }
    public ICommand ResetTuneCommand { get; }

    public ObservableCollection<DeviceInfo> AvailableDevices => _owner.AvailableDevices;

    public DeviceInfo SelectedDevice
    {
        get => _device;
        set
        {
            // The ComboBox pushes null when its item disappears
            if (value == null || value == _device) return;

            if (_owner.IsDeviceInUse(value.Id))
            {
                _owner.ShowNotice($"Already added: {value.FriendlyName}");
                _owner.Post(() => OnPropertyChanged(nameof(SelectedDevice))); // revert the ComboBox
                return;
            }

            _device = value;
            OnPropertyChanged();
            _owner.OnSlotDeviceChanged(this);
        }
    }

    public string DeviceId => _device.Id;

    public float Volume
    {
        get => _volume;
        set
        {
            value = MathF.Round(Math.Clamp(value, 0f, VolumeScale.MaxVolume), 2);
            if (!SetProperty(ref _volume, value)) return;
            if (_channel != null) _channel.Volume = value;
            OnPropertyChanged(nameof(SliderPosition));
            _owner.SaveSettings();
        }
    }

    /// <summary>Slider travel 0..1; see <see cref="VolumeScale"/>.</summary>
    public double SliderPosition
    {
        get => VolumeScale.ToSlider(_volume);
        set => Volume = VolumeScale.FromSlider(value);
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (!SetProperty(ref _isMuted, value)) return;
            if (_channel != null) _channel.IsMuted = value;
            _owner.SaveSettings();
        }
    }

    public int FineTuneMs
    {
        get => _fineTuneMs;
        set
        {
            value = Math.Clamp(value, -MaxFineTuneMs, MaxFineTuneMs);
            if (!SetProperty(ref _fineTuneMs, value)) return;
            if (_channel != null) _channel.FineTuneMs = value;
            _owner.OnFineTuneChanged();
            _owner.SaveSettings();
        }
    }

    /// <summary>Total delay in effect: automatic compensation plus fine-tune.</summary>
    public int DelayMs => _channel is { IsSource: false } ? _channel.DelayMs : 0;

    public bool IsBluetooth => _channel?.IsBluetooth ?? false;

    public ChannelMode ChannelMode
    {
        get => _channelMode;
        private set
        {
            if (!SetProperty(ref _channelMode, value)) return;
            if (_channel != null) _channel.ChannelMode = value;
            OnPropertyChanged(nameof(IsStereo));
            OnPropertyChanged(nameof(IsLeft));
            OnPropertyChanged(nameof(IsRight));
            _owner.SaveSettings();
        }
    }

    public bool IsStereo { get => _channelMode == ChannelMode.Stereo; set { if (value) ChannelMode = ChannelMode.Stereo; } }
    public bool IsLeft { get => _channelMode == ChannelMode.Left; set { if (value) ChannelMode = ChannelMode.Left; } }
    public bool IsRight { get => _channelMode == ChannelMode.Right; set { if (value) ChannelMode = ChannelMode.Right; } }

    /// <summary>Level meter, 0..1.</summary>
    public double Level { get => _level; private set => SetProperty(ref _level, value); }

    public string ErrorMessage => _channel?.ErrorMessage ?? string.Empty;

    /// <summary>Explains an output that is silent for an expected reason.</summary>
    public string InfoMessage
    {
        get
        {
            if (_channel == null) return "Disconnected. It will resume when the device is back.";
            if (_channel.IsSource) return "This is the current source, so it already plays the audio itself.";
            return string.Empty;
        }
    }

    public bool NeedsRetry => _channel != null && ErrorMessage.Length > 0 && _retries < MaxRetries;

    /// <summary>(Re)creates the audio channel for the selected device, if it is plugged in.</summary>
    public void Attach()
    {
        Detach();

        var device = _owner.GetActiveOutput(_device.Id);
        if (device != null)
        {
            var channel = new AudioOutputChannel(device)
            {
                Volume = _volume,
                IsMuted = _isMuted,
                FineTuneMs = _fineTuneMs,
                ChannelMode = _channelMode,
                SystemGain = _systemGain,
                AllowEndpointBoost = _allowEndpointBoost
            };
            channel.Failed += OnChannelFailed;
            _channel = channel;
            _owner.Router.AddChannel(channel);
        }

        RefreshStatus();
    }

    public void Detach()
    {
        if (_channel == null) return;
        _channel.Failed -= OnChannelFailed;
        _owner.Router.RemoveChannel(_channel);
        _channel = null;
        Level = 0;
        RefreshStatus();
    }

    private void OnChannelFailed(object? sender, EventArgs e)
    {
        RefreshStatus();
        _owner.ScheduleRecovery();
    }

    public void Retry()
    {
        _retries++;
        Attach();
        if (ErrorMessage.Length == 0) _retries = 0;
    }

    public void ResetRetries() => _retries = 0;

    public void SetSystemVolume(float gain, bool allowEndpointBoost)
    {
        _systemGain = gain;
        _allowEndpointBoost = allowEndpointBoost;
        if (_channel == null) return;
        _channel.SystemGain = gain;
        _channel.AllowEndpointBoost = allowEndpointBoost;
    }

    public void UpdateLevel()
    {
        double peak = _channel?.TakePeak() ?? 0;
        // Square root gives quiet passages a visible reading; decay makes peaks readable
        double level = Math.Max(Math.Sqrt(peak), _level * 0.8);
        Level = level < 0.01 ? 0 : level;
    }

    public void ClearLevel() => Level = 0;

    public void RefreshStatus()
    {
        OnPropertyChanged(nameof(DelayMs));
        OnPropertyChanged(nameof(IsBluetooth));
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(InfoMessage));
    }

    public OutputSlotSettings ToSettings() => new()
    {
        DeviceId = _device.Id,
        DeviceName = _device.FriendlyName,
        Volume = _volume,
        IsMuted = _isMuted,
        FineTuneMs = _fineTuneMs,
        ChannelMode = (int)_channelMode
    };
}
