namespace UpJira.McpServer.Tracking;

public class TrackingOptions
{
    public const string Section = "Tracking";

    private static readonly string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // Carpeta donde Claude Code guarda los transcripts (.jsonl) de cada sesión, incluidos los subagentes.
    public string ProjectsPath { get; set; } = Path.Combine(UserProfile, ".claude", "projects");
    public string DatabasePath { get; set; } = Path.Combine(UserProfile, ".upjira", "tracking.db");
    public int ScanIntervalSeconds { get; set; } = 60;
    // Un hueco entre dos mensajes de la misma sesión mayor a esto se considera inactividad y no suma tiempo.
    public int IdleGapMinutes { get; set; } = 10;
    // Minutos que se le asignan a una nota sin duración explícita ("seguimiento X" vs "seguimiento X 2h").
    public int DefaultNoteMinutes { get; set; } = 60;
    public int DailyMinutes { get; set; } = 480;
    // Prefijos de proyecto Jira válidos al detectar claves en ramas/prompts (evita falsos positivos tipo "UTF-8").
    // Se suman los prefijos de las claves de sprint registradas.
    // El primero es además el proyecto de `sprint_summary`. Se configura en ~/.upjira/config.json.
    public string[] JiraProjects { get; set; } = [];
    // Carpeta donde `sprint_summary` deja la página HTML del resumen de review/planning.
    public string ReportsPath { get; set; } = Path.Combine(UserProfile, ".upjira", "resumenes");
}
