using System;
using System.Windows;
using FaceWah.Core;
using FaceWah.Plugin.UI;

namespace FaceWah.Plugin;

/// <summary>
/// Thin wrapper that owns the WPF <see cref="Application"/> and the editor
/// <see cref="Window"/>.  AudioPlugSharp creates this object via
/// <see cref="FaceWahPlugin.CreateEditor"/> and calls <see cref="Show"/> /
/// <see cref="Hide"/> in response to host requests.
/// </summary>
public sealed class FaceWahEditor : IDisposable
{
    private readonly PluginParameters _params;
    private FaceWahEditorWindow? _window;
    private bool _disposed;

    public FaceWahEditor(PluginParameters parameters)
    {
        _params = parameters;
    }

    /// <summary>
    /// Creates (or shows) the editor window on the WPF dispatcher thread.
    /// AudioPlugSharp calls this when the host requests the UI.
    /// </summary>
    public void Show()
    {
        if (Application.Current == null)
        {
            // Stand-alone WPF app object needed when hosted inside a native process
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Run(); // This returns immediately; the dispatcher loop is running.
        }

        Application.Current?.Dispatcher.Invoke(() =>
        {
            if (_window == null || !_window.IsLoaded)
            {
                _window = new FaceWahEditorWindow(_params);
            }
            _window.Show();
            _window.Activate();
        });
    }

    /// <summary>
    /// Hides the editor window without destroying it.
    /// </summary>
    public void Hide()
    {
        Application.Current?.Dispatcher.Invoke(() => _window?.Hide());
    }

    public void Dispose()
    {
        if (_disposed) return;
        Application.Current?.Dispatcher.Invoke(() =>
        {
            _window?.Close();
            _window = null;
        });
        _disposed = true;
    }
}
