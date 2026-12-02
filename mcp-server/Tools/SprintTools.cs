using System.ComponentModel;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using UpJira.McpServer.Jira;
using UpJira.McpServer.Tracking;

namespace UpJira.McpServer.Tools;

[McpServerToolType]
public partial class SprintTools(
    JiraClient jira, JiraRequestContext jiraContext, IOptions<TrackingOptions> options, IOptions<ReportOptions> report)
{
    private readonly TrackingOptions _options = options.Value;
    private readonly ReportOptions _report = report.Value;

    [McpServerTool(Name = "sprint_summary", ReadOnly = true), Description(
        "Resumen del sprint para mostrar en la review y la planning, ya armado con datos de Jira (no modifica nada). " +
        "Review: historias del usuario agrupadas en terminadas / mi parte terminada / código en aprobación / en curso / sin empezar, con sus " +
        "subtareas, estado y las horas que cargó el usuario dentro de las fechas del sprint; ceremonias y otros aparte. " +
        "Planning: historias no terminadas (siguen), las ya asignadas a sprints futuros y puntos para conversar " +
        "(desvíos de estimación, sin estimar, bloqueadas). Además guarda una página HTML (con la marca configurada en " +
        "~/.upjira/config.json) para proyectar y devuelve su ruta. Mostrá el texto tal cual, sin recalcular.")]
    public async Task<string> SprintSummaryAsync(
        [Description("Sprint: número ('152'), nombre ('PROY 152') o vacío para el sprint activo.")]
        string? sprint = null,
        [Description("true (default): además guarda la página HTML. false: solo el texto.")]
        bool html = true,
        CancellationToken ct = default)
    {
        try
        {
            var project = _options.JiraProjects.FirstOrDefault()
                ?? throw new InvalidOperationException(
                    "Falta el proyecto Jira: agregá \"Tracking\": { \"JiraProjects\": [\"<CLAVE>\"] } en ~/.upjira/config.json (ver tracking/config.example.json).");
            var current = await ResolveSprintAsync(project, sprint, ct);
            var from = current.Start ?? throw new InvalidOperationException($"El sprint «{current.Name}» no tiene fecha de inicio.");
            var today = ArgentinaClock.Today;
            var to = current.End is { } end && end < today ? end : today;

            var myAccountId = await jira.GetMyAccountIdAsync(ct);
            var sprintItems = await jira.GetSprintItemsAsync($"sprint = {current.Id} AND assignee = currentUser()", 200, ct);
            var minutes = await jira.GetMyLoggedMinutesByIssueAsync(from, to, ct);

            var known = sprintItems.Select(i => i.Key).ToHashSet();
            var workedKeys = minutes.Keys.Where(k => !known.Contains(k)).ToList();
            var worked = workedKeys.Count == 0 ? [] : await jira.GetSprintItemsAsync($"key in ({string.Join(',', workedKeys)})", workedKeys.Count, ct);

            known.UnionWith(worked.Select(i => i.Key));
            var parentKeys = sprintItems.Concat(worked).Where(i => i.IsSubtask && i.Parent is not null)
                .Select(i => i.Parent!.Key).Where(k => !known.Contains(k)).Distinct().ToList();
            var parents = parentKeys.Count == 0 ? [] : await jira.GetSprintItemsAsync($"key in ({string.Join(',', parentKeys)})", parentKeys.Count, ct);

            var future = await jira.GetSprintItemsAsync(
                $"project = {project} AND sprint in futureSprints() AND assignee = currentUser() AND statusCategory != Done " +
                "AND issuetype not in subTaskIssueTypes()", 50, ct);

            var report = SprintSummary.Build(current, from, to, myAccountId, project, sprintItems, worked, parents, minutes, future);
            var text = SprintReportRenderer.ToText(report);
            if (!html) return text;

            Directory.CreateDirectory(_options.ReportsPath);
            var path = Path.Combine(_options.ReportsPath, $"{Slug(current.Name)}-{today:yyyy-MM-dd}.html");
            await File.WriteAllTextAsync(path, SprintReportRenderer.ToHtml(report, jiraContext.SiteUrl, LogoDataUri(_report.LogoPath), _report), ct);
            return $"{text}\n\nhtml: {path}";
        }
        catch (Exception ex)
        {
            return $"error: {ex.Message}";
        }
    }

    // Sin parámetro: el sprint activo de mis issues (el más antiguo si hay más de uno: es el que se está cerrando).
    private async Task<JiraSprint> ResolveSprintAsync(string project, string? sprint, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sprint))
        {
            var open = await jira.GetSprintItemsAsync($"project = {project} AND sprint in openSprints() AND assignee = currentUser()", 50, ct);
            return open.SelectMany(i => i.Sprints).Where(s => s.State == "active").DistinctBy(s => s.Id)
                       .OrderBy(s => s.Start).FirstOrDefault()
                   ?? throw new InvalidOperationException("No encontré un sprint activo con issues tuyos. Pasá el número: sprint_summary(sprint: '152').");
        }

        var name = sprint.Trim().All(char.IsDigit) ? $"{project} {sprint.Trim()}" : sprint.Trim();
        var items = await jira.GetSprintItemsAsync($"sprint = \"{name.Replace("\"", "")}\"", 1, ct);
        return items.SelectMany(i => i.Sprints).FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException($"No encontré el sprint «{name}».");
    }

    // El logo va embebido en la página (data URI) para que el HTML se pueda compartir como un solo archivo.
    private static string? LogoDataUri(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        var mime = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".svg" => "image/svg+xml",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => "image/png",
        };
        return $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(path))}";
    }

    private static string Slug(string name) => NonSlug().Replace(name.ToLowerInvariant(), "-").Trim('-');

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlug();
}
