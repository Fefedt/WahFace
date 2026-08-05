using System;
using System.Windows;
using System.Windows.Threading;
using FaceWah.Core;

namespace FaceWah.Plugin.UI;

/// <summary>
/// Code-behind for the FaceWah editor window.
/// A <see cref="DispatcherTimer"/> polls <see cref="PluginParameters"/> at ~30 fps
/// to refresh the Mouth Openness progress bar and Base Frequency label without
/// exposing the WPF dispatcher to the Vision or Audio threads.
/// </summary>
public partial class FaceWahEditorWindow : Window
{
    private readonly PluginParameters _params;
    private readonly DispatcherTimer   _uiTimer;

    public FaceWahEditorWindow(PluginParameters parameters)
    {
        _params = parameters;
        InitializeComponent();

        // Initialise slider from current parameter value
        BaseFreqSlider.Value = _params.BaseFrequency;

        // Poll shared parameters on the UI thread at ~30 fps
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

    private void BaseFreqSlider_ValueChanged(object sender,
        RoutedPropertyChangedEventArgs<double> e)
    {
        _params.BaseFrequency = (float)e.NewValue;
        BaseFreqValue.Text    = $"{(int)e.NewValue} Hz";
    }

    protected override void OnClosed(EventArgs e)
    {
        _uiTimer.Stop();
        base.OnClosed(e);
    }
}
