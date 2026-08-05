using System;
using System.Threading;
using System.Threading.Tasks;
using FaceWah.Core;
using OpenCvSharp;

namespace FaceWah.Vision;

/// <summary>
/// Runs a continuous webcam capture loop on a background <see cref="Task"/>.
/// Each captured frame is analysed for mouth openness (Mouth Aspect Ratio – MAR)
/// and the result is written to <see cref="PluginParameters.MouthOpenness"/>
/// using an <see cref="System.Threading.Interlocked"/> store so the audio thread
/// never has to wait for a lock.
///
/// The loop is intentionally on a <see cref="TaskCreationOptions.LongRunning"/>
/// background task so it gets its own OS thread and does not saturate the
/// ThreadPool used by async I/O.
/// </summary>
public sealed class WebcamCapture : IDisposable
{
    private readonly PluginParameters _params;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private bool _disposed;

    // -----------------------------------------------------------------------
    // MAR thresholds (mock – replace with real landmark distances once a
    // face-mesh model is integrated, e.g. dlib or MediaPipe via P/Invoke).
    // -----------------------------------------------------------------------
    private const double MarClosedThreshold = 0.15;
    private const double MarOpenThreshold   = 0.55;

    public WebcamCapture(PluginParameters parameters)
    {
        _params = parameters;
    }

    /// <summary>
    /// Starts the background capture loop.  Safe to call multiple times; a
    /// running loop is stopped before a new one is started.
    /// </summary>
    public void Start()
    {
        Stop();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loopTask = Task.Factory.StartNew(
            () => CaptureLoop(token),
            token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Stops the background loop and waits for it to finish cleanly.
    /// </summary>
    public void Stop()
    {
        _cts?.Cancel();
        try { _loopTask?.Wait(TimeSpan.FromSeconds(3)); } catch { /* ignore */ }
        _cts?.Dispose();
        _cts = null;
        _loopTask = null;
    }

    // -----------------------------------------------------------------------
    // Private helpers
    // -----------------------------------------------------------------------

    private void CaptureLoop(CancellationToken token)
    {
        using var capture = new VideoCapture(0, VideoCaptureAPIs.DSHOW);
        if (!capture.IsOpened())
        {
            // No webcam available – write a neutral value and exit gracefully.
            _params.MouthOpenness = 0f;
            return;
        }

        using var frame = new Mat();

        while (!token.IsCancellationRequested)
        {
            if (!capture.Read(frame) || frame.Empty())
            {
                Thread.Sleep(33); // ~30 fps back-off
                continue;
            }

            float mar = ComputeMouthAspectRatio(frame);
            float openness = NormaliseMarToOpenness(mar);
            _params.MouthOpenness = openness;   // Interlocked store (see PluginParameters)

            // Target ~30 fps; a real implementation would use the frame timestamp.
            Thread.Sleep(33);
        }
    }

    /// <summary>
    /// Computes the Mouth Aspect Ratio from a webcam frame.
    ///
    /// <b>Current implementation:</b> mock/placeholder that simulates a slow
    /// oscillation to verify the DSP responds correctly before a real face-mesh
    /// model is integrated.  Replace the body of this method with actual
    /// landmark detection (e.g. a dlib HOG + shape predictor or a MediaPipe
    /// face-mesh model).
    ///
    /// Real MAR formula (after Soukupová &amp; Čech, 2016):
    /// <code>
    ///   MAR = (||p2-p8|| + ||p3-p7|| + ||p4-p6||) / (2 * ||p1-p5||)
    /// </code>
    /// where p1..p8 are the eight mouth landmark points.
    /// </summary>
    private static float ComputeMouthAspectRatio(Mat _frame)
    {
        // --- MOCK: oscillate between 0.10 and 0.60 at ~0.5 Hz ---
        double t = Environment.TickCount64 / 1000.0;
        double mar = 0.35 + 0.25 * Math.Sin(2.0 * Math.PI * 0.5 * t);
        return (float)mar;
    }

    /// <summary>
    /// Maps a raw MAR value to a normalised [0, 1] openness value.
    /// </summary>
    private static float NormaliseMarToOpenness(float mar)
    {
        float range = MarOpenThreshold - MarClosedThreshold;
        return Math.Clamp((mar - (float)MarClosedThreshold) / (float)range, 0f, 1f);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }
}
