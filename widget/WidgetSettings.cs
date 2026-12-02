using System.IO;
using System.Text.Json;

namespace UpJira.Widget;

// Posición, tamaño y preferencias de la ventana, en %USERPROFILE%\.upjira\widget.json.
public class WidgetSettings
{
    private static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".upjira", "widget.json");

    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 360;
    public double Height { get; set; } = 520;
    public bool Topmost { get; set; } = true;
    public bool MonthView { get; set; }
    // true: pegada al escritorio (detrás de las ventanas, sin barra de tareas). false: ventana flotante.
    public bool DesktopMode { get; set; } = true;

    public static WidgetSettings Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<WidgetSettings>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch
        {
            return new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch
        {
            // Si no se puede guardar la posición, la libreta sigue funcionando igual.
        }
    }
}
