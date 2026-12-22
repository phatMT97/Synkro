using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Synkro.Core;

public enum ChannelMode
{
    Stereo = 0,
    Left = 1,
    Right = 2
}

/// <summary>One physical output: processes captured audio and plays it through WASAPI.</summary>
public class AudioOutputChannel : IDisposable
{
    private const int WiredLatencyEstimateMs = 10;
    private const int BluetoothLatencyEstimateMs = 180;

    /// <summary>
    /// A loopback source delivers nothing while no app is playing. After a gap this long the
    /// delay line holds the tail of the previous sound, which must not leak into the next one.
    /// </summary>
    private const int SourceGapMs = 250;

    // PKEY_Device_EnumeratorName
    private static readonly PropertyKey PKEY_EnumeratorName =
        new(new Guid("{A45C254E-DF1C-4EFD-8020-67D146A850E0}"), 24);

    private readonly MMDevice _device;
    private readonly object _writeLock = new();

    private WasapiOut? _output;
    private BufferedWaveProvider? _bufferedProvider;
    private DelayBuffer? _delayBuffer;
    private StreamingResampler? _resampler;
    private int _outputLatencyMs;
    private int _inputChannels;
    private int _outputChannels;

    // Reused by WriteSamples so the audio path does not allocate
    private float[] _stereoBuffer = Array.Empty<float>();
    private float[] _processBuffer = Array.Empty<float>();
    private byte[] _byteBuffer = Array.Empty<byte>();
    private byte[] _discardBuffer = Array.Empty<byte>();
    private GainCurve _lastCurve;
    private long _lastWriteTick;

    private volatile float _volume = 1.0f;
    private volatile float _systemGain = 1.0f;
    private volatile bool _isMuted;
    private volatile int _delayMs;
    private volatile ChannelMode _channelMode;
    private volatile float _peak;

    // Raises the device's own volume while boosting above 100%
    private readonly AudioEndpointVolume? _endpointVolume;
    private float? _originalEndpointVolume;
    private float _boostedEndpointVolume;
    private bool _allowEndpointBoost = true;

    public string DeviceId { get; }
    public bool IsBluetooth { get; }
    public int EstimatedLatencyMs => LatencyFor(IsBluetooth);
    public string ErrorMessage { get; private set; } = string.Empty;
    public int FineTuneMs { get; set; }

    /// <summary>True when this device is the capture source and is therefore not played to.</summary>
    public bool IsSource { get; set; }

    public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;

    public ChannelMode ChannelMode { get => _channelMode; set => _channelMode = value; }
    public bool IsMuted { get => _isMuted; set => _isMuted = value; }

    /// <summary>Linear gain following the system volume, applied on top of <see cref="Volume"/>.</summary>
    public float SystemGain { get => _systemGain; set => _systemGain = Math.Clamp(value, 0f, 1f); }

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0.0f, VolumeScale.MaxVolume);
            UpdateEndpointBoost();
        }
    }

    /// <summary>
    /// Turned off when the app is following this very device's volume, since boosting it
    /// would feed back into the value being followed.
    /// </summary>
    public bool AllowEndpointBoost
    {
        get => _allowEndpointBoost;
        set
        {
            if (_allowEndpointBoost == value) return;
            _allowEndpointBoost = value;
            UpdateEndpointBoost();
        }
    }

    public int DelayMs
    {
        get => _delayMs;
        set
        {
            _delayMs = Math.Clamp(value, 0, DelayBuffer.MaxDelayMs);
            _delayBuffer?.UpdateDelay(_delayMs);
        }
    }

    /// <summary>Playback ended because of a device error.</summary>
    public event EventHandler? Failed;

    public AudioOutputChannel(MMDevice device)
    {
        _device = device;
        DeviceId = device.ID;
        IsBluetooth = IsBluetoothDevice(device);
        try { _endpointVolume = device.AudioEndpointVolume; } catch { }
    }

    public static int LatencyFor(bool isBluetooth)
        => isBluetooth ? BluetoothLatencyEstimateMs : WiredLatencyEstimateMs;

    public static bool IsBluetoothDevice(MMDevice device)
    {
        try
        {
            return device.Properties[PKEY_EnumeratorName]?.Value is string name
                   && name.Contains("BTH", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Returns the highest output level since the last call (0..1).</summary>
    public float TakePeak()
    {
        float peak = _peak;
        _peak = 0f;
        return peak;
    }

    public void Initialize(WaveFormat captureFormat)
    {
        lock (_writeLock)
        {
            ReleaseOutput();
            ErrorMessage = string.Empty;
            _inputChannels = captureFormat.Channels;
            _outputChannels = Math.Min(captureFormat.Channels, 2);

            string? error = null;
            foreach (int rate in CandidateRates(captureFormat.SampleRate))
            {
                var format = WaveFormat.CreateIeeeFloatWaveFormat(rate, _outputChannels);

                // Fastest mode first, then progressively more compatible ones
                error = TryInitOutput(format, eventSync: true, IsBluetooth ? 80 : 30);
                if (error != null) error = TryInitOutput(format, eventSync: false, IsBluetooth ? 100 : 40);
                if (error != null) error = TryInitOutput(format, eventSync: false, IsBluetooth ? 150 : 60);
                if (error != null) continue;

                _resampler = rate == captureFormat.SampleRate
                    ? null
                    : new StreamingResampler(captureFormat.SampleRate, rate, _outputChannels);
                _delayBuffer = new DelayBuffer(rate, _outputChannels, _delayMs);
                _lastCurve = default; // fade in from silence
                _lastWriteTick = 0;
                return;
            }

            ErrorMessage = error ?? "Cannot initialize output";
        }
    }

    private IEnumerable<int> CandidateRates(int captureRate)
    {
        var rates = new List<int> { captureRate };
        try
        {
            using var client = _device.AudioClient;
            rates.Add(client.MixFormat.SampleRate);
        }
        catch { }
        rates.Add(48000);
        rates.Add(44100);
        return rates.Distinct();
    }

    private string? TryInitOutput(WaveFormat format, bool eventSync, int latencyMs)
    {
        WasapiOut? output = null;
        try
        {
            var provider = new BufferedWaveProvider(format)
            {
                BufferDuration = TimeSpan.FromMilliseconds(500),
                DiscardOnBufferOverflow = true
            };
            output = new WasapiOut(_device, AudioClientShareMode.Shared, eventSync, latencyMs);
            output.Init(provider);
            output.PlaybackStopped += OnPlaybackStopped;

            _output = output;
            _bufferedProvider = provider;
            _outputLatencyMs = latencyMs;
            return null;
        }
        catch (Exception ex)
        {
            output?.Dispose();
            return ex.Message;
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception == null || !ReferenceEquals(sender, _output)) return;
        ErrorMessage = e.Exception.Message;
        Failed?.Invoke(this, EventArgs.Empty);
    }

    public void Start()
    {
        if (_output == null) return;
        try
        {
            _output.Play();
            UpdateEndpointBoost();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    /// <summary>Called on the capture thread. <paramref name="samples"/> is shared and not modified.</summary>
    public void WriteSamples(float[] samples, int count)
    {
        lock (_writeLock)
        {
            if (_bufferedProvider == null || _delayBuffer == null) return;

            long now = Environment.TickCount64;
            if (now - _lastWriteTick > SourceGapMs) _delayBuffer.Clear();
            _lastWriteTick = now;

            if (_inputChannels > 2)
            {
                EnsureSize(ref _stereoBuffer, count / _inputChannels * 2);
                count = Downmixer.ToStereo(samples, count, _inputChannels, _stereoBuffer);
                samples = _stereoBuffer;
            }

            if (_resampler != null)
            {
                count = _resampler.Process(samples, count);
                samples = _resampler.Output;
            }
            if (count == 0) return;

            EnsureSize(ref _processBuffer, count);
            EnsureSize(ref _byteBuffer, count * sizeof(float));
            var buffer = _processBuffer;

            var mode = _channelMode;
            if (mode != ChannelMode.Stereo && _outputChannels == 2)
            {
                int side = mode == ChannelMode.Left ? 0 : 1;
                for (int i = 0; i + 1 < count; i += 2)
                    buffer[i] = buffer[i + 1] = samples[i + side];
            }
            else
            {
                Array.Copy(samples, buffer, count);
            }

            // Volume comes after the delay so that slider moves are heard immediately
            _delayBuffer.Process(buffer, buffer, count);

            var curve = new GainCurve(_volume, _isMuted ? 0f : _systemGain);
            VolumeProcessor.ApplyRamp(buffer, buffer, count, _lastCurve, curve);
            _lastCurve = curve;

            float peak = 0f;
            for (int i = 0; i < count; i++)
            {
                float sample = Math.Clamp(buffer[i], -1f, 1f);
                buffer[i] = sample;
                peak = Math.Max(peak, Math.Abs(sample));
            }
            if (peak > _peak) _peak = peak;

            Buffer.BlockCopy(buffer, 0, _byteBuffer, 0, count * sizeof(float));
            TrimBacklog(_bufferedProvider, count);
            _bufferedProvider.AddSamples(_byteBuffer, 0, count * sizeof(float));
        }
    }

    /// <summary>
    /// Capture and playback run on different clocks, so the queue slowly grows on some devices.
    /// Once it exceeds the limit, drop the oldest audio to get back to the target latency.
    /// </summary>
    private void TrimBacklog(BufferedWaveProvider provider, int incomingSamples)
    {
        var format = provider.WaveFormat;
        int blockMs = incomingSamples * 1000 / (format.SampleRate * format.Channels);
        int targetMs = _outputLatencyMs + blockMs * 3 / 2;
        int maxMs = _outputLatencyMs + blockMs * 3;

        int buffered = provider.BufferedBytes;
        if (buffered <= (long)maxMs * format.AverageBytesPerSecond / 1000) return;

        int excess = buffered - (int)((long)targetMs * format.AverageBytesPerSecond / 1000);
        excess -= excess % format.BlockAlign;
        if (excess <= 0) return;

        EnsureSize(ref _discardBuffer, excess);
        provider.Read(_discardBuffer, 0, excess);
    }

    private static void EnsureSize<T>(ref T[] buffer, int size)
    {
        if (buffer.Length < size) buffer = new T[size];
    }

    public void Stop()
    {
        lock (_writeLock)
        {
            ReleaseOutput();
            ErrorMessage = string.Empty;
        }
    }

    /// <summary>Must be called under the write lock.</summary>
    private void ReleaseOutput()
    {
        RestoreEndpointVolume();
        var output = _output;
        _output = null;
        _bufferedProvider = null;
        _peak = 0f;
        if (output == null) return;

        output.PlaybackStopped -= OnPlaybackStopped;
        // Dispose joins the playback thread, so keep it off the UI thread
        Task.Run(() =>
        {
            try { output.Dispose(); } catch { }
        });
    }

    /// <summary>
    /// Above 100% the device's own volume is raised too: untouched at 100%, maximum at 500%.
    /// Only while playing, and the original value is put back afterwards.
    /// </summary>
    private void UpdateEndpointBoost()
    {
        if (_endpointVolume == null) return;
        if (_volume <= 1.0f || !_allowEndpointBoost || !IsPlaying)
        {
            RestoreEndpointVolume();
            return;
        }

        try
        {
            float original = _originalEndpointVolume ??= _endpointVolume.MasterVolumeLevelScalar;
            float amount = (_volume - 1.0f) / (VolumeScale.MaxVolume - 1.0f);
            _boostedEndpointVolume = original + (1.0f - original) * amount;
            _endpointVolume.MasterVolumeLevelScalar = _boostedEndpointVolume;
        }
        catch { }
    }

    private void RestoreEndpointVolume()
    {
        if (_endpointVolume == null || _originalEndpointVolume is not float original) return;
        _originalEndpointVolume = null;
        try
        {
            // Leave it alone if the user changed the device volume in the meantime
            if (Math.Abs(_endpointVolume.MasterVolumeLevelScalar - _boostedEndpointVolume) < 0.02f)
                _endpointVolume.MasterVolumeLevelScalar = original;
        }
        catch { }
    }

    public void Dispose()
    {
        Stop();
        try { _device.Dispose(); } catch { }
    }
}
