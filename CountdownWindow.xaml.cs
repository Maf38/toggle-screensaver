using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ToggleScreensaver;

/// <summary>
/// Voile d'un compte à rebours sur un écran : gros chiffre translucide, un clic n'importe où l'annule.
/// Ne prend pas le focus (on est peut-être en train de regarder une vidéo).
/// </summary>
public partial class CountdownWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    /// <summary>Clics ignorés juste après l'apparition : un double-clic sur « Éteindre » ne doit pas l'annuler.</summary>
    private static readonly TimeSpan ClickGrace = TimeSpan.FromMilliseconds(400);

    private readonly MonitorInfo _monitor;
    private readonly Action _onCancel;
    private DateTime _clickableFrom;

    public CountdownWindow(MonitorInfo monitor, string colorText, Action onCancel)
    {
        InitializeComponent();
        _monitor = monitor;
        _onCancel = onCancel;

        var color = ParseColor(colorText);
        NumberText.Foreground = new SolidColorBrush(color);
        NumberText.Effect = new DropShadowEffect { Color = color, BlurRadius = 60, ShadowDepth = 0, Opacity = 0.9 };

        SourceInitialized += (_, _) => PlaceOnMonitor();
        Loaded += (_, _) => _clickableFrom = DateTime.UtcNow + ClickGrace;
    }

    public void SetNumber(int n) => NumberText.Text = n.ToString();

    public static Color ParseColor(string text)
    {
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch (Exception) { return (Color)ColorConverter.ConvertFromString(AppSettings.DefaultCountdownColor); }
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DateTime.UtcNow < _clickableFrom) return;
        _onCancel();
    }

    /// <summary>
    /// Place la fenêtre sur l'écran en pixels bruts (mêmes coordonnées que l'énumération des écrans) :
    /// les coordonnées WPF en unités indépendantes de l'écran ne conviennent pas à des écrans de définitions différentes.
    /// </summary>
    private void PlaceOnMonitor()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        SetWindowPos(hwnd, IntPtr.Zero, _monitor.Left, _monitor.Top, _monitor.Width, _monitor.Height,
            SWP_NOZORDER | SWP_NOACTIVATE);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
