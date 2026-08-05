using System.Threading;

namespace FaceWah.Core;

/// <summary>
/// Shared, thread-safe parameters passed between the Vision loop and the DSP loop.
/// All reads/writes use <see cref="Interlocked"/> so the audio thread is never blocked.
/// </summary>
public sealed class PluginParameters
{
    // Store the float as a bit-pattern in a long so Interlocked can operate on it.
    private long _mouthOpennessRaw;

    /// <summary>
    /// Mouth openness in the range [0.0, 1.0].
    /// 0.0 = fully closed, 1.0 = fully open.
    /// Safe to read/write from any thread without locks.
    /// </summary>
    public float MouthOpenness
    {
        get
        {
            long raw = Interlocked.Read(ref _mouthOpennessRaw);
            return BitConverter.Int32BitsToSingle((int)(raw & 0xFFFFFFFF));
        }
        set
        {
            float clamped = Math.Clamp(value, 0f, 1f);
            long raw = BitConverter.SingleToInt32Bits(clamped);
            Interlocked.Exchange(ref _mouthOpennessRaw, raw);
        }
    }

    // -----------------------------------------------------------------------
    // DSP-controlled parameters (written from the UI/host, read on audio thread)
    // -----------------------------------------------------------------------

    private long _baseFrequencyRaw;

    /// <summary>
    /// Base (minimum) wah frequency in Hz. Range: 200 – 1200 Hz.
    /// </summary>
    public float BaseFrequency
    {
        get
        {
            long raw = Interlocked.Read(ref _baseFrequencyRaw);
            return BitConverter.Int32BitsToSingle((int)(raw & 0xFFFFFFFF));
        }
        set
        {
            float clamped = Math.Clamp(value, 200f, 1200f);
            long raw = BitConverter.SingleToInt32Bits(clamped);
            Interlocked.Exchange(ref _baseFrequencyRaw, raw);
        }
    }

    // -----------------------------------------------------------------------
    // Recording flag (set from UI thread, read on audio thread)
    // -----------------------------------------------------------------------

    private int _isRecordingWah; // 0 = false, 1 = true

    /// <summary>
    /// When true the audio thread sends PerformEdit calls to the host
    /// so the wah automation is recorded into the track.
    /// </summary>
    public bool IsRecordingWah
    {
        get => Interlocked.CompareExchange(ref _isRecordingWah, 0, 0) == 1;
        set => Interlocked.Exchange(ref _isRecordingWah, value ? 1 : 0);
    }

    public PluginParameters()
    {
        MouthOpenness = 0f;
        BaseFrequency = 400f;
    }
}
