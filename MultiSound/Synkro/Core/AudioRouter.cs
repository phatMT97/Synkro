using NAudio.Wave;

namespace Synkro.Core;

/// <summary>Fans captured audio out to every output channel and keeps their delays aligned.</summary>
public class AudioRouter : IDisposable
{
    private readonly AudioCaptureEngine _captureEngine;
    private readonly List<AudioOutputChannel> _channels = new();
    private readonly object _lock = new();
    // Read by the capture thread without locking
    private volatile AudioOutputChannel[] _snapshot = Array.Empty<AudioOutputChannel>();

    private WaveFormat? _format; // non-null while running
    private string? _sourceDeviceId;
    private int _sourceLatencyMs;

    public AudioRouter(AudioCaptureEngine captureEngine)
    {
        _captureEngine = captureEngine;
        _captureEngine.DataAvailable += OnCaptureDataAvailable;
    }

    /// <param name="sourceDeviceId">Outputs on this device are not played: loopback would capture
    /// them again and build up an echo, and the source already plays the audio itself.</param>
    /// <param name="sourceLatencyMs">Native latency of the source, so outputs can wait for it.</param>
    public void Start(WaveFormat format, string? sourceDeviceId, int sourceLatencyMs)
    {
        lock (_lock)
        {
            _format = format;
            _sourceDeviceId = sourceDeviceId;
            _sourceLatencyMs = sourceLatencyMs;

            foreach (var channel in _channels)
                StartChannel(channel);
            ApplyAutoDelay();
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _format = null;
            _sourceDeviceId = null;
            foreach (var channel in _channels)
            {
                channel.Stop();
                channel.IsSource = false;
            }
        }
    }

    /// <summary>Adds a channel and, when routing is running, starts it right away.</summary>
    public void AddChannel(AudioOutputChannel channel)
    {
        lock (_lock)
        {
            _channels.Add(channel);
            if (_format != null) StartChannel(channel);
            ApplyAutoDelay();
            _snapshot = _channels.ToArray();
        }
    }

    /// <summary>Removes and disposes a channel.</summary>
    public void RemoveChannel(AudioOutputChannel channel)
    {
        lock (_lock)
        {
            if (!_channels.Remove(channel)) return;
            _snapshot = _channels.ToArray();
            ApplyAutoDelay();
        }
        channel.Dispose();
    }

    private void StartChannel(AudioOutputChannel channel)
    {
        channel.IsSource = channel.DeviceId == _sourceDeviceId;
        if (channel.IsSource)
        {
            channel.Stop();
            return;
        }
        channel.Initialize(_format!);
        channel.Start();
    }

    public void ApplyAutoDelay()
    {
        lock (_lock)
        {
            var outputs = _channels.Where(c => !c.IsSource).ToList();
            var delays = DelayCalculator.Compute(
                outputs.Select(c => new OutputTiming(c.EstimatedLatencyMs, c.FineTuneMs)).ToList(),
                _format != null ? _sourceLatencyMs : 0);

            for (int i = 0; i < outputs.Count; i++)
                outputs[i].DelayMs = delays[i];
        }
    }

    private void OnCaptureDataAvailable(float[] samples, int count)
    {
        foreach (var channel in _snapshot)
        {
            if (channel.IsPlaying)
                channel.WriteSamples(samples, count);
        }
    }

    public void Dispose()
    {
        _captureEngine.DataAvailable -= OnCaptureDataAvailable;
        lock (_lock)
        {
            _format = null;
            foreach (var channel in _channels)
                channel.Dispose();
            _channels.Clear();
            _snapshot = Array.Empty<AudioOutputChannel>();
        }
    }
}
