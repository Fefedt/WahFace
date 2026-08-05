using FaceWah.Core;

namespace FaceWah.DSP;

/// <summary>
/// Wah-Wah audio processor.  Reads <see cref="PluginParameters.MouthOpenness"/>
/// on every audio callback to map mouth position to a bandpass centre frequency,
/// then runs each sample through a <see cref="BiquadBandpassFilter"/>.
///
/// Thread safety: this class is only ever called from the audio thread.
/// <see cref="PluginParameters"/> properties use <see cref="System.Threading.Interlocked"/>
/// so the read below is always coherent with the Vision thread's write.
/// </summary>
public sealed class AudioProcessor
{
    private const double MinFrequency = 200.0;   // Hz – closed mouth
    private const double MaxFrequency = 3000.0;  // Hz – wide open mouth
    private const double WetDryMix    = 0.9;     // how much of the filtered signal to blend

    private readonly PluginParameters _params;
    private readonly BiquadBandpassFilter _filterLeft  = new();
    private readonly BiquadBandpassFilter _filterRight = new();

    public AudioProcessor(PluginParameters parameters)
    {
        _params = parameters;
    }

    /// <summary>
    /// Called once by the plugin when the host sample rate is known or changes.
    /// </summary>
    public void SetSampleRate(double sampleRate)
    {
        _filterLeft.SetSampleRate(sampleRate);
        _filterRight.SetSampleRate(sampleRate);
    }

    /// <summary>
    /// Called once by the plugin when the host activates the plugin (prepare).
    /// </summary>
    public void Prepare()
    {
        _filterLeft.Reset();
        _filterRight.Reset();
    }

    /// <summary>
    /// Processes a stereo audio buffer in place.
    /// <paramref name="left"/> and <paramref name="right"/> are the per-channel
    /// sample arrays provided by the host.  Either channel may be null/empty for
    /// mono operation – the method handles that gracefully.
    /// </summary>
    public void ProcessAudio(double[] left, double[]? right = null)
    {
        // --- Read shared state once at the top of the block (audio-thread safe) ---
        float mouth       = _params.MouthOpenness;  // 0.0 – 1.0
        float baseFreqHz  = _params.BaseFrequency;  // user-controlled minimum

        // Map mouth openness to centre frequency (linear interpolation)
        double centreHz = baseFreqHz + mouth * (MaxFrequency - baseFreqHz);

        // Recalculate coefficients only when the frequency changes meaningfully.
        // For simplicity we recalculate every block; a production plugin could
        // add a hysteresis check here to save CPU on idle frames.
        _filterLeft.SetFrequency(centreHz);
        _filterRight.SetFrequency(centreHz);

        // --- Process left channel ---
        for (int i = 0; i < left.Length; i++)
        {
            double dry     = left[i];
            double wet     = _filterLeft.Process(dry);
            left[i]        = dry * (1.0 - WetDryMix) + wet * WetDryMix;
        }

        // --- Process right channel (optional) ---
        if (right != null)
        {
            for (int i = 0; i < right.Length; i++)
            {
                double dry  = right[i];
                double wet  = _filterRight.Process(dry);
                right[i]    = dry * (1.0 - WetDryMix) + wet * WetDryMix;
            }
        }
    }
}
