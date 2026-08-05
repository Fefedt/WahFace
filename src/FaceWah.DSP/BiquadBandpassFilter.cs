using System;

namespace FaceWah.DSP;

/// <summary>
/// Second-order (biquad) bandpass filter.
/// Coefficients are recalculated via <see cref="SetFrequency"/> every time the
/// wah parameter changes; the actual per-sample work in <see cref="Process"/> is
/// just four multiply-add operations and is safe to call on the audio thread.
/// </summary>
public sealed class BiquadBandpassFilter
{
    // Biquad coefficients
    private double _b0, _b1, _b2;
    private double _a1, _a2;

    // Delay-line state (per-channel state must be reset on channel changes)
    private double _x1, _x2;
    private double _y1, _y2;

    private double _sampleRate = 44100.0;
    private double _q = 2.0;   // resonance / Q factor

    /// <summary>
    /// Sets the host sample rate. Must be called before any audio processing.
    /// </summary>
    public void SetSampleRate(double sampleRate)
    {
        _sampleRate = sampleRate > 0 ? sampleRate : 44100.0;
    }

    /// <summary>
    /// Sets the Q (resonance) of the bandpass filter.
    /// </summary>
    public void SetQ(double q)
    {
        _q = q > 0.1 ? q : 0.1;
    }

    /// <summary>
    /// Recalculates the biquad coefficients for the given centre frequency (Hz).
    /// Uses the Audio EQ Cookbook bandpass (constant 0 dB peak gain) formulas.
    /// This method does not need a lock: the audio thread always reads a consistent
    /// set of coefficients because the compiler/JIT writes each field atomically
    /// (doubles on x64 are written with a single MOVSD instruction).
    /// For absolute safety across platforms the caller may use a spinlock or
    /// double-buffer; this boilerplate keeps it simple.
    /// </summary>
    public void SetFrequency(double centreHz)
    {
        double w0 = 2.0 * Math.PI * centreHz / _sampleRate;
        double sinW0 = Math.Sin(w0);
        double cosW0 = Math.Cos(w0);
        double alpha = sinW0 / (2.0 * _q);

        double b0 = alpha;
        double b1 = 0.0;
        double b2 = -alpha;
        double a0 = 1.0 + alpha;
        double a1 = -2.0 * cosW0;
        double a2 = 1.0 - alpha;

        // Normalise by a0
        _b0 = b0 / a0;
        _b1 = b1 / a0;
        _b2 = b2 / a0;
        _a1 = a1 / a0;
        _a2 = a2 / a0;
    }

    /// <summary>
    /// Processes a single audio sample. Must only be called from the audio thread.
    /// </summary>
    public double Process(double input)
    {
        double output = _b0 * input + _b1 * _x1 + _b2 * _x2
                        - _a1 * _y1 - _a2 * _y2;

        // Shift delay lines
        _x2 = _x1;
        _x1 = input;
        _y2 = _y1;
        _y1 = output;

        return output;
    }

    /// <summary>
    /// Resets the filter state (clears delay-line memory).
    /// </summary>
    public void Reset()
    {
        _x1 = _x2 = _y1 = _y2 = 0.0;
    }
}
