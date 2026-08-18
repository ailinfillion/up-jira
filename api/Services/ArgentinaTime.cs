namespace UpJira.Api.Services;

// Argentina no tiene horario de verano hoy en día, así que UTC-3 fijo alcanza sin depender
// de que el container tenga tzdata instalado.
public static class ArgentinaTime
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-3);

    private static readonly string[] DayNames =
        ["domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado"];

    private static readonly string[] MonthNames =
    [
        "enero", "febrero", "marzo", "abril", "mayo", "junio",
        "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
    ];

    public static DateTimeOffset Now => DateTimeOffset.UtcNow.ToOffset(Offset);

    public static string ShortDayLabel(DateTimeOffset dt) => $"{DayNames[(int)dt.DayOfWeek]} {dt:yyyy-MM-dd}";

    // "miércoles 12 de agosto de 2026" -> "Miércoles 12 de agosto de 2026"
    public static string FullDateLabel(DateTimeOffset dt)
    {
        var day = DayNames[(int)dt.DayOfWeek];
        var month = MonthNames[dt.Month - 1];
        var capitalizedDay = char.ToUpperInvariant(day[0]) + day[1..];
        return $"{capitalizedDay} {dt.Day} de {month} de {dt.Year}";
    }
}
