using System;
using AudioPlugSharp;
using FaceWah.Core;
using FaceWah.DSP;
using FaceWah.Vision;

namespace FaceWah.Plugin;

/// <summary>
/// Main VST3 plugin class.  Inherits from <see cref="AudioPluginBase"/>
/// which handles all VST3 interface boilerplate (IComponent, IAudioProcessor,
/// IEditController, IPluginFactory).
///
/// Lifecycle (called by the host on the main/audio threads):
///   Initialize  → wires up shared state, creates I/O ports, registers parameters
///   Start       → prepares DSP (resets filter state, reads sample rate), starts Vision
///   Process     → hot audio loop, must never block
///   Stop        → stops Vision loop
///   Dispose     → releases resources
/// </summary>
public class FaceWahPlugin : AudioPluginBase, IDisposable
{
    private readonly PluginParameters _parameters = new();
    private AudioProcessor?  _audioProcessor;
    private WebcamCapture?   _webcamCapture;
    private FaceWahEditor?   _editor;

    private FloatAudioIOPort _inputPort  = null!;
    private FloatAudioIOPort _outputPort = null!;

    private AudioPluginParameter _baseFreqParam = null!;

    // -----------------------------------------------------------------------
    // AudioPlugSharp metadata
    // -----------------------------------------------------------------------

    public FaceWahPlugin()
    {
        Company        = "WahFace";
        Website        = "https://github.com/Fefedt/WahFace";
        Contact        = "";
        PluginName     = "FaceWah";
        PluginCategory = "Fx";
        PluginVersion  = "1.0.0";

        // Unique 64-bit plugin ID
        PluginID = 0xFA1C3E7D2B8A9F04;

        SampleFormatsSupported = EAudioBitsPerSample.Bits32;

        HasUserInterface = true;
        EditorWidth      = 400;
        EditorHeight     = 300;
    }

    // -----------------------------------------------------------------------
    // Initialization
    // -----------------------------------------------------------------------

    public override void Initialize()
    {
        base.Initialize();

        _audioProcessor = new AudioProcessor(_parameters);
        _webcamCapture  = new WebcamCapture(_parameters);

        // Stereo I/O ports
        InputPorts  = new AudioIOPort[] { _inputPort  = new FloatAudioIOPort("Stereo Input",  EAudioChannelConfiguration.Stereo) };
        OutputPorts = new AudioIOPort[] { _outputPort = new FloatAudioIOPort("Stereo Output", EAudioChannelConfiguration.Stereo) };

        // Register parameters so the host can automate them
        AddParameter(_baseFreqParam = new AudioPluginParameter
        {
            ID           = "baseFreq",
            Name         = "Base Frequency",
            MinValue     = 200,
            MaxValue     = 1200,
            DefaultValue = 400,
            ValueFormat  = "{0:0}Hz"
        });

        AddParameter(new AudioPluginParameter
        {
            ID           = "mouth",
            Name         = "Mouth Openness",
            MinValue     = 0,
            MaxValue     = 1,
            DefaultValue = 0,
            ValueFormat  = "{0:0.00}"
        });
    }

    // -----------------------------------------------------------------------
    // Audio lifecycle
    // -----------------------------------------------------------------------

    public override void Start()
    {
        base.Start();

        _audioProcessor!.SetSampleRate(Host.SampleRate);
        _audioProcessor.Prepare();

        _webcamCapture!.Start();
    }

    public override void Stop()
    {
        _webcamCapture?.Stop();
        base.Stop();
    }

    // -----------------------------------------------------------------------
    // Audio processing (real-time, no allocation, no blocking)
    // -----------------------------------------------------------------------

    public override void Process()
    {
        base.Process();

        Host.ProcessAllEvents();

        // Sync base frequency from host automation
        _parameters.BaseFrequency = (float)_baseFreqParam.ProcessValue;

        ReadOnlySpan<float> left  = _inputPort.GetAudioBuffer(0);
        ReadOnlySpan<float> right = _inputPort.NumChannels > 1 ? _inputPort.GetAudioBuffer(1) : default;

        Span<float> outLeft  = _outputPort.GetAudioBuffer(0);
        Span<float> outRight = _outputPort.NumChannels > 1 ? _outputPort.GetAudioBuffer(1) : default;

        if (!left.IsEmpty)
            _audioProcessor!.ProcessAudio(left, right, outLeft, outRight);
    }

    // -----------------------------------------------------------------------
    // UI (WPF editor window)
    // -----------------------------------------------------------------------

    public override void InitializeEditor()
    {
        base.InitializeEditor();
        _editor = new FaceWahEditor(_parameters);
    }

    public override void ShowEditor(nint parentWindow)
    {
        base.ShowEditor(parentWindow);
        _editor?.Show();
    }

    public override void HideEditor()
    {
        _editor?.Hide();
        base.HideEditor();
    }

    // -----------------------------------------------------------------------
    // Clean-up
    // -----------------------------------------------------------------------

    public void Dispose()
    {
        _webcamCapture?.Dispose();
        _editor?.Dispose();
    }
}
