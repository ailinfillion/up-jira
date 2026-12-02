using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using UpJira.McpServer.Jira;
using UpJira.McpServer.Tracking;

namespace UpJira.McpServer.Tools;

// Tools del registro de sesiones de Claude Code. Devuelven texto plano y compacto (no JSON) a propósito: el
// cálculo lo hace el código y el modelo solo muestra la tabla, así cada consulta gasta pocos tokens.
[McpServerToolType]
public partial class TrackingTools(
    TrackingStore store, TranscriptScanner scanner, JiraClient jira, JiraRequestContext jiraContext,
    IOptions<TrackingOptions> options)
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-AR");
    private readonly TrackingOptions _options = options.Value;

    private static async Task<string> RunAsync(Func<Task<string>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception ex)
        {
            return $"error: {ex.Message}";
        }
    }

    [McpServerTool(Name = "weekly_hours"), Description(
        "Propuesta de carga de horas de una semana (lun-vie), ya calculada: cada día suma 8h menos lo ya cargado " +
        "en Jira, repartidas entre las sesiones de Claude Code registradas y las notas del usuario. La línea " +
        "'libreta:' de cada día son las notas del widget sin duración: no suman tiempo, son la pista de qué se " +
        "trabajó; usalas para elegir la subtarea de las filas '?' y para detectar temas sin sesión. Mostrá el " +
        "resultado tal cual, sin recalcular. 'notes' agrega notas (se guardan; volver a pasarlas no las duplica).")]
    public Task<string> WeeklyHoursAsync(
        [Description("Cualquier fecha de la semana (yyyy-MM-dd o dd-MM). Default: semana actual.")]
        string? week = null,
        [Description("Notas del usuario, una por elemento: 'dd-MM: texto' o 'yyyy-MM-dd: texto'. Duración opcional en el texto ('1h30', '45m'), si no 1h.")]
        string[]? notes = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var today = ArgentinaClock.Today;
        var anchor = string.IsNullOrWhiteSpace(week) ? today : ParseDay(week, today);
        var monday = anchor.AddDays(-(((int)anchor.DayOfWeek + 6) % 7));
        var friday = monday.AddDays(4);

        foreach (var note in notes ?? [])
        {
            var separator = note.IndexOf(':');
            if (separator <= 0) throw new ArgumentException($"Nota sin fecha: '{note}'. Formato: 'dd-MM: texto'.");
            store.AddNote(ParseDay(note[..separator], today), note[(separator + 1)..]);
        }

        scanner.ScanAll();
        var activities = store.GetActivities(monday, monday.AddDays(6));
        var savedNotes = store.GetNotes(monday, friday);
        var resolver = new KeyResolver(store.GetSprintKeys(), store.GetTopicMaps(), JiraKeys.KnownPrefixes(_options, store));

        Dictionary<DateOnly, int>? loaded = null;
        string jiraStatus;
        if (!jiraContext.HasCredentials)
        {
            jiraStatus = "sin credenciales, no se descuenta lo ya cargado";
        }
        else
        {
            try
            {
                loaded = await jira.GetMyLoggedMinutesByDayAsync(monday, friday, ct);
                jiraStatus = "descontado lo ya cargado";
                store.SetJiraMinutes(Enumerable.Range(0, 5).Select(monday.AddDays)
                    .Where(d => d <= today).ToDictionary(d => d, d => loaded.GetValueOrDefault(d)));
            }
            catch (Exception ex)
            {
                jiraStatus = $"no se pudo consultar ({ex.Message.Split('\n')[0]})";
            }
        }

        var output = new StringBuilder();
        output.AppendLine($"Semana {monday:dd/MM}–{friday:dd/MM} · objetivo {HoursPlanner.FormatMinutes(_options.DailyMinutes)}/día · Jira: {jiraStatus}");

        for (var day = monday; day <= friday && day <= today; day = day.AddDays(1))
        {
            var plan = HoursPlanner.PlanDay(
                day,
                activities.Where(a => a.Day == day).ToList(),
                savedNotes.Where(n => n.Day == day).ToList(),
                loaded is null ? null : loaded.GetValueOrDefault(day),
                resolver,
                _options);
            AppendDay(output, plan);
        }

        var weekend = activities.Where(a => a.Day > friday).Sum(a => a.ActiveSeconds) / 60;
        if (weekend > 0) output.AppendLine($"(fin de semana: {HoursPlanner.FormatMinutes((int)weekend)} registradas, no se proponen)");

        var byProject = activities
            .GroupBy(a => string.IsNullOrEmpty(a.Project) ? "(subagente)" : a.Project)
            .Select(g => (Project: g.Key, Tokens: g.Sum(a => a.TokensIn + a.TokensOut + a.SubagentTokens)))
            .Where(p => p.Tokens > 0)
            .OrderByDescending(p => p.Tokens)
            .Select(p => $"{p.Project} {FormatTokens(p.Tokens)}");
        output.Append("Tokens semana (sin lectura de caché): ").AppendJoin(", ", byProject);
        return output.ToString();
    });

    [McpServerTool(Name = "remove_note"), Description("Borra notas de un día (todas, o las que contienen 'text').")]
    public Task<string> RemoveNoteAsync(
        [Description("Fecha yyyy-MM-dd o dd-MM.")] string date,
        [Description("Parte del texto de la nota a borrar. Vacío = todas las del día.")] string? text = null) => RunAsync(() =>
    {
        var removed = store.RemoveNotes(ParseDay(date, ArgentinaClock.Today), text);
        return Task.FromResult($"{removed} nota(s) borrada(s)");
    });

    [McpServerTool(Name = "set_sprint_keys"), Description(
        "Registra las claves Jira del sprint a partir del texto que pega el usuario (una por línea, 'CLAVE - título'). " +
        "Se usan para asignar automáticamente sesiones y notas a una clave.")]
    public Task<string> SetSprintKeysAsync(
        [Description("Texto con las claves, tal cual lo pegó el usuario.")] string text) => RunAsync(() =>
    {
        var added = new List<string>();
        foreach (Match match in SprintLineRegex().Matches(text.Replace("*", "")))
        {
            var key = match.Groups["key"].Value.ToUpperInvariant();
            store.UpsertSprintKey(key, match.Groups["title"].Value.Trim());
            added.Add(key);
        }
        return Task.FromResult(added.Count == 0
            ? "no encontré claves (formato esperado: 'CLAVE-123 - título')"
            : $"{added.Count} clave(s): {string.Join(", ", added)}");
    });

    [McpServerTool(Name = "map_topic"), Description(
        "Fija a qué clave Jira va todo lo que contenga 'pattern' (nombre de repo, palabra del tema o de una nota). " +
        "Se recuerda para las próximas propuestas. 'issueKey' vacío borra el mapeo.")]
    public Task<string> MapTopicAsync(
        [Description("Texto a buscar, ej: 'billing-api' o 'migración de usuarios'.")] string pattern,
        [Description("Clave Jira, ej: 'PROY-123'. Vacío para borrar.")] string? issueKey = null) => RunAsync(() =>
    {
        store.SetTopicMap(pattern, issueKey);
        return Task.FromResult(string.IsNullOrWhiteSpace(issueKey) ? $"mapeo '{pattern}' borrado" : $"'{pattern}' → {issueKey.ToUpperInvariant()}");
    });

    [McpServerTool(Name = "find_candidates", ReadOnly = true), Description(
        "Candidatos de clave Jira para un tema: primero las claves del sprint parecidas, después issues de Jira del " +
        "usuario (responsable o creador) que coinciden por texto. Cada uno con tipo, estado, responsable y su cadena " +
        "de padres (subtarea ← tarea ← épica) para decidir dónde cargar.")]
    public Task<string> FindCandidatesAsync(
        [Description("Tema a ubicar, ej: 'seguimiento incidente login'.")] string text,
        [Description("Máximo de issues de Jira (default 5).")] int maxResults = 5,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var resolver = new KeyResolver(store.GetSprintKeys(), store.GetTopicMaps(), JiraKeys.KnownPrefixes(_options, store));
        var sprintMatches = resolver.Rank(text).Take(3).Select(r => r.Key).ToList();

        if (!jiraContext.HasCredentials)
        {
            return sprintMatches.Count == 0
                ? "sin coincidencias en el sprint y sin credenciales de Jira para buscar"
                : "sprint (sin credenciales Jira para traer padres):\n" + string.Join('\n', sprintMatches.Select(k => $"{k.Key} {k.Title}"));
        }

        var limit = maxResults <= 0 ? 5 : maxResults;
        var escaped = JiraTools.EscapeJql(text);
        var results = new List<(JiraIssueContext Issue, JiraIssueRef? GrandParent)>();
        if (sprintMatches.Count > 0)
            results.AddRange(await jira.SearchWithContextAsync($"key in ({string.Join(',', sprintMatches.Select(k => k.Key))})", sprintMatches.Count, ct));

        var mine = await jira.SearchWithContextAsync(
            $"text ~ \"{escaped}\" AND (assignee = currentUser() OR reporter = currentUser()) ORDER BY updated DESC", limit, ct);
        if (mine.Count == 0)
            mine = await jira.SearchWithContextAsync($"text ~ \"{escaped}\" ORDER BY updated DESC", limit, ct);
        results.AddRange(mine.Where(m => results.All(r => r.Issue.Key != m.Issue.Key)));

        if (results.Count == 0) return "sin candidatos";
        var sprintKeys = sprintMatches.Select(k => k.Key).ToHashSet();
        return string.Join('\n', results.Select(r => FormatCandidate(r.Issue, r.GrandParent, sprintKeys.Contains(r.Issue.Key))));
    });

    private static void AppendDay(StringBuilder output, DayPlan plan)
    {
        var header = $"{plan.Day.ToString("ddd dd/MM", Spanish)} · reg {HoursPlanner.FormatMinutes(plan.RecordedMinutes)}";
        if (plan.AlreadyLoadedMinutes is { } loaded) header += $" · Jira {HoursPlanner.FormatMinutes(loaded)}";
        if (plan.Tokens + plan.SubagentTokens > 0)
            header += $" · tok {FormatTokens(plan.Tokens)}" + (plan.SubagentTokens > 0 ? $" (+sub {FormatTokens(plan.SubagentTokens)})" : "");
        output.AppendLine(header);

        foreach (var item in plan.Items)
        {
            var key = item.IssueKey ?? "?";
            var line = $"  {HoursPlanner.FormatMinutes(item.Minutes),-7} {key,-12} [{item.Source}] {item.Label}";
            if (item.Candidates.Count > 0) line += $" — cands: {string.Join(", ", item.Candidates)}";
            if (!string.IsNullOrWhiteSpace(item.Detail)) line += $" — \"{Truncate(item.Detail, 60)}\"";
            output.AppendLine(line);
        }
        if (plan.Hints.Count > 0) output.AppendLine($"  libreta: {string.Join(" · ", plan.Hints)}");
        foreach (var warning in plan.Warnings) output.AppendLine($"  ! {warning}");
    }

    private static string FormatCandidate(JiraIssueContext issue, JiraIssueRef? grandParent, bool fromSprint)
    {
        var line = new StringBuilder($"{issue.Key} [{issue.IssueType}|{issue.Status}|{issue.Assignee ?? "sin asignar"}] {Truncate(issue.Summary, 70)}");
        if (issue.Parent is not null) line.Append($" ← {issue.Parent.Key} [{issue.Parent.IssueType}] {Truncate(issue.Parent.Summary ?? "", 50)}");
        if (grandParent is not null) line.Append($" ← {grandParent.Key} [{grandParent.IssueType}] {Truncate(grandParent.Summary ?? "", 40)}");
        if (fromSprint) line.Append(" (sprint)");
        return line.ToString();
    }

    internal static DateOnly ParseDay(string text, DateOnly today)
    {
        text = text.Trim();
        string[] fullFormats = ["yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy", "d/M/yyyy", "d-M-yyyy"];
        if (DateOnly.TryParseExact(text, fullFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var full)) return full;

        string[] shortFormats = ["dd-MM", "dd/MM", "d-M", "d/M"];
        if (DateOnly.TryParseExact(text, shortFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var partial))
            return new DateOnly(today.Year, partial.Month, partial.Day);

        throw new ArgumentException($"Fecha no reconocida: '{text}'. Usá yyyy-MM-dd o dd-MM.");
    }

    private static string FormatTokens(long tokens) => tokens switch
    {
        >= 1_000_000 => (tokens / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + "M",
        >= 1_000 => (tokens / 1_000) + "k",
        _ => tokens.ToString(CultureInfo.InvariantCulture),
    };

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length] + "…";

    [GeneratedRegex(@"(?<key>[A-Za-z][A-Za-z0-9]{1,9}-\d+)[\s\]\)]*[-–—:]\s*(?<title>[^\r\n]+)")]
    private static partial Regex SprintLineRegex();
}
