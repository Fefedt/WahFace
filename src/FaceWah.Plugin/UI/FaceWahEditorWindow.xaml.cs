using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FaceWah.Core;
using FaceWah.Vision;
using OpenCvSharp;
using WpfWindow = System.Windows.Window;

namespace FaceWah.Plugin.UI;

/// <summary>
/// Code-behind for the FaceWah editor window.
/// </summary>
public partial class FaceWahEditorWindow : WpfWindow
{
    private readonly PluginParameters _params;
    private readonly WebcamCapture    _webcam;
    private readonly FaceWahPlugin    _plugin;
    private readonly DispatcherTimer  _uiTimer;
    private bool _previewOn;

    public FaceWahEditorWindow(PluginParameters parameters, WebcamCapture webcam, FaceWahPlugin plugin)
    {
        _params = parameters;
        _webcam = webcam;
        _plugin = plugin;
        InitializeComponent();

        BaseFreqSlider.Value = _params.BaseFrequency;

        _uiTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _uiTimer.Tick += UiTimer_Tick;
        _uiTimer.Start();

        // Conecta preview após a janela estar completamente renderizada
        Loaded += (_, _) => AttachPreview();
    }

    /// <summary>
    /// Liga preview: conecta OnFrame e exibe o vídeo.
    /// A câmera já está rodando — isto só habilita a exibição.
    /// </summary>
    private void AttachPreview()
    {
        try
        {
            _webcam.OnFrame = OnFrameReceived;
            WebcamPlaceholder.Visibility   = Visibility.Collapsed;
            PreviewToggleButton.Content    = "⏹  Ocultar Preview";
            PreviewToggleButton.Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0x8B, 0xA8));
            _previewOn = true;
        }
        catch (Exception ex) { PluginLogger.Error("AttachPreview falhou", ex); }
    }

    /// <summary>
    /// Desliga preview: para de exibir frames na UI.
    /// NÃO desconecta OnFrame — câmera e detecção continuam.
    /// </summary>
    private void DetachPreview()
    {
        try
        {
            _previewOn = false;
            WebcamImage.Source             = null;
            WebcamPlaceholder.Visibility   = Visibility.Visible;
            PreviewToggleButton.Content    = "📷  Mostrar Preview";
            PreviewToggleButton.Foreground = new SolidColorBrush(Color.FromRgb(0xCD, 0xD6, 0xF4));
            // OnFrame permanece conectado para manter a detecção ativa;
            // OnFrameReceived descarta o frame se _previewOn == false.
        }
        catch (Exception ex) { PluginLogger.Error("DetachPreview falhou", ex); }
    }

    private void UiTimer_Tick(object? sender, EventArgs e)
    {
        try
        {
            float openness = _params.MouthOpenness;
            MouthProgress.Value = openness;
            MouthValue.Text     = $"{(int)(openness * 100)} %";

            bool recording = _params.IsRecordingWah;
            if (recording)
            {
                RecordWahButton.Background  = new SolidColorBrush(Color.FromRgb(0xF3, 0x8B, 0xA8));
                RecordWahButton.Foreground  = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x2E));
                RecordWahButton.Content     = "⏹  Parar Gravação";
                RecordStatusText.Text       = "🔴 Gravando...";
                RecordStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0x8B, 0xA8));
            }
            else
            {
                RecordWahButton.Background  = new SolidColorBrush(Color.FromRgb(0x31, 0x32, 0x44));
                RecordWahButton.Foreground  = new SolidColorBrush(Color.FromRgb(0xCD, 0xD6, 0xF4));
                RecordWahButton.Content     = "⏺  Gravar Wah";
                RecordStatusText.Text       = "Pronto para gravar";
                RecordStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x6C, 0x70, 0x86));
            }
        }
        catch { /* nunca lançar exceção no timer */ }
    }

    private void PreviewToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_previewOn) DetachPreview();
        else            AttachPreview();
    }

    private void RecordWahButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_params.IsRecordingWah)
                _plugin.StopWahRecording();
            else
                _plugin.StartWahRecording();
        }
        catch (Exception ex) { PluginLogger.Error("RecordWahButton_Click -- erro", ex); }
    }

    private void OnFrameReceived(Mat frame)
    {
        // Sempre chamado pela thread de captura.
        // Se preview estiver desligado, apenas descarta o frame (detecção continua).
        if (!_previewOn) { frame.Dispose(); return; }
        try
        {
            int width  = frame.Width;
            int height = frame.Height;
            int stride = width * 3; // BGR 24-bit

            // Garante que está em BGR 8-bit contínuo
            using var bgr = frame.Type() == MatType.CV_8UC3
                ? frame
                : frame.CvtColor(ColorConversionCodes.BGRA2BGR);

            byte[] buffer = new byte[stride * height];
            Marshal.Copy(bgr.Data, buffer, 0, buffer.Length);

            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (!_previewOn) return;
                    var bmp = BitmapSource.Create(
                        width, height, 96, 96,
                        PixelFormats.Bgr24, null,
                        buffer, stride);
                    bmp.Freeze();
                    WebcamImage.Source = bmp;
                }
                catch { /* UI pode estar fechando */ }
            }, DispatcherPriority.Render);
        }
        catch (Exception ex)
        {
            PluginLogger.Error("OnFrameReceived -- erro ao converter frame", ex);
        }
        finally
        {
            frame.Dispose();
        }
    }

    private void BaseFreqSlider_ValueChanged(object sender,
        RoutedPropertyChangedEventArgs<double> e)
    {
        // Guard: evento pode disparar durante InitializeComponent(),
        // antes de BaseFreqValue e _params estarem prontos.
        if (BaseFreqValue == null || _params == null) return;

        _params.BaseFrequency = (float)e.NewValue;
        BaseFreqValue.Text    = $"{(int)e.NewValue} Hz";
    }

    protected override void OnClosed(EventArgs e)
    {
        try { _uiTimer.Stop(); } catch { }
        // NÃO chama DetachPreview nem toca em OnFrame:
        // câmera e detecção continuam ativos no plugin mesmo com FX fechado.
        base.OnClosed(e);
    }
}
