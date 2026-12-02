using System.Globalization;
using System.Text;
using UpJira.McpServer.Jira;

namespace UpJira.McpServer.Tracking;

// InProgress: Testing, Diseño, Bug, Riesgo y las HU. Review: Desarrollo («Código pendiente de aprobación»).
// Done: Análisis y Reunión («Finalizado»).
public enum StatusTarget { InProgress, Review, Done }

public record StatusChange(JiraWorkItem Item, StatusTarget Target, string? EstimateToSet, bool NeedsMove, string? Note = null);

// Regla de estados de fin de semana/sprint: lo que tiene horas cargadas no puede quedar en backlog.
// - Solo se mueve lo que está en Backlog (categoría "new"); lo que ya está en curso o terminado no se toca.
// - Subtareas del usuario: Desarrollo → «Código pendiente de aprobación»; Análisis y Reunión → «Finalizado»;
//   el resto (Testing, Diseño, Bug, Riesgo) → «En Progreso». Sus HU en Backlog → «En Progreso».
// - Ceremonias: nunca se mueven ni se estiman.
// - Estimación original (solo subtareas trabajadas sin estimación; la que ya existe se respeta): se busca que la
//   suma de las subtareas coincida con la estimación de la HU. Resto = estimación HU − estimaciones ya puestas en
//   sus subtareas; se reparte entre las subtareas a estimar en proporción a las horas cargadas (tiempo empleado
//   total de la subtarea). Si la HU no tiene estimación o no queda resto, cada una recibe sus horas cargadas.
public static class StatusPlanner
{
    private const string Pending = "new";
    private const string Finished = "done";
    private const int Step = 15; // minutos: las estimaciones repartidas se redondean a cuartos de hora

    public static bool IsMeeting(string? issueType) =>
        issueType?.StartsWith("Reuni", StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsAnalysis(string? issueType) =>
        issueType?.StartsWith("An", StringComparison.OrdinalIgnoreCase) == true
        && issueType.Contains("lisis", StringComparison.OrdinalIgnoreCase);

    public static bool IsDevelopment(string? issueType) =>
        issueType?.StartsWith("Desarrollo", StringComparison.OrdinalIgnoreCase) == true;

    // Las ceremonias (dailies, refinamiento, review, planning) nunca se mueven ni se estiman.
    public static bool IsCeremony(string? issueType) =>
        issueType?.StartsWith("Ceremoni", StringComparison.OrdinalIgnoreCase) == true;

    public static StatusTarget TargetFor(string? issueType) =>
        IsDevelopment(issueType) ? StatusTarget.Review
        : IsMeeting(issueType) || IsAnalysis(issueType) ? StatusTarget.Done
        : StatusTarget.InProgress;

    public static string TargetLabel(StatusTarget target) => target switch
    {
        StatusTarget.Review => "Código pendiente de aprobación",
        StatusTarget.Done => "Finalizado",
        _ => "En Progreso",
    };

    // subtasks: subtareas del usuario con horas en la semana. parents: sus HU. siblings: TODAS las subtareas de
    // esas HU (de cualquier responsable), para saber cuánto de la estimación de la HU ya está repartido.
    public static IReadOnlyList<StatusChange> Plan(
        IReadOnlyList<JiraWorkItem> subtasks, IReadOnlyList<JiraWorkItem> parents, IReadOnlyList<JiraWorkItem> siblings)
    {
        var mine = subtasks.Where(s => !IsCeremony(s.IssueType) && !IsCeremony(s.Parent?.IssueType)).ToList();
        var (estimates, notes) = PlanEstimates(mine, parents, siblings);

        var changes = new List<StatusChange>();
        foreach (var subtask in mine)
        {
            estimates.TryGetValue(subtask.Key, out var estimate);
            notes.TryGetValue(subtask.Key, out var note);
            var needsMove = subtask.StatusCategory == Pending;
            if (needsMove || estimate is not null)
                changes.Add(new StatusChange(subtask, TargetFor(subtask.IssueType), estimate, needsMove, note));
        }

        // Una HU puede tener varias subtareas con horas: la consulta ya la trae una sola vez.
        var parentKeys = mine.Where(s => s.Parent is not null).Select(s => s.Parent!.Key).ToHashSet();
        foreach (var parent in parents.Where(p => parentKeys.Contains(p.Key) && !IsCeremony(p.IssueType) && p.StatusCategory == Pending))
            changes.Add(new StatusChange(parent, StatusTarget.InProgress, null, NeedsMove: true));

        return changes;
    }

    private static (Dictionary<string, string> Estimates, Dictionary<string, string> Notes) PlanEstimates(
        List<JiraWorkItem> mine, IReadOnlyList<JiraWorkItem> parents, IReadOnlyList<JiraWorkItem> siblings)
    {
        var estimates = new Dictionary<string, string>();
        var notes = new Dictionary<string, string>();
        var toEstimate = mine.Where(s => s.OriginalEstimateSeconds == 0 && s.TimeSpentSeconds > 0).ToList();

        foreach (var group in toEstimate.GroupBy(s => s.Parent?.Key ?? ""))
        {
            var items = group.ToList();
            var parent = parents.FirstOrDefault(p => p.Key == group.Key);
            var storyMinutes = (int)((parent?.OriginalEstimateSeconds ?? 0) / 60);
            var alreadyEstimated = (int)(siblings.Where(s => s.Parent?.Key == group.Key).Sum(s => s.OriginalEstimateSeconds) / 60);
            var remainder = storyMinutes - alreadyEstimated;

            string reason;
            Dictionary<string, int> minutes;
            if (storyMinutes <= 0)
            {
                reason = "HU sin estimación: = horas cargadas";
                minutes = items.ToDictionary(i => i.Key, i => ToMinutes(i.TimeSpentSeconds));
            }
            else if (remainder < Step * items.Count)
            {
                reason = $"HU {FormatMinutes(storyMinutes)} ya repartida en sus subtareas: = horas cargadas";
                minutes = items.ToDictionary(i => i.Key, i => ToMinutes(i.TimeSpentSeconds));
            }
            else
            {
                reason = $"resto de la HU ({FormatMinutes(storyMinutes)} − {FormatMinutes(alreadyEstimated)} ya estimadas = {FormatMinutes(remainder)}) repartido por horas cargadas";
                minutes = Distribute(items, remainder);
            }

            foreach (var item in items)
            {
                estimates[item.Key] = FormatMinutes(minutes[item.Key]);
                notes[item.Key] = reason;
            }
        }
        return (estimates, notes);
    }

    // Reparte 'total' minutos en proporción al tiempo empleado, en múltiplos de 15m (mínimo 15m cada una);
    // la diferencia de redondeo va a la de más horas, para que la suma dé exactamente 'total'.
    private static Dictionary<string, int> Distribute(List<JiraWorkItem> items, int total)
    {
        var spent = items.Sum(i => i.TimeSpentSeconds);
        var result = items.ToDictionary(
            i => i.Key,
            i => Math.Max(Step, (int)Math.Round(total * (double)i.TimeSpentSeconds / spent / Step) * Step));
        var largest = items.OrderByDescending(i => i.TimeSpentSeconds).First().Key;
        result[largest] += total - result.Values.Sum();
        if (result[largest] < Step) // redondeos extremos: volver a horas cargadas antes que dejar algo en cero
            return items.ToDictionary(i => i.Key, i => ToMinutes(i.TimeSpentSeconds));
        return result;
    }

    private static int ToMinutes(long seconds) => Math.Max(1, (int)Math.Round(seconds / 60.0));

    // Tiempo en el formato de Jira ("5h 30m"), con un mínimo de un minuto.
    public static string FormatEstimate(long seconds) => FormatMinutes(ToMinutes(seconds));

    public static string FormatMinutes(int minutes)
    {
        minutes = Math.Max(1, minutes);
        var text = new StringBuilder();
        if (minutes >= 60) text.Append(CultureInfo.InvariantCulture, $"{minutes / 60}h");
        if (minutes % 60 > 0) text.Append(text.Length > 0 ? " " : "").Append(CultureInfo.InvariantCulture, $"{minutes % 60}m");
        return text.ToString();
    }

    // ¿El estado actual ya es el destino (o uno más avanzado que no hay que tocar)?
    public static bool Reached(string? status, string? category, StatusTarget target) => target switch
    {
        StatusTarget.Review => category == Finished || IsReviewStatus(status),
        StatusTarget.Done => category == Finished,
        _ => category != Pending,
    };

    private static bool IsReviewStatus(string? status) =>
        status?.Contains("aprobaci", StringComparison.OrdinalIgnoreCase) == true;

    // Elige el próximo paso hacia el destino. Primero una transición directa al destino; si no hay, un paso a
    // "en curso" (Backlog → En desarrollo / En Progreso), desde donde el flujo permite seguir. Nunca elige
    // Cancelado ni Bloqueado. null si el flujo no ofrece ningún camino desde el estado actual.
    public static JiraTransition? ChooseTransition(IReadOnlyList<JiraTransition> transitions, StatusTarget target)
    {
        var usable = transitions.Where(t => !Contains(t, "cancel") && !Contains(t, "bloque") && !Contains(t, "backlog")).ToList();
        var direct = target switch
        {
            StatusTarget.Review => usable.FirstOrDefault(t => IsReviewStatus(t.ToStatus ?? t.Name)),
            StatusTarget.Done => usable.FirstOrDefault(t => t.ToCategory == Finished
                && new[] { "finaliz", "done", "complet", "cerrad" }.Any(p => Contains(t, p))),
            _ => null,
        };
        if (direct is not null) return direct;

        string[] progress = ["progreso", "progress", "curso", "desarrollo"];
        var inProgress = usable.Where(t => t.ToCategory == "indeterminate" && !IsReviewStatus(t.ToStatus)).ToList();
        return inProgress.FirstOrDefault(t => progress.Any(p => Contains(t, p))) ?? inProgress.FirstOrDefault();
    }

    private static bool Contains(JiraTransition t, string text) =>
        (t.ToStatus ?? t.Name).Contains(text, StringComparison.OrdinalIgnoreCase);
}
