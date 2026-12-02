using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Server;
using UpJira.McpServer.Jira;
using UpJira.McpServer.Tracking;

namespace UpJira.McpServer.Tools;

[McpServerToolType]
public class StatusTools(JiraClient jira)
{
    [McpServerTool(Name = "sync_status"), Description(
        "Sincroniza estimaciones y estados de la semana según las horas cargadas por el usuario. Alcance: solo " +
        "SUBTAREAS asignadas al usuario con horas cargadas en la semana (nunca ceremonias: esas solo llevan horas) y " +
        "las HU padre de esas subtareas. Estimación original (primero, porque el flujo la pide para avanzar): la " +
        "existente se respeta; la subtarea trabajada sin estimación recibe el resto de la estimación de la HU (HU − " +
        "lo ya estimado en sus subtareas) repartido en proporción a las horas cargadas, o sus horas cargadas si la HU " +
        "no tiene estimación o ya está repartida. Estados (solo lo que está en Backlog; lo que ya está en curso o " +
        "terminado no se toca): Desarrollo → Código pendiente de aprobación; Análisis y Reunión → Finalizado; " +
        "Testing/Diseño/Bug/Riesgo → En Progreso; HU → En Progreso. Con 'apply' en false (default) solo muestra la " +
        "propuesta; con true aplica los cambios en Jira. NUNCA uses apply=true sin que el usuario haya visto la " +
        "propuesta y lo haya confirmado.")]
    public async Task<string> SyncStatusAsync(
        [Description("Cualquier fecha de la semana (yyyy-MM-dd o dd-MM). Default: semana actual.")]
        string? week = null,
        [Description("false (default): solo propuesta. true: aplica los cambios en Jira.")]
        bool apply = false,
        CancellationToken ct = default)
    {
        try
        {
            var today = ArgentinaClock.Today;
            var anchor = string.IsNullOrWhiteSpace(week) ? today : TrackingTools.ParseDay(week, today);
            var monday = anchor.AddDays(-(((int)anchor.DayOfWeek + 6) % 7));
            var friday = monday.AddDays(4);

            var subtasks = await jira.GetWorkItemsAsync(
                $"worklogAuthor = currentUser() AND worklogDate >= \"{monday:yyyy-MM-dd}\" AND worklogDate <= \"{friday:yyyy-MM-dd}\" " +
                "AND assignee = currentUser() AND issuetype in subTaskIssueTypes()", 100, ct);
            var parentKeys = subtasks.Where(s => s.Parent is not null).Select(s => s.Parent!.Key).Distinct().ToList();
            var parents = parentKeys.Count == 0
                ? []
                : await jira.GetWorkItemsAsync($"key in ({string.Join(',', parentKeys)})", parentKeys.Count, ct);

            var siblings = parentKeys.Count == 0
                ? []
                : await jira.GetWorkItemsAsync($"parent in ({string.Join(',', parentKeys)})", 500, ct);

            var changes = StatusPlanner.Plan(subtasks, parents, siblings);
            var output = new StringBuilder();
            output.AppendLine($"Semana {monday:dd/MM}–{friday:dd/MM} · {subtasks.Count} subtareas mías con horas · {(apply ? "APLICANDO" : "propuesta, no se cambió nada")}");
            if (changes.Count == 0) return output.Append("Nada que cambiar: todo está en el estado que corresponde.").ToString();

            foreach (var change in changes)
                output.AppendLine(await DescribeAndApplyAsync(change, apply, ct));
            return output.ToString().TrimEnd();
        }
        catch (Exception ex)
        {
            return $"error: {ex.Message}";
        }
    }

    private const int MaxSteps = 4;

    private async Task<string> DescribeAndApplyAsync(StatusChange change, bool apply, CancellationToken ct)
    {
        var item = change.Item;
        var kind = item.IssueType ?? "HU";
        var parts = new List<string>();
        if (change.EstimateToSet is not null) parts.Add($"estimación {change.EstimateToSet}{(change.Note is null ? "" : $" ({change.Note})")}");
        if (change.NeedsMove) parts.Add($"{item.Status} → {StatusPlanner.TargetLabel(change.Target)}");

        var result = new StringBuilder($"- «{item.Summary}» ({item.Key} · {kind}): {string.Join(" + ", parts)}");
        if (!apply) return result.ToString();

        try
        {
            // La estimación va primero: el flujo de Jira puede exigirla para avanzar de estado.
            if (change.EstimateToSet is not null)
            {
                await jira.SetOriginalEstimateAsync(item.Key, change.EstimateToSet, ct);
                result.Append(" ✓ estimada");
            }
            if (change.NeedsMove) result.Append(await MoveAsync(item, change.Target, ct));
        }
        catch (Exception ex)
        {
            result.Append($" ✗ {ex.Message.Split('\n')[0]}");
        }
        return result.ToString();
    }

    // Avanza paso a paso (p. ej. Backlog → En desarrollo → Código pendiente de aprobación) hasta llegar al destino.
    private async Task<string> MoveAsync(JiraWorkItem item, StatusTarget target, CancellationToken ct)
    {
        string? status = item.Status, category = item.StatusCategory;
        for (var step = 0; step < MaxSteps && !StatusPlanner.Reached(status, category, target); step++)
        {
            var transition = StatusPlanner.ChooseTransition(await jira.GetTransitionsAsync(item.Key, ct), target);
            if (transition is null) return $" ✗ quedó en «{status}»: el flujo no permite seguir hacia «{StatusPlanner.TargetLabel(target)}» (movelo a mano)";
            await jira.TransitionAsync(item.Key, transition.Id, ct);
            (status, category) = (transition.ToStatus ?? transition.Name, transition.ToCategory);
        }
        return StatusPlanner.Reached(status, category, target)
            ? $" ✓ ahora «{status}»"
            : $" ✗ quedó en «{status}» (movelo a mano)";
    }
}
