using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using Synkro.Core;
using Synkro.Models;
using Synkro.Services;

namespace Synkro.ViewModels;

public enum PlaybackStatus
{
    Stopped,
    Playing,
    /// <summary>The user wants playback, but the source is not available right now.</summary>
    Waiting
}

public class MainViewModel : ObservableObject, IDisposable
{
    private const string AutoSourceId = "__default__";

    private readonly AudioCaptureEngine _captureEngine = new();
    private readonly DeviceMonitorService _deviceMonitor = new();
    private readonly VolumeSyncService _volumeSync = new();
    private readonly StartupService _startup = new();
    private readonly SettingsService _settingsService;
    private readonly AppSettings _settings;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _recoveryTimer;
    private readonly DispatcherTimer _noticeTimer;
    private readonly DispatcherTimer _meterTimer;

    private DeviceInfo _selectedSource;
    private PlaybackStatus _status = PlaybackStatus.Stopped;
    private string _statusDetail = string.Empty;
    private string _notice = string.Empty;
    private bool _isWindowVisible;
    private bool _startWithWindows;
    private bool _disposed;

    public AudioRouter Router { get; }
    public ObservableCollection<ChannelViewModel> OutputSlots { get; } = new();
    public ObservableCollection<DeviceInfo> AvailableDevices { get; } = new();
    public ObservableCollection<DeviceInfo> CaptureDevices { get; } = new();

    public ICommand StartStopCommand { get; }
    public ICommand AddDeviceCommand { get; }

    public MainViewModel() : this(new SettingsService()) { }

    public MainViewModel(SettingsService settingsService)
    {
        _settingsService = settingsService;
        _settings = settingsService.Load();
        Router = new AudioRouter(_captureEngine);

        StartStopCommand = new RelayCommand(TogglePlayback);
        AddDeviceCommand = new RelayCommand(AddDevice);

        _saveTimer = CreateTimer(500, () => { _saveTimer!.Stop(); SaveNow(); });
        _recoveryTimer = CreateTimer(2000, Recover);
        _noticeTimer = CreateTimer(4000, () => { _noticeTimer!.Stop(); Notice = string.Empty; });
        _meterTimer = CreateTimer(50, () => { foreach (var slot in OutputSlots) slot.UpdateLevel(); });

        _startWithWindows = _startup.IsEnabled;

        foreach (var device in _deviceMonitor.GetOutputDevices())
            AvailableDevices.Add(device);

        var auto = new DeviceInfo { Id = AutoSourceId, FriendlyName = "Auto (system default)" };
        CaptureDevices.Add(auto);
        foreach (var device in AvailableDevices)
            CaptureDevices.Add(device);
        _selectedSource = _settings.CaptureDeviceId is string sourceId
            ? FindOrAddDevice(sourceId, _settings.CaptureDeviceName)
            : auto;

        foreach (var slotSettings in _settings.OutputSlots)
        {
            if (string.IsNullOrEmpty(slotSettings.DeviceId) || IsDeviceInUse(slotSettings.DeviceId)) continue;
            var device = FindOrAddDevice(slotSettings.DeviceId, slotSettings.DeviceName);
            OutputSlots.Add(new ChannelViewModel(this, device, slotSettings));
        }

        if (_settings.VolumeSyncEnabled) _volumeSync.Start();
        ApplySystemVolume();
        foreach (var slot in OutputSlots) slot.Attach();
        RefreshSlots();

        _captureEngine.Failed += (_, _) => Post(OnCaptureFailed);
        _deviceMonitor.DeviceChanged += id => Post(() => OnDeviceChanged(id));
        _deviceMonitor.DefaultDeviceChanged += _ => Post(OnDefaultDeviceChanged);
        _volumeSync.LevelChanged += () => Post(ApplySystemVolume);
    }

    private static DispatcherTimer CreateTimer(int intervalMs, Action tick)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(intervalMs) };
        timer.Tick += (_, _) => tick();
        return timer;
    }

    /// <summary>
    /// Queues work on the UI thread without waiting for it. Audio callbacks must never block on
    /// the UI thread, which may itself be waiting for them to finish.
    /// </summary>
    public void Post(Action action) => _dispatcher.BeginInvoke(() =>
    {
        if (!_disposed) action();
    });

    #region Status

    public PlaybackStatus Status
    {
        get => _status;
        private set
        {
            if (!SetProperty(ref _status, value)) return;
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(StartStopText));
            UpdateMeterTimer();
        }
    }

    /// <summary>True while playing or waiting for the source to come back.</summary>
    public bool IsRunning => _status != PlaybackStatus.Stopped;

    public string StartStopText => IsRunning ? "Stop" : "Start";

    public string StatusText => _notice.Length > 0 ? _notice : _status switch
    {
        PlaybackStatus.Playing => "Playing system audio",
        PlaybackStatus.Waiting => _statusDetail,
        _ => "Stopped"
    };

    private string Notice
    {
        set
        {
            _notice = value;
            OnPropertyChanged(nameof(HasNotice));
            OnPropertyChanged(nameof(StatusText));
        }
    }

    public bool HasNotice => _notice.Length > 0;

    /// <summary>Shows a short message in place of the status for a few seconds.</summary>
    public void ShowNotice(string message)
    {
        Notice = message;
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    private void SetStatus(PlaybackStatus status, string detail = "")
    {
        _statusDetail = detail;
        Status = status;
        OnPropertyChanged(nameof(StatusText));
    }

    /// <summary>The level meters only need updating while someone can see them.</summary>
    public bool IsWindowVisible
    {
        get => _isWindowVisible;
        set { _isWindowVisible = value; UpdateMeterTimer(); }
    }

    private void UpdateMeterTimer()
    {
        bool needed = _isWindowVisible && _status == PlaybackStatus.Playing;
        if (needed == _meterTimer.IsEnabled) return;
        if (needed)
        {
            _meterTimer.Start();
            return;
        }
        _meterTimer.Stop();
        foreach (var slot in OutputSlots) slot.ClearLevel();
    }

    #endregion

    #region Options

    public bool VolumeSyncEnabled
    {
        get => _settings.VolumeSyncEnabled;
        set
        {
            if (_settings.VolumeSyncEnabled == value) return;
            _settings.VolumeSyncEnabled = value;
            if (value) _volumeSync.Start(); else _volumeSync.Stop();
            ApplySystemVolume();
            OnPropertyChanged();
            SaveSettings();
        }
    }

    public string VolumeSyncText => VolumeSyncEnabled
        ? $"Follow system volume ({_volumeSync.Level:P0})"
        : "Follow system volume";

    public bool AutoStartPlayback
    {
        get => _settings.AutoStartPlayback;
        set
        {
            if (_settings.AutoStartPlayback == value) return;
            _settings.AutoStartPlayback = value;
            OnPropertyChanged();
            SaveSettings();
        }
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (_startWithWindows == value) return;
            try
            {
                _startup.SetEnabled(value);
                _startWithWindows = value;
            }
            catch (Exception ex)
            {
                ShowNotice($"Could not change startup setting: {ex.Message}");
            }
            OnPropertyChanged();
        }
    }

    public CloseBehavior CloseBehavior
    {
        get => _settings.CloseBehavior;
        set
        {
            if (_settings.CloseBehavior == value) return;
            _settings.CloseBehavior = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CloseAsks));
            OnPropertyChanged(nameof(CloseMinimizes));
            OnPropertyChanged(nameof(CloseExits));
            SaveSettings();
        }
    }

    public bool CloseAsks { get => CloseBehavior == CloseBehavior.Ask; set { if (value) CloseBehavior = CloseBehavior.Ask; } }
    public bool CloseMinimizes { get => CloseBehavior == CloseBehavior.MinimizeToTray; set { if (value) CloseBehavior = CloseBehavior.MinimizeToTray; } }
    public bool CloseExits { get => CloseBehavior == CloseBehavior.Exit; set { if (value) CloseBehavior = CloseBehavior.Exit; } }

    /// <summary>
    /// Scales every output by the system volume. The default device is left out because Windows
    /// already applies that volume to it.
    /// </summary>
    private void ApplySystemVolume()
    {
        float gain = VolumeSyncEnabled ? _volumeSync.Level : 1f;
        foreach (var slot in OutputSlots)
        {
            bool isFollowed = VolumeSyncEnabled && slot.DeviceId == _volumeSync.DeviceId;
            slot.SetSystemVolume(isFollowed ? 1f : gain, allowEndpointBoost: !isFollowed);
        }
        OnPropertyChanged(nameof(VolumeSyncText));
    }

    #endregion

    #region Devices

    public MMDevice? GetActiveOutput(string id) => _deviceMonitor.GetActiveOutput(id);

    public bool IsDeviceInUse(string deviceId) => OutputSlots.Any(s => s.DeviceId == deviceId);

    /// <summary>Finds a listed device, or lists it as disconnected so its settings are kept.</summary>
    private DeviceInfo FindOrAddDevice(string id, string? name)
    {
        var device = AvailableDevices.FirstOrDefault(d => d.Id == id);
        if (device == null)
        {
            device = new DeviceInfo { Id = id, FriendlyName = name ?? "Unknown device", IsActive = false };
            AvailableDevices.Add(device);
            CaptureDevices.Add(device);
        }
        return device;
    }

    /// <summary>Forgets unplugged devices that nothing refers to any more.</summary>
    private void PruneDevices()
    {
        var unused = AvailableDevices
            .Where(d => !d.IsActive && d != _selectedSource && !IsDeviceInUse(d.Id))
            .ToList();
        foreach (var device in unused)
        {
            AvailableDevices.Remove(device);
            CaptureDevices.Remove(device);
        }
    }

    public DeviceInfo SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (value == null || value == _selectedSource) return;
            _selectedSource = value;
            OnPropertyChanged();

            bool isAuto = value.Id == AutoSourceId;
            _settings.CaptureDeviceId = isAuto ? null : value.Id;
            _settings.CaptureDeviceName = isAuto ? null : value.FriendlyName;
            SaveSettings();

            if (IsRunning) StartPlayback();
            Post(PruneDevices);
        }
    }

    private void AddDevice()
    {
        // Prefer a device that is not the source, because that one will not be played to
        string? sourceId = _selectedSource.Id == AutoSourceId
            ? _deviceMonitor.GetDefaultOutputId()
            : _selectedSource.Id;
        var device = AvailableDevices
            .Where(d => d.IsActive && !IsDeviceInUse(d.Id))
            .OrderBy(d => d.Id == sourceId)
            .FirstOrDefault();

        if (device == null)
        {
            ShowNotice("All output devices are already added");
            return;
        }

        var slot = new ChannelViewModel(this, device, new OutputSlotSettings());
        OutputSlots.Add(slot);
        ApplySystemVolume();
        slot.Attach();
        AfterSlotsChanged();
    }

    public void RemoveSlot(ChannelViewModel slot)
    {
        OutputSlots.Remove(slot);
        slot.Detach();
        AfterSlotsChanged();
    }

    public void OnSlotDeviceChanged(ChannelViewModel slot)
    {
        ApplySystemVolume();
        slot.ResetRetries();
        slot.Attach();
        AfterSlotsChanged();
    }

    public void OnFineTuneChanged()
    {
        Router.ApplyAutoDelay();
        RefreshSlots();
    }

    private void AfterSlotsChanged()
    {
        RefreshSlots();
        ScheduleRecovery();
        SaveSettings();
        Post(PruneDevices);
    }

    /// <summary>Delays depend on all outputs together, so refresh every card.</summary>
    private void RefreshSlots()
    {
        foreach (var slot in OutputSlots) slot.RefreshStatus();
    }

    private void OnDeviceChanged(string deviceId)
    {
        using var mmDevice = _deviceMonitor.GetActiveOutput(deviceId);
        var device = AvailableDevices.FirstOrDefault(d => d.Id == deviceId);
        bool wasActive = device?.IsActive ?? false;
        bool isActive = mmDevice != null;
        if (wasActive == isActive) return;

        if (device == null)
        {
            string name;
            try { name = mmDevice!.FriendlyName; } catch { return; }
            device = new DeviceInfo { Id = deviceId, FriendlyName = name };
            AvailableDevices.Add(device);
            CaptureDevices.Add(device);
        }
        device.IsActive = isActive;

        var slot = OutputSlots.FirstOrDefault(s => s.DeviceId == deviceId);
        if (slot != null)
        {
            slot.ResetRetries();
            if (isActive) slot.Attach(); else slot.Detach();
            RefreshSlots();
            ScheduleRecovery();
        }

        if (IsRunning && device == _selectedSource) StartPlayback();
        PruneDevices();
    }

    private void OnDefaultDeviceChanged()
    {
        if (VolumeSyncEnabled)
        {
            _volumeSync.Start();
            ApplySystemVolume();
        }

        // Windows can report the same change more than once; avoid needless gaps
        if (IsRunning && _selectedSource.Id == AutoSourceId
            && _deviceMonitor.GetDefaultOutputId() != _captureEngine.CaptureDeviceId)
            StartPlayback();
    }

    #endregion

    #region Playback

    private void TogglePlayback()
    {
        if (IsRunning) StopPlayback();
        else if (OutputSlots.Count == 0) ShowNotice("Add an output device first");
        else StartPlayback();
    }

    public void StartPlayback()
    {
        StopEngines();
        foreach (var slot in OutputSlots) slot.ResetRetries();

        MMDevice? source = null;
        if (_selectedSource.Id != AutoSourceId)
        {
            source = _deviceMonitor.GetActiveOutput(_selectedSource.Id);
            if (source == null)
            {
                // OnDeviceChanged starts playback once the device is back
                SetStatus(PlaybackStatus.Waiting, $"Waiting for {_selectedSource.FriendlyName}");
                RefreshSlots();
                return;
            }
        }

        try
        {
            _captureEngine.Start(source);
            string sourceId = _captureEngine.CaptureDeviceId!;
            using var device = _deviceMonitor.GetActiveOutput(sourceId);
            bool isBluetooth = device != null && AudioOutputChannel.IsBluetoothDevice(device);
            Router.Start(_captureEngine.WaveFormat!, sourceId, AudioOutputChannel.LatencyFor(isBluetooth));
            SetStatus(PlaybackStatus.Playing);
        }
        catch (Exception ex)
        {
            StopEngines();
            SetStatus(PlaybackStatus.Waiting, $"Source unavailable, retrying ({ex.Message})");
        }

        RefreshSlots();
        ScheduleRecovery();
    }

    public void StopPlayback()
    {
        StopEngines();
        _recoveryTimer.Stop();
        SetStatus(PlaybackStatus.Stopped);
        RefreshSlots();
    }

    private void StopEngines()
    {
        _captureEngine.Stop();
        Router.Stop();
    }

    private void OnCaptureFailed()
    {
        if (!IsRunning) return;
        StopEngines();
        SetStatus(PlaybackStatus.Waiting, "Source lost, reconnecting");
        RefreshSlots();
        ScheduleRecovery();
    }

    private bool SourceNeedsRetry => _status == PlaybackStatus.Waiting && _selectedSource.IsActive;

    /// <summary>Starts periodic retries if the source or any output has failed.</summary>
    public void ScheduleRecovery()
    {
        if (IsRunning && (SourceNeedsRetry || OutputSlots.Any(s => s.NeedsRetry)))
            _recoveryTimer.Start();
    }

    private void Recover()
    {
        _recoveryTimer.Stop();
        if (!IsRunning) return;

        if (SourceNeedsRetry)
        {
            StartPlayback();
        }
        else
        {
            foreach (var slot in OutputSlots.Where(s => s.NeedsRetry).ToList())
                slot.Retry();
            RefreshSlots();
        }
        ScheduleRecovery();
    }

    #endregion

    #region Settings

    /// <summary>Saves shortly after the last change, so dragging a slider writes the file once.</summary>
    public void SaveSettings()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        _settings.OutputSlots = OutputSlots.Select(s => s.ToSettings()).ToList();
        try { _settingsService.Save(_settings); } catch { }
    }

    #endregion

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _saveTimer.Stop();
        _recoveryTimer.Stop();
        _noticeTimer.Stop();
        _meterTimer.Stop();
        SaveNow();

        _volumeSync.Dispose();
        _captureEngine.Dispose();
        Router.Dispose();
        _deviceMonitor.Dispose();
    }
}
