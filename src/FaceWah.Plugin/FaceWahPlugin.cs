using System;
using AudioPlugSharp;
using FaceWah.Core;
using FaceWah.DSP;
using FaceWah.Vision;

namespace FaceWah.Plugin;

/// <summary>
/// Main VST3 plugin class.  Inherits from <see cref="AudioPlugSharpPlugin"/>
/// which handles all VST3 interface boilerplate (IComponent, IAudioProcessor,
/// IEditController, IPluginFactory).
///
/// Lifecycle (called by the host on the main/audio threads):
///   Initialize  → wires up shared state, starts Vision background task
///   OnActivate  → prepares DSP (resets filter state, sets sample rate)
///   OnProcess   → hot audio loop, must never block
///   OnDeactivate→ stops DSP
///   OnClose     → stops Vision loop, releases resources
/// </summary>
public class FaceWahPlugin : AudioPlugSharpPlugin
{
    private readonly PluginParameters _parameters = new();
    private AudioProcessor?  _audioProcessor;
    private WebcamCapture?   _webcamCapture;
    private FaceWahEditor?   _editor;

    // -----------------------------------------------------------------------
    // AudioPlugSharp metadata
    // -----------------------------------------------------------------------

    public FaceWahPlugin()
    {
        Company     = "WahFace";
        Website     = "https://github.com/Fefedt/WahFace";
        Contact     = "";
        PluginName  = "FaceWah";
        PluginCategory = "Fx";
        PluginVersion  = "1.0.0";
    }

    // -----------------------------------------------------------------------
    // Initialization
    // -----------------------------------------------------------------------

    public override void Initialize()
    {
        base.Initialize();

        _audioProcessor = new AudioProcessor(_parameters);
        _webcamCapture  = new WebcamCapture(_parameters);

        // Register parameters so the host can automate them
        AddParameter(new AudioPlugSharpParameter
        {
            ID          = 0,
            Name        = "Base Frequency",
            ShortName   = "BaseFreq",
            Units       = "Hz",
            MinValue    = 200,
            MaxValue    = 1200,
            DefaultValue = 400,
            ValueChangedAction = v => _parameters.BaseFrequency = (float)v
        });

        AddParameter(new AudioPlugSharpParameter
        {
            ID           = 1,
            Name         = "Mouth Openness",
            ShortName    = "Mouth",
            Units        = "",
            MinValue     = 0,
            MaxValue     = 1,
            DefaultValue = 0,
            // Read-only from host's perspective – written by Vision thread
            IsReadOnly   = true
        });
    }

    // -----------------------------------------------------------------------
    // Audio lifecycle
    // -----------------------------------------------------------------------

    public override void OnActivate()
    {
        base.OnActivate();

        _audioProcessor!.SetSampleRate(SampleRate);
        _audioProcessor.Prepare();

        _webcamCapture!.Start();
    }

    public override void OnDeactivate()
    {
        _webcamCapture?.Stop();
        base.OnDeactivate();
    }

    // -----------------------------------------------------------------------
    // Audio processing (real-time, no allocation, no blocking)
    // -----------------------------------------------------------------------

    public override void OnProcess()
    {
        var left  = GetAudioBuffer(0);
        var right = GetAudioBuffer(1);

        if (left != null)
            _audioProcessor!.ProcessAudio(left, right);
    }

    // -----------------------------------------------------------------------
    // UI (WPF editor window)
    // -----------------------------------------------------------------------

    public override bool HasEditor => true;

    public override object? CreateEditor()
    {
        _editor = new FaceWahEditor(_parameters);
        return _editor;
    }

    // -----------------------------------------------------------------------
    // Clean-up
    // -----------------------------------------------------------------------

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _webcamCapture?.Dispose();
            _editor?.Dispose();
        }
        base.Dispose(disposing);
    }
}
