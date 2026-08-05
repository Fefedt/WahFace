using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using FaceWah.Core;
using FaceWah.Plugin.UI;

namespace FaceWah.Plugin;

/// <summary>
/// Owns the WPF <see cref="Application"/> and editor <see cref="Window"/>.
///
/// WPF requires an STA thread with a running dispatcher loop.  When hosted
/// inside a native DAW process (Reaper, Live, etc.) no such thread exists,
/// so we spin up a dedicated background STA thread that owns the dispatcher.
/// All UI operations are marshalled to that thread via <see cref="_dispatcher"/>.
/// </summary>
public sealed class FaceWahEditor : IDisposable
{
    private readonly PluginParameters _params;
    private FaceWahEditorWindow? _window;
    private Dispatcher?          _dispatcher;
    private bool _disposed;

    public FaceWahEditor(PluginParameters parameters)
    {
        _params = parameters;
        StartDispatcherThread();
    }

    // -----------------------------------------------------------------------
    // Dispatcher thread
    // -----------------------------------------------------------------------

    private void StartDispatcherThread()
    {
        // Synchronisation: block until the dispatcher is ready.
        using var ready = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            // Create the WPF Application on this STA thread (only once per process).
            if (Application.Current == null)
                _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

            _dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();          // signal that _dispatcher is assigned
            Dispatcher.Run();     // blocks this thread — the dispatcher loop
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;   // won't prevent process exit
        thread.Name = "FaceWah-WPF";
        thread.Start();

        ready.Wait();   // wait until _dispatcher is ready before returning
    }

    // -----------------------------------------------------------------------
    // Public API called by FaceWahPlugin
    // -----------------------------------------------------------------------

    /// <summary>Shows (or creates) the editor window on the WPF dispatcher thread.</summary>
    public void Show()
    {
        _dispatcher?.Invoke(() =>
        {
            if (_window == null || !_window.IsLoaded)
                _window = new FaceWahEditorWindow(_params);

            _window.Show();
            _window.Activate();
        });
    }

    /// <summary>Hides the editor window without destroying it.</summary>
    public void Hide()
    {
        _dispatcher?.Invoke(() => _window?.Hide());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _dispatcher?.Invoke(() =>
        {
            _window?.Close();
            _window = null;
        });

        // Shut down the dispatcher loop so the background thread can exit.
        _dispatcher?.InvokeShutdown();
        _dispatcher = null;
    }
}
