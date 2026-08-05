using System;
using System.IO;
using System.Threading;
using DlibDotNet;
using FaceWah.Core;
using OpenCvSharp;
using Rect = OpenCvSharp.Rect;

namespace FaceWah.Vision;

/// <summary>
/// Captura webcam e usa Dlib 68-landmark face predictor para detectar
/// a abertura real da boca medindo o Mouth Aspect Ratio (MAR) pelos
/// pontos dos lábios internos (índices 60-67).
///
/// MAR = (||p62-p66|| + ||p63-p65||) / (2 * ||p60-p64||)
///   onde p60..p67 são os 8 landmarks do contorno interno da boca.
///   MAR ≈ 0.0 → boca fechada
///   MAR ≈ 0.5+ → boca bem aberta
/// </summary>
public sealed class WebcamCapture : IDisposable
{
    private readonly PluginParameters _params;
    private Thread?       _captureThread;
    private volatile bool _running;
    private bool          _disposed;

    public Action<Mat>? OnFrame { get; set; }

    public WebcamCapture(PluginParameters parameters)
    {
        _params = parameters;
    }

    public void Start()
    {
        if (_running) { PluginLogger.Info("WebcamCapture.Start() -- já rodando"); return; }
        PluginLogger.Info("WebcamCapture.Start()");
        _running = true;
        _captureThread = new Thread(CaptureLoop)
        {
            Name = "FaceWah-Capture", IsBackground = true
        };
        _captureThread.Start();
    }

    public void Stop()
    {
        if (!_running) { PluginLogger.Info("WebcamCapture.Stop() -- já parado"); return; }
        PluginLogger.Info("WebcamCapture.Stop()");
        _running = false;
        _captureThread?.Join(TimeSpan.FromSeconds(4));
        _captureThread = null;
        PluginLogger.Info("WebcamCapture parado");
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }

    // -----------------------------------------------------------------------

    private void CaptureLoop()
    {
        PluginLogger.Info("CaptureLoop iniciado");
        try   { OpenAndRun(); }
        catch (Exception ex) { PluginLogger.Error("CaptureLoop -- exceção fatal", ex); }
        finally { _running = false; PluginLogger.Info("CaptureLoop encerrado"); }
    }

    private void OpenAndRun()
    {
        string dllDir    = Path.GetDirectoryName(typeof(WebcamCapture).Assembly.Location)!;
        string faceDat   = Path.Combine(dllDir, "models", "shape_predictor_68_face_landmarks.dat");
        string faceCascXml = Path.Combine(dllDir, "cascades", "haarcascade_frontalface_default.xml");

        // ── valida arquivos necessários ──────────────────────────────────────
        if (!File.Exists(faceDat))
        {
            PluginLogger.Error($"Modelo dlib não encontrado: {faceDat}");
            return;
        }
        if (!File.Exists(faceCascXml))
        {
            PluginLogger.Error($"Cascade não encontrado: {faceCascXml}");
            return;
        }

        PluginLogger.Info("Carregando shape predictor dlib...");
        using var predictor    = ShapePredictor.Deserialize(faceDat);
        using var faceDetector = Dlib.GetFrontalFaceDetector();
        PluginLogger.Info("Dlib pronto");

        // OpenCV usado apenas para captura de frames
        VideoCapture? capture = TryOpenCamera(VideoCaptureAPIs.MSMF)
                             ?? TryOpenCamera(VideoCaptureAPIs.ANY);
        if (capture == null)
        {
            PluginLogger.Warning("Câmera não encontrada");
            _params.MouthOpenness = 0f;
            return;
        }

        using (capture)
        {
            PluginLogger.Info($"Câmera: {(int)capture.Get(VideoCaptureProperties.FrameWidth)}x" +
                              $"{(int)capture.Get(VideoCaptureProperties.FrameHeight)} @ " +
                              $"{capture.Get(VideoCaptureProperties.Fps):0.0} fps");

            float smoothed = 0f;
            const float alpha = 0.30f; // resposta rápida mas sem saltos

            using var frame = new Mat();
            using var gray  = new Mat();

            // Contador para só rodar Dlib a cada N frames (heavy)
            int frameCount = 0;
            float lastRaw  = 0f;

            while (_running)
            {
                try
                {
                    if (!capture.Read(frame) || frame.Empty())
                    { Thread.Sleep(33); continue; }

                    frameCount++;

                    // Dlib a cada 2 frames (~15 fps de detecção, suficiente para wah)
                    if (frameCount % 2 == 0)
                    {
                        Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);
                        lastRaw = ComputeMAR(gray, frame, faceDetector, predictor);
                    }

                    smoothed = alpha * lastRaw + (1f - alpha) * smoothed;
                    _params.MouthOpenness = smoothed;

                    OnFrame?.Invoke(frame.Clone());
                    Thread.Sleep(33);
                }
                catch (Exception ex) when (_running)
                {
                    PluginLogger.Error("Erro em frame", ex);
                    Thread.Sleep(100);
                }
            }
        }
    }

    // -----------------------------------------------------------------------
    // Cálculo do MAR via landmarks dlib
    // -----------------------------------------------------------------------

    /// <summary>
    /// Converte o Mat OpenCV para Array2D do Dlib, detecta a face mais próxima
    /// do centro, prediz os 68 landmarks e calcula o MAR pelos pontos 60–67
    /// (contorno interno da boca).
    ///
    ///         62   63
    ///    61         64
    ///         67   66
    ///    60         65   (índices dlib)
    ///
    /// MAR = (d(62,66) + d(63,65)) / (2 * d(60,64))
    /// </summary>
    private static float ComputeMAR(Mat gray, Mat colorFrame,
                                    FrontalFaceDetector detector,
                                    ShapePredictor predictor)
    {
        // Converte Mat OpenCV (grayscale) → Array2D<byte> do Dlib
        int h = gray.Rows, w = gray.Cols;
        using var dlibImg = new Array2D<byte>(h, w);

        unsafe
        {
            byte* src = (byte*)gray.DataPointer;
            for (int y = 0; y < h; y++)
            {
                var row = dlibImg[y];
                byte* srcRow = src + y * gray.Step();
                for (int x = 0; x < w; x++)
                    row[x] = srcRow[x];
            }
        }

        // Detecta faces
        var faces = detector.Operator(dlibImg);
        if (faces.Length == 0)
            return 0f;

        // Usa a face mais central (usuário deve estar na frente da câmera)
        var bestFace = CentralRect(faces, w, h);

        // Desenha retângulo da face no frame colorido
        Cv2.Rectangle(colorFrame,
            new Rect(bestFace.Left, bestFace.Top,
                     bestFace.Right - bestFace.Left,
                     bestFace.Bottom - bestFace.Top),
            new Scalar(80, 220, 80), 2);

        // Prediz 68 landmarks
        using var shape = predictor.Detect(dlibImg, bestFace);

        // Desenha todos os landmarks (pequenos pontos brancos)
        for (uint i = 0; i < shape.Parts; i++)
        {
            var pt = shape.GetPart(i);
            Cv2.Circle(colorFrame, new OpenCvSharp.Point(pt.X, pt.Y),
                       2, new Scalar(255, 255, 255), -1);
        }

        // Pontos internos da boca: 60–67
        // Destaca em vermelho
        for (uint i = 60; i <= 67; i++)
        {
            var pt = shape.GetPart(i);
            Cv2.Circle(colorFrame, new OpenCvSharp.Point(pt.X, pt.Y),
                       3, new Scalar(80, 80, 255), -1);
        }

        // Calcula MAR
        // Vertical: d(62,66) + d(63,65)
        // Horizontal: d(60,64)
        double vert1 = Dist(shape, 62, 66);
        double vert2 = Dist(shape, 63, 65);
        double horiz = Dist(shape, 60, 64);

        if (horiz < 1.0) return 0f;

        double mar = (vert1 + vert2) / (2.0 * horiz);

        // Desenha valor no frame
        Cv2.PutText(colorFrame,
            $"MAR: {mar:F2}",
            new OpenCvSharp.Point(bestFace.Left, bestFace.Top - 8),
            HersheyFonts.HersheySimplex, 0.55,
            new Scalar(80, 220, 255), 1);

        // MAR: ~0.0 = fechada, ~0.15 = levemente aberta, ~0.5+ = bem aberta
        const double marClosed = 0.05;
        const double marOpen   = 0.45;
        return (float)Math.Clamp((mar - marClosed) / (marOpen - marClosed), 0.0, 1.0);
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static DlibDotNet.Rectangle CentralRect(DlibDotNet.Rectangle[] rects, int w, int h)
    {
        double cx = w / 2.0, cy = h / 2.0;
        var best = rects[0];
        double bestDist = double.MaxValue;
        foreach (var r in rects)
        {
            double rx = (r.Left + r.Right)  / 2.0;
            double ry = (r.Top  + r.Bottom) / 2.0;
            double d  = (rx - cx) * (rx - cx) + (ry - cy) * (ry - cy);
            if (d < bestDist) { bestDist = d; best = r; }
        }
        return best;
    }

    private static double Dist(FullObjectDetection shape, uint a, uint b)
    {
        var pa = shape.GetPart(a);
        var pb = shape.GetPart(b);
        double dx = pa.X - pb.X, dy = pa.Y - pb.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static VideoCapture? TryOpenCamera(VideoCaptureAPIs api)
    {
        try
        {
            PluginLogger.Info($"Tentando câmera com API: {api}");
            var cap = new VideoCapture(0, api);
            if (cap.IsOpened()) { PluginLogger.Info($"Câmera OK ({api})"); return cap; }
            cap.Dispose(); return null;
        }
        catch (Exception ex)
        {
            PluginLogger.Warning($"TryOpenCamera({api}): {ex.Message}");
            return null;
        }
    }
}
