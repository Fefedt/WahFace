using System;
using System.IO;
using System.Runtime.InteropServices;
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

    private AudioPluginParameter _baseFreqParam  = null!;
    private AudioPluginParameter _mouthParam      = null!;
    private int _processErrorCount = 0;
    private bool _editOpen = false;

    // -----------------------------------------------------------------------
    // AudioPlugSharp metadata
    // -----------------------------------------------------------------------

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    public FaceWahPlugin()
    {
        string dllFolder = Path.GetDirectoryName(
            typeof(FaceWahPlugin).Assembly.Location) ?? AppContext.BaseDirectory;

        // Garante que o Windows encontre OpenCvSharpExtern.dll na pasta do plugin
        // antes de qualquer tipo do OpenCvSharp ser inicializado.
        SetDllDirectory(dllFolder);
        PluginLogger.Initialize(dllFolder);
        PluginLogger.Info("FaceWahPlugin() -- construtor");
        PluginLogger.Info($"SetDllDirectory({dllFolder})");

        // WPF dentro de host nativo requer contexto de carga compartilhado
        CacheLoadContext = true;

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
        EditorWidth      = 640;
        EditorHeight     = 480;

        PluginLogger.Info($"Metadata OK -- PluginID: 0x{PluginID:X16}");
    }

    // -----------------------------------------------------------------------
    // Initialization
    // -----------------------------------------------------------------------

    public override void Initialize()
    {
        PluginLogger.Info("Initialize() -- inicio");
        try
        {
            base.Initialize();

            _audioProcessor = new AudioProcessor(_parameters);
            _webcamCapture  = new WebcamCapture(_parameters); // câmera só inicia ao abrir o FX

            InputPorts  = new AudioIOPort[] { _inputPort  = new FloatAudioIOPort("Stereo Input",  EAudioChannelConfiguration.Stereo) };
            OutputPorts = new AudioIOPort[] { _outputPort = new FloatAudioIOPort("Stereo Output", EAudioChannelConfiguration.Stereo) };

            AddParameter(_baseFreqParam = new AudioPluginParameter
            {
                ID           = "baseFreq",
                Name         = "Base Frequency",
                MinValue     = 200,
                MaxValue     = 1200,
                DefaultValue = 400,
                ValueFormat  = "{0:0}Hz"
            });

            AddParameter(_mouthParam = new AudioPluginParameter
            {
                ID           = "mouth",
                Name         = "Mouth Openness",
                MinValue     = 0,
                MaxValue     = 1,
                DefaultValue = 0,
                ValueFormat  = "{0:0.00}"
            });

            PluginLogger.Info("Initialize() -- OK");
        }
        catch (Exception ex)
        {
            PluginLogger.Error("Initialize() -- FALHA", ex);
            throw;
        }
    }

    // -----------------------------------------------------------------------
    // Audio lifecycle
    // -----------------------------------------------------------------------

    public override void Start()
    {
        PluginLogger.Info($"Start() -- SampleRate: {Host.SampleRate} Hz");
        try
        {
            base.Start();
            _audioProcessor!.SetSampleRate(Host.SampleRate);
            _audioProcessor.Prepare();
            PluginLogger.Info("AudioProcessor pronto");
        }
        catch (Exception ex)
        {
            PluginLogger.Error("Start() -- DSP FALHOU", ex);
            throw; // DSP é obrigatório
        }

        // Câmera é opcional: falha não deve derrubar o plugin
        try
        {
            _webcamCapture!.Start();
            PluginLogger.Info("Câmera iniciada");
        }
        catch (Exception ex)
        {
            PluginLogger.Error("Start() -- câmera FALHOU (plugin continua sem visão)", ex);
        }
    }

    public override void Stop()
    {
        PluginLogger.Info("Stop()");
        try { _webcamCapture?.Stop(); } catch (Exception ex) { PluginLogger.Error("Stop() -- câmera", ex); }
        try { base.Stop(); }           catch (Exception ex) { PluginLogger.Error("Stop() -- base",   ex); }
        PluginLogger.Info("Stop() -- OK");
    }

    // -----------------------------------------------------------------------
    // Audio processing (real-time, no allocation, no blocking)
    // -----------------------------------------------------------------------

    public override void Process()
    {
        try
        {
            base.Process();
            Host.ProcessAllEvents();
            _parameters.BaseFrequency = (float)_baseFreqParam.ProcessValue;

            ReadOnlySpan<float> left     = _inputPort.GetAudioBuffer(0);
            ReadOnlySpan<float> right    = _inputPort.NumChannels  > 1 ? _inputPort.GetAudioBuffer(1)  : default;
            Span<float>         outLeft  = _outputPort.GetAudioBuffer(0);
            Span<float>         outRight = _outputPort.NumChannels > 1 ? _outputPort.GetAudioBuffer(1) : default;

            if (!left.IsEmpty)
                _audioProcessor!.ProcessAudio(left, right, outLeft, outRight);

            // Automation recording: envia o valor de boca para o host gravar
            if (_parameters.IsRecordingWah)
            {
                double normalized = _parameters.MouthOpenness; // já está em [0,1]
                Host.PerformEdit(_mouthParam.ParameterIndex, normalized);
            }

            _processErrorCount = 0;
        }
        catch (Exception ex)
        {
            if (_processErrorCount < 5)
                PluginLogger.Error($"Process() -- erro #{++_processErrorCount}", ex);
        }
    }

    // -----------------------------------------------------------------------
    // Wah automation recording (called from UI thread via editor)
    // -----------------------------------------------------------------------

    public void StartWahRecording()
    {
        if (_editOpen) return;
        try
        {
            Host.BeginEdit(_mouthParam.ParameterIndex);
            _editOpen = true;
            _parameters.IsRecordingWah = true;
            PluginLogger.Info("StartWahRecording() -- gravando automação Wah");
        }
        catch (Exception ex) { PluginLogger.Error("StartWahRecording() -- FALHA", ex); }
    }

    public void StopWahRecording()
    {
        if (!_editOpen) return;
        try
        {
            _parameters.IsRecordingWah = false;
            Host.EndEdit(_mouthParam.ParameterIndex);
            _editOpen = false;
            PluginLogger.Info("StopWahRecording() -- gravação encerrada");
        }
        catch (Exception ex) { PluginLogger.Error("StopWahRecording() -- FALHA", ex); }
    }

    // -----------------------------------------------------------------------
    // UI (WPF editor window)
    // -----------------------------------------------------------------------

    public override void InitializeEditor()
    {
        PluginLogger.Info("InitializeEditor()");
        try
        {
            base.InitializeEditor();
            _editor = new FaceWahEditor(_parameters, _webcamCapture!, this);
            PluginLogger.Info("FaceWahEditor criado");
        }
        catch (Exception ex)
        {
            PluginLogger.Error("InitializeEditor() -- FALHA (UI não estará disponível)", ex);
            // não relanca: Reaper ainda funcionará, só sem interface
        }
    }

    public override void ShowEditor(nint parentWindow)
    {
        PluginLogger.Info($"ShowEditor(0x{parentWindow:X})");
        try { base.ShowEditor(parentWindow); _editor?.Show(parentWindow); }
        catch (Exception ex) { PluginLogger.Error("ShowEditor() -- FALHA", ex); }
    }

    public override void HideEditor()
    {
        PluginLogger.Info("HideEditor()");
        try { _editor?.Hide(); }   catch (Exception ex) { PluginLogger.Error("HideEditor() -- editor", ex); }
        try { base.HideEditor(); } catch (Exception ex) { PluginLogger.Error("HideEditor() -- base",   ex); }
    }

    // -----------------------------------------------------------------------
    // Clean-up
    // -----------------------------------------------------------------------

    public void Dispose()
    {
        PluginLogger.Info("Dispose()");
        try { _editor?.Dispose(); }          catch (Exception ex) { PluginLogger.Error("Dispose() -- editor",  ex); }
        try { _webcamCapture?.Dispose(); }   catch (Exception ex) { PluginLogger.Error("Dispose() -- webcam", ex); }
        PluginLogger.Info("Dispose() -- OK");
    }
}
