namespace UpJira.McpServer.Tracking;

// Aspecto de la página HTML de `sprint_summary`. Los valores de cada equipo/empresa (logo, colores, fuentes, nombre)
// van en ~/.upjira/config.json, sección "Report" (ejemplo: tracking/config.example.json); el repo trae un estilo neutro.
public class ReportOptions
{
    public const string Section = "Report";
    private static readonly string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // Título del módulo en el encabezado.
    public string Title { get; set; } = "Review y planning";
    // Texto del encabezado cuando no hay logo (por ejemplo el nombre de la empresa). Vacío: no se muestra.
    public string BrandName { get; set; } = "";
    // Imagen del logo (png, jpg o svg). Si no existe, se usa BrandName.
    public string LogoPath { get; set; } = Path.Combine(UserProfile, ".upjira", "logo.png");
    // Equipo que se muestra a la derecha del encabezado (con un avatar de iniciales). Vacío: no se muestra.
    public string TeamName { get; set; } = "";
    public string TeamInitials { get; set; } = "";
    // Color de acento (títulos destacados, totales, bloqueadas) y su versión suave de fondo, en tema claro y oscuro.
    public string AccentColor { get; set; } = "#2563eb";
    public string AccentSoftColor { get; set; } = "#e8effd";
    public string AccentColorDark { get; set; } = "#7aa2f7";
    public string AccentSoftColorDark { get; set; } = "#1f2a44";
    // Fuentes (familias CSS) y, opcionalmente, la hoja de estilos que las carga (p. ej. Google Fonts).
    public string TitleFont { get; set; } = "system-ui";
    public string TextFont { get; set; } = "system-ui";
    public string FontsStylesheetUrl { get; set; } = "";
    // Pie de página.
    public string FooterText { get; set; } = "Datos de Jira · horas propias cargadas en las fechas del sprint";
}
