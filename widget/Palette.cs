using System.Windows.Media;

namespace UpJira.Widget;

// Colores de la libreta (papel claro). Una sola fuente: App.xaml los expone como recursos con x:Static y el
// código que arma la lista los usa directo.
public static class Palette
{
    public static readonly SolidColorBrush Paper = Make(0xFC, 0xF7, 0xE8);
    public static readonly SolidColorBrush Ink = Make(0x2B, 0x2A, 0x26);
    public static readonly SolidColorBrush Muted = Make(0x8A, 0x85, 0x76);
    public static readonly SolidColorBrush Rule = Make(0xD9, 0xD1, 0xB8);
    public static readonly SolidColorBrush Accent = Make(0x2F, 0x6D, 0xB5);
    public static readonly SolidColorBrush Ok = Make(0x2E, 0x7D, 0x4F);
    public static readonly SolidColorBrush Warn = Make(0xB2, 0x6A, 0x00);

    private static SolidColorBrush Make(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
