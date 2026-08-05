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
        PluginLogger.Info($"AudioProcessor.SetSampleRate({sampleRate} Hz)");
        _filterLeft.SetSampleRate(sampleRate);
        _filterRight.SetSampleRate(sampleRate);
    }

    public void Prepare()
    {
        PluginLogger.Info("AudioProcessor.Prepare() -- filtros resetados");
        _filterLeft.Reset();
        _filterRight.Reset();
    }

    /// <summary>
    /// Processes a stereo audio buffer from separate input/output spans.
    /// Pass a default (empty) span for <paramref name="right"/> / <paramref name="outRight"/>
    /// to operate in mono mode.
    /// </summary>
    public void ProcessAudio(ReadOnlySpan<float> left,   ReadOnlySpan<float> right,
                             Span<float>         outLeft, Span<float>        outRight)
    {
        // --- Read shared state once at the top of the block (audio-thread safe) ---
        float mouth       = _params.MouthOpenness;  // 0.0 – 1.0
        float baseFreqHz  = _params.BaseFrequency;  // user-controlled minimum

        // Map mouth openness to centre frequency (linear interpolation)
        double centreHz = baseFreqHz + mouth * (MaxFrequency - baseFreqHz);

        _filterLeft.SetFrequency(centreHz);
        _filterRight.SetFrequency(centreHz);

        // --- Process left channel ---
        for (int i = 0; i < left.Length; i++)
        {
            double dry   = left[i];
            double wet   = _filterLeft.Process(dry);
            outLeft[i]   = (float)(dry * (1.0 - WetDryMix) + wet * WetDryMix);
        }

        // --- Process right channel (optional) ---
        if (!right.IsEmpty && !outRight.IsEmpty)
        {
            for (int i = 0; i < right.Length; i++)
            {
                double dry  = right[i];
                double wet  = _filterRight.Process(dry);
                outRight[i] = (float)(dry * (1.0 - WetDryMix) + wet * WetDryMix);
            }
        }
    }
}
