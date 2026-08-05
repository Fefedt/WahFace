using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using FaceWah.Core;
using FaceWah.Plugin.UI;
using FaceWah.Vision;

namespace FaceWah.Plugin;

/// <summary>
/// Owns the WPF Application and editor Window.
///
/// Embedding flow (VST3 inside Reaper / any DAW):
///   1. ShowEditor(parentWindow) é chamado pelo host com o HWND do container.
///   2. A janela WPF sem borda é criada e exibida na thread STA.
///   3. SetParent() reparenta o HWND da janela ao container do host.
///   → A UI aparece embutida dentro da janela de FX do host.
/// </summary>
public sealed class FaceWahEditor : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetParent(nint hWndChild, nint hWndNewParent);

    private readonly PluginParameters _params;
    private readonly WebcamCapture    _webcam;
    private readonly FaceWahPlugin    _plugin;
    private FaceWahEditorWindow? _window;
    private SplashWindow?        _splash;
    private Dispatcher?          _dispatcher;
    private bool _disposed;

    public FaceWahEditor(PluginParameters parameters, WebcamCapture webcam, FaceWahPlugin plugin)
    {
        _params = parameters;
        _webcam = webcam;
        _plugin = plugin;
        PluginLogger.Info("FaceWahEditor criado -- iniciando thread WPF");
        StartDispatcherThread();
    }

    // -----------------------------------------------------------------------
    // Thread STA dedicada para o WPF
    // -----------------------------------------------------------------------

    private void StartDispatcherThread()
    {
        using var ready = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current == null)
                    _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

                _dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                PluginLogger.Info("Dispatcher WPF pronto (thread STA)");
                Dispatcher.Run();
                PluginLogger.Info("Dispatcher WPF encerrado");
            }
            catch (Exception ex)
            {
                PluginLogger.Error("Falha na thread WPF", ex);
                ready.Set();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Name         = "FaceWah-WPF";
        thread.Start();
        ready.Wait();
    }

    // -----------------------------------------------------------------------
    // API pública
    // -----------------------------------------------------------------------

    /// <summary>
    /// Cria a janela WPF, exibe-a e reparenta ao container do host.
    /// Se parentWindow == 0, a janela flutua normalmente (fallback).
    /// </summary>
    public void Show(nint parentWindow)
    {
        if (_disposed) return;
        PluginLogger.Info($"Show(parentWindow=0x{parentWindow:X})");

        _dispatcher?.Invoke(() =>
        {
            try
            {
                // Fechar splash anterior, se existir
                _splash?.Close();
                _splash = null;

                if (parentWindow != 0)
                {
                    // ── Modo embedded: janela sem borda reparentada ao host ──
                    EmbedIntoHost(parentWindow);
                }
                else
                {
                    // ── Fallback: splash → janela flutuante ──
                    ShowWithSplash();
                }
            }
            catch (Exception ex)
            {
                PluginLogger.Error("Show() -- erro", ex);
            }
        });
    }

    private void EmbedIntoHost(nint parentWindow)
    {
        PluginLogger.Info("EmbedIntoHost -- criando janela embeddada");

        if (_window == null || !_window.IsLoaded)
            _window = new FaceWahEditorWindow(_params, _webcam, _plugin);
        // EnsureHandle() cria o HWND subjacente sem precisar mostrar a janela
        // nem reentrar no dispatcher — evita deadlock quando chamado de dentro
        // de _dispatcher.Invoke().
        var helper = new WindowInteropHelper(_window);
        helper.EnsureHandle();
        nint childHwnd = helper.Handle;

        PluginLogger.Info($"HWND obtido: 0x{childHwnd:X}");

        if (childHwnd == 0)
        {
            PluginLogger.Warning("HWND ainda zero após EnsureHandle -- abortando embed");
            return;
        }

        // Reparenta para dentro do host ANTES de Show() para evitar flicker
        nint result = SetParent(childHwnd, parentWindow);
        PluginLogger.Info($"SetParent(child=0x{childHwnd:X}, parent=0x{parentWindow:X}) -> 0x{result:X}");

        if (result == 0)
        {
            PluginLogger.Warning($"SetParent retornou 0 -- Win32 error: {Marshal.GetLastWin32Error()}");
        }
        else
        {
            PluginLogger.Info("UI embutida no host com sucesso");

            // Remove borda/decoração de janela Win32 para parecer nativa dentro do host
            const int GWL_STYLE   = -16;
            const int WS_CHILD    = 0x40000000;
            const int WS_VISIBLE  = 0x10000000;
            int style = GetWindowLong(childHwnd, GWL_STYLE);
            SetWindowLong(childHwnd, GWL_STYLE, (style | WS_CHILD | WS_VISIBLE) & ~0x00C00000); // remove WS_CAPTION
        }

        _window.Show();
    }

    [DllImport("user32.dll")] private static extern int  GetWindowLong(nint hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int  SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    private void ShowWithSplash()
    {
        PluginLogger.Info("ShowWithSplash -- modo janela flutuante");

        _splash = new SplashWindow();
        _splash.Show();

        Task.Run(async () =>
        {
            try
            {
                _dispatcher!.Invoke(() => _splash?.SetStatus("Inicializando DSP..."));
                await Task.Delay(300);
                _dispatcher!.Invoke(() => _splash?.SetStatus("Iniciando câmera..."));
                await Task.Delay(400);
                _dispatcher!.Invoke(() =>
                {
                    try
                    {
                        if (_window == null || !_window.IsLoaded)
                            _window = new FaceWahEditorWindow(_params, _webcam, _plugin);
                        _window.Show();
                        _window.Activate();
                        _splash?.Hide();
                        PluginLogger.Info("Janela flutuante exibida");
                    }
                    catch (Exception ex)
                    {
                        PluginLogger.Error("Erro ao abrir janela flutuante", ex);
                        _splash?.SetError("Erro ao abrir interface");
                    }
                });
            }
            catch (Exception ex)
            {
                PluginLogger.Error("Erro na transição splash", ex);
            }
        });
    }

    public void Hide()
    {
        PluginLogger.Info("Hide()");
        _dispatcher?.Invoke(() =>
        {
            _window?.Hide();
            _splash?.Hide();
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        PluginLogger.Info("FaceWahEditor.Dispose()");
        // câmera gerenciada pelo plugin (Start/Stop), não pelo editor

        _dispatcher?.Invoke(() =>
        {
            _window?.Close();
            _window = null;
            _splash?.Close();
            _splash = null;
        });

        _dispatcher?.InvokeShutdown();
        _dispatcher = null;
    }
}
