using System.Globalization;
using System.Text.RegularExpressions;

namespace UpJira.McpServer.Tracking;

public record PlanItem(string? IssueKey, string Label, int Minutes, string Source, IReadOnlyList<string> Candidates, string? Detail);

public record DayPlan(
    DateOnly Day, int RecordedMinutes, int? AlreadyLoadedMinutes, long Tokens, long SubagentTokens,
    IReadOnlyList<PlanItem> Items, IReadOnlyList<string> Warnings, IReadOnlyList<string> Hints);

// Arma la propuesta de un día: reparte (8h - lo ya cargado en Jira) entre las notas del usuario (con su
// duración explícita o una por defecto) y, con lo que queda, los bloques registrados en proporción a su
// tiempo activo. Redondea a 15 minutos y ajusta en el bloque más grande para que el total cierre exacto.
// Las notas de la libreta (widget) sin duración no suman tiempo: son pistas del tema que se devuelven aparte
// (Hints) para elegir la subtarea de las filas "?". Solo si el día no tiene sesiones ni notas con tiempo, el día
// se reparte en partes iguales entre ellas (con aviso para confirmar).
public static partial class HoursPlanner
{
    private const int Step = 15;

    public static DayPlan PlanDay(
        DateOnly day, IReadOnlyList<ActivityRow> activities, IReadOnlyList<DayNote> notes, int? alreadyLoaded,
        KeyResolver resolver, TrackingOptions options)
    {
        var warnings = new List<string>();
        var recordedMinutes = (int)(activities.Sum(a => a.ActiveSeconds) / 60);
        var tokens = activities.Sum(a => a.TokensIn + a.TokensOut);
        var subagentTokens = activities.Sum(a => a.SubagentTokens);
        var target = Math.Max(0, options.DailyMinutes - (alreadyLoaded ?? 0));

        var blocks = new List<Block>();
        foreach (var group in activities.Where(a => a.ActiveSeconds > 0).GroupBy(a => a.Project))
        {
            // Cada sesión se resuelve por separado (pueden ser ramas/temas distintos del mismo repo).
            foreach (var session in group)
            {
                var match = resolver.Resolve(session.Branch, session.Keys, $"{session.Project} {session.Topic}");
                blocks.Add(new Block(match, Label(session.Project), session.ActiveSeconds / 60.0, "bd", session.Topic, isFixed: false));
            }
        }

        var hasRecorded = blocks.Count > 0;
        var hints = new List<string>();
        foreach (var note in notes)
        {
            if (note.Kind == DayNote.Notebook && !HasDuration(note.Text))
            {
                hints.Add(note.Text.Trim());
                continue;
            }
            var (text, minutes) = ParseNote(note.Text, options.DefaultNoteMinutes);
            blocks.Add(new Block(resolver.Resolve(null, null, text), text, minutes, "nota", null, isFixed: true));
        }

        if (blocks.Count == 0 && hints.Count > 0)
        {
            foreach (var hint in hints)
                blocks.Add(new Block(resolver.Resolve(null, null, hint), hint, 1, "libreta", null, isFixed: false));
            warnings.Add("sin sesiones registradas: el día se repartió en partes iguales entre las notas de la libreta — confirmar");
        }
        else if (!hasRecorded && blocks.Count > 0)
            warnings.Add("hay notas pero no hay actividad registrada ese día — confirmar");

        if (blocks.Count == 0)
            return new DayPlan(day, recordedMinutes, alreadyLoaded, tokens, subagentTokens, [], ["sin datos"], hints);
        if (target == 0)
        {
            warnings.Add("Jira ya tiene el día completo");
            return new DayPlan(day, recordedMinutes, alreadyLoaded, tokens, subagentTokens, [], warnings, hints);
        }

        Allocate(blocks, target);
        var items = Merge(blocks);
        return new DayPlan(day, recordedMinutes, alreadyLoaded, tokens, subagentTokens, items, warnings, hints);
    }

    private static void Allocate(List<Block> blocks, int target)
    {
        var fixedBlocks = blocks.Where(b => b.Fixed).ToList();
        var recorded = blocks.Where(b => !b.Fixed).ToList();
        var fixedTotal = fixedBlocks.Sum(b => b.Weight);

        // Las notas no pueden pasarse del día: si suman más, se escalan.
        var fixedScale = fixedTotal > target ? target / fixedTotal : 1;
        foreach (var block in fixedBlocks) block.Allocated = block.Weight * fixedScale;

        var rest = target - fixedBlocks.Sum(b => b.Allocated);
        var pool = recorded.Count > 0 ? recorded : fixedBlocks;
        var poolWeight = pool.Sum(b => b.Weight);
        foreach (var block in pool) block.Allocated += poolWeight > 0 ? rest * block.Weight / poolWeight : rest / pool.Count;

        foreach (var block in blocks) block.Allocated = Math.Round(block.Allocated / Step) * Step;
        var difference = target - blocks.Sum(b => b.Allocated);
        blocks.MaxBy(b => b.Allocated)!.Allocated += difference;
    }

    // Une bloques que terminaron en la misma clave (o el mismo repo sin clave) para que sea un worklog por fila.
    private static List<PlanItem> Merge(List<Block> blocks) =>
        blocks
            .Where(b => b.Allocated > 0)
            .GroupBy(b => b.Match.Key ?? $"?{b.Label}")
            .Select(g =>
            {
                var first = g.First();
                var sources = string.Join('+', g.Select(b => b.Source).Distinct());
                var keySource = first.Match.Key is null ? "" : $"·{first.Match.Source}";
                var detail = g.Select(b => b.Detail).FirstOrDefault(d => !string.IsNullOrWhiteSpace(d));
                return new PlanItem(
                    first.Match.Key,
                    string.Join(", ", g.Select(b => b.Label).Distinct()),
                    (int)g.Sum(b => b.Allocated),
                    sources + keySource,
                    first.Match.Candidates,
                    detail);
            })
            .OrderByDescending(i => i.Minutes)
            .ToList();

    public static bool HasDuration(string note) => DurationRegex().IsMatch(note);

    // "seguimiento incidente login 1h30" → ("seguimiento incidente login", 90). Sin duración → la de por defecto.
    private static (string Text, double Minutes) ParseNote(string note, int defaultMinutes)
    {
        var match = DurationRegex().Match(note);
        if (!match.Success) return (note.Trim(), defaultMinutes);

        var hours = match.Groups["h"].Success ? double.Parse(match.Groups["h"].Value.Replace(',', '.'), CultureInfo.InvariantCulture) : 0;
        var minutes = match.Groups["m"].Success ? int.Parse(match.Groups["m"].Value) : 0;
        var text = note.Remove(match.Index, match.Length).Trim();
        var total = hours * 60 + minutes;
        return (text.Length == 0 ? note.Trim() : text, total > 0 ? total : defaultMinutes);
    }

    private static string Label(string project) => string.IsNullOrEmpty(project) ? "(subagente)" : project;

    public static string FormatMinutes(int minutes)
    {
        var hours = minutes / 60;
        var rest = minutes % 60;
        return (hours, rest) switch
        {
            (0, _) => $"{rest}m",
            (_, 0) => $"{hours}h",
            _ => $"{hours}h {rest}m",
        };
    }

    [GeneratedRegex(@"\b(?:(?<h>\d+(?:[.,]\d+)?)\s*h(?:s|oras?)?\s*(?:(?<m>\d{1,2})\s*m?(?:in)?)?|(?<m>\d{1,3})\s*m(?:in)?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DurationRegex();

    private sealed class Block(KeyMatch match, string label, double weight, string source, string? detail, bool isFixed)
    {
        public KeyMatch Match { get; } = match;
        public string Label { get; } = label;
        public double Weight { get; } = weight;
        public string Source { get; } = source;
        public string? Detail { get; } = detail;
        public bool Fixed { get; } = isFixed;
        public double Allocated { get; set; }
    }
}
