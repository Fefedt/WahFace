using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace FaceWah.Plugin.UI;

/// <summary>
/// Splash screen exibida enquanto o plugin inicializa.
/// Mostra um arco giratório e uma linha de status atualizável.
/// </summary>
public partial class SplashWindow : Window
{
    private readonly DoubleAnimation _spinAnimation;

    public SplashWindow()
    {
        InitializeComponent();

        // Rotação contínua: 0° → 360° em 1 s, loop infinito
        _spinAnimation = new DoubleAnimation
        {
            From           = 0,
            To             = 360,
            Duration       = TimeSpan.FromSeconds(1),
            RepeatBehavior = RepeatBehavior.Forever
        };

        Loaded += (_, _) => SpinTransform.BeginAnimation(
            System.Windows.Media.RotateTransform.AngleProperty, _spinAnimation);
    }

    // -----------------------------------------------------------------------
    // Public API
    // -----------------------------------------------------------------------

    /// <summary>
    /// Atualiza a linha de status visível na splash screen.
    /// Pode ser chamado de qualquer thread.
    /// </summary>
    public void SetStatus(string message)
    {
        Dispatcher.InvokeAsync(() => StatusText.Text = message);
    }

    /// <summary>
    /// Exibe uma mensagem de erro em vermelho e para a animação.
    /// </summary>
    public void SetError(string message)
    {
        Dispatcher.InvokeAsync(() =>
        {
            StatusText.Text       = $"⚠ {message}";
            StatusText.Foreground = System.Windows.Media.Brushes.IndianRed;
            SpinTransform.BeginAnimation(
                System.Windows.Media.RotateTransform.AngleProperty, null);
        });
    }
}
