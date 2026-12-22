using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Synkro.Core;

/// <summary>Receives a reused buffer; only the first <paramref name="count"/> samples are valid.</summary>
public delegate void SamplesHandler(float[] samples, int count);

public class AudioCaptureEngine : IDisposable
{
    /// <summary>
    /// NAudio's own loopback class polls its 100 ms buffer every 50 ms. Being woken by Windows
    /// instead delivers audio in ~10 ms blocks, which lowers latency while keeping the full
    /// buffer as headroom. (A smaller polled buffer drops audio when the CPU is busy.)
    /// </summary>
    private sealed class LoopbackCapture : WasapiCapture
    {
        private const int BufferMs = 100;

        public LoopbackCapture(MMDevice device) : base(device, useEventSync: true, BufferMs) { }

        protected override AudioClientStreamFlags GetAudioClientStreamFlags()
            => AudioClientStreamFlags.Loopback | base.GetAudioClientStreamFlags();
    }

    private readonly object _captureLock = new();
    private WasapiCapture? _capture;
    private float[] _sampleBuffer = Array.Empty<float>();

    public WaveFormat? WaveFormat { get; private set; }
    public string? CaptureDeviceId { get; private set; }

    public event SamplesHandler? DataAvailable;

    /// <summary>Capture ended because of a device error (unplugged, format changed...).</summary>
    public event EventHandler<Exception>? Failed;

    /// <param name="device">Device to capture, or null for the system default.</param>
    public void Start(MMDevice? device = null)
    {
        Stop();

        if (device == null)
        {
            using var enumerator = new MMDeviceEnumerator();
            device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }

        var capture = new LoopbackCapture(device);
        try
        {
            if (capture.WaveFormat.BitsPerSample != 32)
                throw new NotSupportedException($"Unsupported source format: {capture.WaveFormat}");

            capture.DataAvailable += OnDataAvailable;
            capture.RecordingStopped += OnRecordingStopped;

            lock (_captureLock)
            {
                _capture = capture;
                WaveFormat = capture.WaveFormat;
                CaptureDeviceId = device.ID;
            }
            capture.StartRecording();
        }
        catch
        {
            Stop();
            capture.Dispose();
            throw;
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded == 0) return;

        // Runs on the capture thread only
        int count = e.BytesRecorded / sizeof(float);
        if (_sampleBuffer.Length < count)
            _sampleBuffer = new float[count];

        Buffer.BlockCopy(e.Buffer, 0, _sampleBuffer, 0, count * sizeof(float));
        DataAvailable?.Invoke(_sampleBuffer, count);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception == null) return;
        lock (_captureLock)
        {
            if (!ReferenceEquals(sender, _capture)) return; // late event from a replaced capture
        }
        Failed?.Invoke(this, e.Exception);
    }

    public void Stop()
    {
        WasapiCapture? capture;
        lock (_captureLock)
        {
            capture = _capture;
            _capture = null;
            WaveFormat = null;
            CaptureDeviceId = null;
        }
        if (capture == null) return;

        capture.DataAvailable -= OnDataAvailable;
        capture.RecordingStopped -= OnRecordingStopped;

        // Dispose joins the capture thread, so keep it off the UI thread
        Task.Run(() =>
        {
            try { capture.Dispose(); } catch { }
        });
    }

    public void Dispose() => Stop();
}
