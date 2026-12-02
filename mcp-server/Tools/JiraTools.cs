using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using UpJira.McpServer.Jira;
using UpJira.McpServer.Tracking;

namespace UpJira.McpServer.Tools;

[McpServerToolType]
public class JiraTools(JiraClient jira, TrackingStore store)
{
    // El SDK de MCP sanitiza cualquier excepción que se escape de un método de tool y la reemplaza
    // por un mensaje genérico ("An error occurred invoking '...'") antes de que llegue a Claude —
    // el detalle real (ej. el error puntual que devuelve Jira) se pierde. Por eso ningún método de
    // acá deja escapar excepciones: las atrapamos y las devolvemos como texto normal en la
    // respuesta de la tool, así el modelo (y el usuario, si pregunta) ve el motivo real.
    private static async Task<string> RunAsync(Func<Task<object>> action)
    {
        try
        {
            var result = await action();
            return JsonSerializer.Serialize(result);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { ok = false, error = ex.Message });
        }
    }

    [McpServerTool(Name = "search_issues"), Description(
        "Busca issues de Jira por texto libre (se convierte en JQL 'text ~ \"...\"') o, si querés control total, " +
        "pasá directamente una consulta JQL en 'query'. Devolvé al usuario la key exacta del issue antes de cargar horas.")]
    public Task<string> SearchIssuesAsync(
        [Description("Texto a buscar (ej: 'bug login') o una consulta JQL completa (ej: 'project = ABC AND status = \"In Progress\"').")]
        string query,
        [Description("Máximo de resultados a devolver (default 10).")]
        int maxResults = 10,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var jql = LooksLikeJql(query) ? query : $"text ~ \"{EscapeJql(query)}\" ORDER BY updated DESC";
        return await jira.SearchIssuesAsync(jql, maxResults <= 0 ? 10 : maxResults, ct);
    });

    [McpServerTool(Name = "get_my_issues"), Description(
        "Lista los issues sin resolver asignados al usuario actual, ordenados por última actualización.")]
    public Task<string> GetMyIssuesAsync(
        [Description("Máximo de resultados a devolver (default 20).")]
        int maxResults = 20,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        const string jql = "assignee = currentUser() AND resolution = Unresolved ORDER BY updated DESC";
        return await jira.SearchIssuesAsync(jql, maxResults <= 0 ? 20 : maxResults, ct);
    });

    [McpServerTool(Name = "get_projects"), Description("Lista los proyectos de Jira visibles para el usuario actual.")]
    public Task<string> GetProjectsAsync(CancellationToken ct) => RunAsync(async () => await jira.GetProjectsAsync(ct));

    private static readonly TimeSpan ArgentinaOffset = TimeSpan.FromHours(-3);

    [McpServerTool(Name = "log_work", Destructive = false), Description(
        "Carga horas trabajadas (worklog) en un issue de Jira. Usá 'search_issues' o 'get_my_issues' antes si no " +
        "estás seguro de la key exacta del issue. El tiempo debe ir en formato Jira: '2h', '30m', '1h 30m', '1d'. " +
        "No completes 'comment' salvo que el usuario haya pedido explícitamente agregar una nota a esa carga — " +
        "por defecto dejalo sin especificar, no inventes una descripción del trabajo.")]
    public Task<string> LogWorkAsync(
        [Description("Key del issue, ej: 'PROJ-123'.")]
        string issueKey,
        [Description("Tiempo trabajado en formato Jira, ej: '2h', '30m', '1h 30m'.")]
        string timeSpent,
        [Description("Nota opcional sobre el trabajo realizado. Dejar sin especificar salvo pedido explícito del usuario.")]
        string? comment = null,
        [Description("Fecha del trabajo en formato yyyy-MM-dd. Si se omite, se usa la fecha de hoy (Argentina, UTC-3).")]
        string? date = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var nowArgentina = DateTimeOffset.UtcNow.ToOffset(ArgentinaOffset);
        var started = string.IsNullOrWhiteSpace(date)
            ? nowArgentina
            : new DateTimeOffset(DateOnly.ParseExact(date, "yyyy-MM-dd").ToDateTime(TimeOnly.FromDateTime(nowArgentina.DateTime)), ArgentinaOffset);

        await jira.LogWorkAsync(issueKey, timeSpent, comment, started, ct);
        try
        {
            // Actualiza las horas del día que muestra el widget de notas (no hace falta que falle la carga si no).
            var day = DateOnly.FromDateTime(started.DateTime);
            var minutes = await jira.GetMyLoggedMinutesByDayAsync(day, day, ct);
            store.SetJiraMinutes(new Dictionary<DateOnly, int> { [day] = minutes.GetValueOrDefault(day) });
        }
        catch
        {
            // Solo afecta lo que muestra el widget; se corrige en el próximo weekly_hours.
        }
        return new { ok = true, issueKey, timeSpent, date = started.ToString("yyyy-MM-dd") };
    });

    [McpServerTool(Name = "get_my_worklogs", ReadOnly = true), Description(
        "Devuelve las horas cargadas por el usuario actual en los últimos N días, agrupadas por issue.")]
    public Task<string> GetMyWorklogsAsync(
        [Description("Cantidad de días hacia atrás a consultar (default 7).")]
        int days = 7,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var window = days <= 0 ? 7 : days;
        var myAccountId = await jira.GetMyAccountIdAsync(ct);
        var jql = $"worklogAuthor = currentUser() AND worklogDate >= -{window}d ORDER BY updated DESC";
        var issues = await jira.SearchIssuesAsync(jql, 25, ct);

        var allEntries = new List<JiraWorklogEntry>();
        foreach (var issue in issues)
        {
            var entries = await jira.GetIssueWorklogsAsync(issue.Key, ct);
            allEntries.AddRange(entries.Where(e => e.AuthorAccountId == myAccountId));
        }

        return allEntries;
    });

    [McpServerTool(Name = "get_hours_logged_on_date", ReadOnly = true), Description(
        "Devuelve el total de horas que el usuario actual ya tiene cargadas en Jira (en TODOS los issues, no solo " +
        "uno) para una fecha puntual, más el detalle por issue. Usala ANTES de cargar horas nuevas ese día para " +
        "chequear que no se pase de las 8h diarias — sumá vos mismo las horas que vayas cargando dentro del mismo " +
        "lote sin volver a llamar esta tool para el mismo día, así evitás demoras y no hace falta reconsultar.")]
    public Task<string> GetHoursLoggedOnDateAsync(
        [Description("Fecha a consultar en formato yyyy-MM-dd.")]
        string date,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var parsedDate = DateOnly.ParseExact(date, "yyyy-MM-dd");
        var (totalHours, entries) = await jira.GetHoursLoggedOnDateAsync(parsedDate, ct);
        return new { date, totalHours, remainingToEightHours = Math.Max(0, 8 - totalHours), entries };
    });

    [McpServerTool(Name = "get_subtask_types", ReadOnly = true), Description(
        "Lista los tipos de subtarea que se pueden crear en un proyecto de Jira (ej: 'Subtask', 'Subtarea', o " +
        "tipos custom del proyecto). Usala si no sabés con certeza qué tipo pasarle a 'create_subtask' en vez de " +
        "asumir 'Subtask'/'Subtarea' a ciegas. Pasá 'projectKey' si lo sabés, o 'issueKey' de cualquier issue de " +
        "ese proyecto (por ejemplo la tarea padre) para que la tool resuelva el proyecto sola.")]
    public Task<string> GetSubtaskTypesAsync(
        [Description("Key del proyecto, ej: 'PROJ'. Opcional si pasás 'issueKey'.")]
        string? projectKey = null,
        [Description("Key de cualquier issue del proyecto (ej: la tarea padre 'PROJ-123'). Opcional si pasás 'projectKey'.")]
        string? issueKey = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(projectKey) && string.IsNullOrWhiteSpace(issueKey))
            throw new ArgumentException("Necesito 'projectKey' o 'issueKey' para saber de qué proyecto consultar los tipos.");

        var resolvedProjectKey = string.IsNullOrWhiteSpace(projectKey)
            ? await jira.GetProjectKeyForIssueAsync(issueKey!, ct)
            : projectKey;

        var types = await jira.GetSubtaskTypesAsync(resolvedProjectKey, ct);
        return new { projectKey = resolvedProjectKey, subtaskTypes = types };
    });

    [McpServerTool(Name = "create_subtask", Destructive = false), Description(
        "Crea una subtarea dentro de un issue padre de Jira — o, si el padre YA tiene una subtarea con exactamente " +
        "el mismo nombre, reusa esa en vez de duplicarla (esto lo maneja la tool sola, no hace falta chequear con " +
        "'get_subtasks' antes; fijate en 'wasCreated' de la respuesta para saber si se creó una nueva o se reusó " +
        "una existente). Necesita la key exacta del issue padre (ej: 'PROJ-123') — si el usuario no la dio, " +
        "preguntásela antes de llamar esta tool, no la inventes ni asumas cuál es. También necesita el tipo de " +
        "subtarea exacto — si no te lo especificaron y no estás seguro de cuáles existen en el proyecto, usá " +
        "'get_subtask_types' antes en vez de asumir 'Subtask'/'Subtarea' a ciegas — y un nombre/resumen para la " +
        "subtarea. Las subtareas NUEVAS quedan asignadas automáticamente al usuario actual (no hace falta pasar " +
        "assignee, la tool lo hace sola). Si Jira rechaza la creación, la respuesta trae 'ok:false' y 'error' con " +
        "el motivo puntual — mostráselo al usuario, no digas que fue un error genérico.")]
    public Task<string> CreateSubtaskAsync(
        [Description("Key del issue padre, ej: 'PROJ-123'.")]
        string parentIssueKey,
        [Description("Nombre del tipo de subtarea en Jira, ej: 'Subtask' o 'Subtarea'.")]
        string subtaskType,
        [Description("Nombre/resumen de la subtarea a crear o reusar.")]
        string summary,
        [Description("Descripción de la subtarea. Si no te dieron una, dejala en '-' (default), no la inventes.")]
        string description = "-",
        [Description(
            "Estimación de tiempo para la subtarea, mismo formato que las horas (ej: '2h', '30m'). Pasala SOLO " +
            "si en esta misma operación vas a cargar horas de trabajo en la subtarea con 'log_work' — usá EL " +
            "MISMO valor que le vas a pasar ahí. Si no vas a cargar horas ahora (por ejemplo, si solo te piden " +
            "crear la subtarea), dejala sin especificar.")]
        string? estimate = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var result = await jira.CreateSubtaskAsync(parentIssueKey, subtaskType, summary, description, estimate, ct);
        return new
        {
            ok = true,
            parentIssueKey,
            subtaskKey = result.Key,
            summary = result.Summary,
            wasCreated = result.WasCreated,
        };
    });

    [McpServerTool(Name = "get_subtasks", ReadOnly = true), Description(
        "Lista las subtareas de un issue padre de Jira junto con su estado actual. Necesita la key exacta del " +
        "issue padre — si el usuario no la especificó, preguntásela en vez de asumir cuál es.")]
    public Task<string> GetSubtasksAsync(
        [Description("Key del issue padre, ej: 'PROJ-123'.")]
        string parentIssueKey,
        CancellationToken ct = default) => RunAsync(async () => await jira.GetSubtasksAsync(parentIssueKey, ct));

    private static bool LooksLikeJql(string query) =>
        query.Contains('=') || query.Contains(" AND ", StringComparison.OrdinalIgnoreCase) || query.Contains(" ORDER BY ", StringComparison.OrdinalIgnoreCase);

    internal static string EscapeJql(string text) => text.Replace("\"", "\\\"");
}
