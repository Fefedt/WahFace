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
    private readonly DispatcherTimer  _uiTimer;
    private bool _cameraOn;

    public FaceWahEditorWindow(PluginParameters parameters, WebcamCapture webcam)
    {
        _params = parameters;
        _webcam = webcam;
        InitializeComponent();

        BaseFreqSlider.Value = _params.BaseFrequency;

        _uiTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _uiTimer.Tick += UiTimer_Tick;
        _uiTimer.Start();
    }

    private void UiTimer_Tick(object? sender, EventArgs e)
    {
        float openness = _params.MouthOpenness;
        MouthProgress.Value = openness;
        MouthValue.Text     = $"{(int)(openness * 100)} %";
    }

    private void CameraToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_cameraOn)
        {
            _webcam.OnFrame = null;
            _webcam.Stop();
            _cameraOn = false;
            CameraToggleButton.Content = "📷  Ligar Câmera";
            CameraToggleButton.Foreground = new SolidColorBrush(Color.FromRgb(0xCD, 0xD6, 0xF4));
            WebcamPlaceholder.Visibility = Visibility.Visible;
            WebcamImage.Source = null;
            PluginLogger.Info("Câmera desligada pelo usuário");
        }
        else
        {
            _webcam.OnFrame = OnFrameReceived;
            _webcam.Start();
            _cameraOn = true;
            WebcamPlaceholder.Visibility = Visibility.Collapsed;
            CameraToggleButton.Content = "⏹  Desligar Câmera";
            CameraToggleButton.Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0x8B, 0xA8));
            PluginLogger.Info("Câmera ligada pelo usuário");
        }
    }

    private void OnFrameReceived(Mat frame)
    {
        // Converte Mat BGR -> BitmapSource e atualiza na thread de UI
        // Usamos BeginInvoke para não bloquear a thread de captura.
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
                    if (!_cameraOn) return;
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
        _uiTimer.Stop();
        if (_cameraOn)
        {
            _webcam.Stop();
            _cameraOn = false;
        }
        base.OnClosed(e);
    }
}
