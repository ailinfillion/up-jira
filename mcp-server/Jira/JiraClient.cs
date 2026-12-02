using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UpJira.McpServer.Jira;

public record JiraIssueSummary(string Key, string Summary, string? Status, string? ProjectKey);
public record JiraProjectSummary(string Key, string Name);
public record JiraWorklogEntry(string IssueKey, string TimeSpent, long TimeSpentSeconds, string? Started, string? Comment, string? AuthorAccountId);
public record JiraSubtaskSummary(string Key, string Summary, string? Status, string? IssueType);
public record JiraSubtaskCreateResult(string Key, string Summary, bool WasCreated);
public record JiraIssueTypeSummary(string Id, string Name);
public record JiraIssueRef(string Key, string? Summary, string? IssueType);
public record JiraWorkItem(
    string Key, string Summary, string? Status, string? StatusCategory, string? IssueType, JiraIssueRef? Parent,
    long OriginalEstimateSeconds, long TimeSpentSeconds);
public record JiraTransition(string Id, string Name, string? ToStatus, string? ToCategory);
public record JiraIssueContext(string Key, string Summary, string? Status, string? IssueType, string? Assignee, JiraIssueRef? Parent);
public record JiraSprint(long Id, string Name, string State, DateOnly? Start, DateOnly? End);
// Para el resumen de sprint: estimación y tiempo empleado agregados (la HU suma los de sus subtareas).
public record JiraSprintItem(
    string Key, string Summary, string? Status, string? StatusCategory, string? IssueType, bool IsSubtask, JiraIssueRef? Parent,
    string? AssigneeAccountId, string? Assignee, long OriginalEstimateSeconds, long TimeSpentSeconds,
    IReadOnlyList<JiraSprint> Sprints);

public class JiraClient(IHttpClientFactory httpClientFactory, JiraRequestContext requestContext)
{
    private HttpClient CreateClient()
    {
        var client = httpClientFactory.CreateClient("Jira");
        client.BaseAddress = new Uri(requestContext.SiteUrl.TrimEnd('/') + "/");

        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{requestContext.Email}:{requestContext.ApiToken}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", basic);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public async Task<IReadOnlyList<JiraIssueSummary>> SearchIssuesAsync(string jql, int maxResults, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync("rest/api/3/search/jql", new
        {
            jql,
            maxResults,
            fields = new[] { "summary", "status", "project" },
        }, ct);

        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<SearchResponse>(cancellationToken: ct)
            ?? new SearchResponse([]);

        return payload.Issues
            .Select(i => new JiraIssueSummary(i.Key, i.Fields.Summary, i.Fields.Status?.Name, i.Fields.Project?.Key))
            .ToList();
    }

    public async Task<IReadOnlyList<JiraProjectSummary>> GetProjectsAsync(CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.GetAsync("rest/api/3/project/search?maxResults=50", ct);
        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<ProjectSearchResponse>(cancellationToken: ct)
            ?? new ProjectSearchResponse([]);

        return payload.Values.Select(p => new JiraProjectSummary(p.Key, p.Name)).ToList();
    }

    public async Task<string> LogWorkAsync(string issueKey, string timeSpent, string? comment, DateTimeOffset started, CancellationToken ct)
    {
        using var client = CreateClient();

        var adfComment = BuildAdfDoc(comment);

        var offset = started.ToString("zzz").Replace(":", "");
        var startedFormatted = started.ToString("yyyy-MM-ddTHH:mm:ss.fff") + offset;

        var body = new Dictionary<string, object?>
        {
            ["timeSpent"] = timeSpent,
            ["started"] = startedFormatted,
        };
        if (adfComment is not null) body["comment"] = adfComment;

        var response = await client.PostAsJsonAsync($"rest/api/3/issue/{Uri.EscapeDataString(issueKey)}/worklog", body, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadAsStringAsync(ct);
    }

    public async Task<IReadOnlyList<JiraWorklogEntry>> GetIssueWorklogsAsync(string issueKey, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.GetAsync($"rest/api/3/issue/{Uri.EscapeDataString(issueKey)}/worklog", ct);
        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<WorklogListResponse>(cancellationToken: ct)
            ?? new WorklogListResponse([]);

        return payload.Worklogs
            .Select(w => new JiraWorklogEntry(issueKey, w.TimeSpent, w.TimeSpentSeconds, w.Started, ExtractPlainText(w.Comment), w.Author?.AccountId))
            .ToList();
    }

    public async Task<(double TotalHours, IReadOnlyList<JiraWorklogEntry> Entries)> GetHoursLoggedOnDateAsync(DateOnly date, CancellationToken ct)
    {
        var myAccountId = await GetMyAccountIdAsync(ct);

        var dateStr = date.ToString("yyyy-MM-dd");
        var jql = $"worklogAuthor = currentUser() AND worklogDate = \"{dateStr}\"";
        var issues = await SearchIssuesAsync(jql, 50, ct);

        var entries = new List<JiraWorklogEntry>();
        foreach (var issue in issues)
        {
            var worklogs = await GetIssueWorklogsAsync(issue.Key, ct);
            entries.AddRange(worklogs.Where(w =>
                w.AuthorAccountId == myAccountId &&
                w.Started is not null &&
                w.Started.StartsWith(dateStr, StringComparison.Ordinal)));
        }

        var totalHours = entries.Sum(e => e.TimeSpentSeconds) / 3600.0;
        return (totalHours, entries);
    }

    // Minutos ya cargados por el usuario actual en un rango, por día. Una sola búsqueda JQL para todo el rango
    // (en vez de una por día) y después los worklogs de cada issue encontrado.
    public async Task<Dictionary<DateOnly, int>> GetMyLoggedMinutesByDayAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var myAccountId = await GetMyAccountIdAsync(ct);
        var jql = $"worklogAuthor = currentUser() AND worklogDate >= \"{from:yyyy-MM-dd}\" AND worklogDate <= \"{to:yyyy-MM-dd}\"";
        var issues = await SearchIssuesAsync(jql, 100, ct);

        var minutesByDay = new Dictionary<DateOnly, int>();
        foreach (var issue in issues)
        {
            foreach (var worklog in await GetIssueWorklogsAsync(issue.Key, ct))
            {
                if (worklog.AuthorAccountId != myAccountId || worklog.Started is null || worklog.Started.Length < 10) continue;
                if (!DateOnly.TryParseExact(worklog.Started[..10], "yyyy-MM-dd", out var day) || day < from || day > to) continue;
                minutesByDay[day] = minutesByDay.GetValueOrDefault(day) + (int)(worklog.TimeSpentSeconds / 60);
            }
        }
        return minutesByDay;
    }

    // Búsqueda con contexto para decidir dónde cargar: tipo, estado, responsable y padre de cada issue, más el
    // padre del padre (subtarea → tarea → épica) resuelto en una segunda búsqueda agrupada.
    public async Task<IReadOnlyList<(JiraIssueContext Issue, JiraIssueRef? GrandParent)>> SearchWithContextAsync(
        string jql, int maxResults, CancellationToken ct)
    {
        var issues = await SearchContextAsync(jql, maxResults, ct);

        var parentKeys = issues.Where(i => i.Parent is not null).Select(i => i.Parent!.Key).Distinct().ToList();
        var grandParents = new Dictionary<string, JiraIssueRef?>();
        if (parentKeys.Count > 0)
        {
            var parents = await SearchContextAsync($"key in ({string.Join(',', parentKeys)})", parentKeys.Count, ct);
            foreach (var parent in parents) grandParents[parent.Key] = parent.Parent;
        }

        return issues
            .Select(i => (i, i.Parent is null ? null : grandParents.GetValueOrDefault(i.Parent.Key)))
            .ToList();
    }

    private async Task<IReadOnlyList<JiraIssueContext>> SearchContextAsync(string jql, int maxResults, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync("rest/api/3/search/jql", new
        {
            jql,
            maxResults,
            fields = new[] { "summary", "status", "issuetype", "assignee", "parent" },
        }, ct);
        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<ContextSearchResponse>(cancellationToken: ct)
            ?? new ContextSearchResponse([]);

        return payload.Issues
            .Select(i => new JiraIssueContext(
                i.Key, i.Fields.Summary, i.Fields.Status?.Name, i.Fields.Issuetype?.Name, i.Fields.Assignee?.DisplayName,
                i.Fields.Parent is null ? null : new JiraIssueRef(i.Fields.Parent.Key, i.Fields.Parent.Fields?.Summary, i.Fields.Parent.Fields?.Issuetype?.Name)))
            .ToList();
    }

    public async Task<string> GetMyAccountIdAsync(CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.GetAsync("rest/api/3/myself", ct);
        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<MyselfResponse>(cancellationToken: ct)
            ?? throw new InvalidOperationException("No se pudo identificar al usuario actual en Jira.");
        return payload.AccountId;
    }

    // Get-or-create: si el padre ya tiene una subtarea con el mismo nombre (exacto, sin
    // mayúsculas/espacios de más), reusa esa en vez de duplicar. Las subtareas NUEVAS se asignan
    // automáticamente al usuario actual (el mismo dueño del token que está cargando las horas) y,
    // si se pasó estimación, se les carga como "Original estimate".
    public async Task<JiraSubtaskCreateResult> CreateSubtaskAsync(
        string parentIssueKey, string subtaskType, string summary, string? description, string? estimate, CancellationToken ct)
    {
        var existing = await GetSubtasksAsync(parentIssueKey, ct);
        var match = existing.FirstOrDefault(s =>
            string.Equals(s.Summary.Trim(), summary.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            return new JiraSubtaskCreateResult(match.Key, match.Summary, WasCreated: false);
        }

        var projectKey = await GetProjectKeyForIssueAsync(parentIssueKey, ct);
        var myAccountId = await GetMyAccountIdAsync(ct);

        using var client = CreateClient();

        var fields = new Dictionary<string, object?>
        {
            ["project"] = new { key = projectKey },
            ["parent"] = new { key = parentIssueKey },
            ["issuetype"] = new { name = subtaskType },
            ["summary"] = summary,
            ["assignee"] = new { accountId = myAccountId },
        };
        var adfDescription = BuildAdfDoc(description);
        if (adfDescription is not null) fields["description"] = adfDescription;
        if (!string.IsNullOrWhiteSpace(estimate))
            fields["timetracking"] = new { originalEstimate = estimate };

        var response = await client.PostAsJsonAsync("rest/api/3/issue", new { fields }, ct);
        await EnsureSuccessAsync(response, ct);
        var created = await response.Content.ReadFromJsonAsync<CreatedIssueResponse>(cancellationToken: ct)
            ?? throw new InvalidOperationException("Jira no devolvió la subtarea creada.");

        return new JiraSubtaskCreateResult(created.Key, summary, WasCreated: true);
    }

    public async Task<string> GetProjectKeyForIssueAsync(string issueKey, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.GetAsync($"rest/api/3/issue/{Uri.EscapeDataString(issueKey)}?fields=project", ct);
        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<IssueProjectResponse>(cancellationToken: ct)
            ?? throw new InvalidOperationException($"No se pudo leer el proyecto del issue {issueKey}.");
        return payload.Fields.Project.Key;
    }

    public async Task<IReadOnlyList<JiraIssueTypeSummary>> GetSubtaskTypesAsync(string projectKey, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.GetAsync(
            $"rest/api/3/issue/createmeta/{Uri.EscapeDataString(projectKey)}/issuetypes?maxResults=50", ct);
        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<CreateMetaIssueTypesResponse>(cancellationToken: ct)
            ?? new CreateMetaIssueTypesResponse([]);

        return payload.IssueTypes
            .Where(t => t.Subtask)
            .Select(t => new JiraIssueTypeSummary(t.Id, t.Name))
            .ToList();
    }

    public async Task<IReadOnlyList<JiraSubtaskSummary>> GetSubtasksAsync(string parentIssueKey, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.GetAsync(
            $"rest/api/3/issue/{Uri.EscapeDataString(parentIssueKey)}?fields=subtasks", ct);
        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<IssueSubtasksResponse>(cancellationToken: ct)
            ?? throw new InvalidOperationException($"No se pudo leer las subtareas de {parentIssueKey}.");

        return payload.Fields.Subtasks
            .Select(s => new JiraSubtaskSummary(s.Key, s.Fields.Summary, s.Fields.Status?.Name, s.Fields.Issuetype?.Name))
            .ToList();
    }

    // Issues con estado (y su categoría: new = pendiente, indeterminate = en curso, done = terminado), tipo,
    // padre y tiempos. Base de la sincronización de estados de la semana.
    public async Task<IReadOnlyList<JiraWorkItem>> GetWorkItemsAsync(string jql, int maxResults, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync("rest/api/3/search/jql", new
        {
            jql,
            maxResults,
            fields = new[] { "summary", "status", "issuetype", "parent", "timetracking" },
        }, ct);
        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<WorkItemSearchResponse>(cancellationToken: ct)
            ?? new WorkItemSearchResponse([]);

        return payload.Issues
            .Select(i => new JiraWorkItem(
                i.Key, i.Fields.Summary, i.Fields.Status?.Name, i.Fields.Status?.StatusCategory?.Key, i.Fields.Issuetype?.Name,
                i.Fields.Parent is null ? null : new JiraIssueRef(i.Fields.Parent.Key, i.Fields.Parent.Fields?.Summary, i.Fields.Parent.Fields?.Issuetype?.Name),
                i.Fields.Timetracking?.OriginalEstimateSeconds ?? 0, i.Fields.Timetracking?.TimeSpentSeconds ?? 0))
            .ToList();
    }

    // Minutos cargados por el usuario actual en un rango, por issue (una búsqueda JQL + los worklogs de cada issue).
    public async Task<Dictionary<string, int>> GetMyLoggedMinutesByIssueAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var myAccountId = await GetMyAccountIdAsync(ct);
        var jql = $"worklogAuthor = currentUser() AND worklogDate >= \"{from:yyyy-MM-dd}\" AND worklogDate <= \"{to:yyyy-MM-dd}\"";
        var issues = await SearchIssuesAsync(jql, 200, ct);

        var minutesByIssue = new Dictionary<string, int>();
        foreach (var issue in issues)
        {
            foreach (var worklog in await GetIssueWorklogsAsync(issue.Key, ct))
            {
                if (worklog.AuthorAccountId != myAccountId || worklog.Started is null || worklog.Started.Length < 10) continue;
                if (!DateOnly.TryParseExact(worklog.Started[..10], "yyyy-MM-dd", out var day) || day < from || day > to) continue;
                minutesByIssue[issue.Key] = minutesByIssue.GetValueOrDefault(issue.Key) + (int)(worklog.TimeSpentSeconds / 60);
            }
        }
        return minutesByIssue;
    }

    // El campo Sprint es custom (el id cambia en cada sitio, p. ej. customfield_10020): se busca por su tipo una vez y se recuerda.
    private static readonly Dictionary<string, string> SprintFieldBySite = [];

    private async Task<string> GetSprintFieldIdAsync(CancellationToken ct)
    {
        lock (SprintFieldBySite)
            if (SprintFieldBySite.TryGetValue(requestContext.SiteUrl, out var cached)) return cached;

        using var client = CreateClient();
        var response = await client.GetAsync("rest/api/3/field", ct);
        await EnsureSuccessAsync(response, ct);
        var fields = await response.Content.ReadFromJsonAsync<List<FieldValue>>(cancellationToken: ct) ?? [];
        var id = fields.FirstOrDefault(f => f.Schema?.Custom == "com.pyxis.greenhopper.jira:gh-sprint")?.Id
            ?? throw new InvalidOperationException("Jira no tiene el campo Sprint (¿el proyecto usa tableros Scrum?).");
        lock (SprintFieldBySite) SprintFieldBySite[requestContext.SiteUrl] = id;
        return id;
    }

    public async Task<IReadOnlyList<JiraSprintItem>> GetSprintItemsAsync(string jql, int maxResults, CancellationToken ct)
    {
        var sprintField = await GetSprintFieldIdAsync(ct);
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync("rest/api/3/search/jql", new
        {
            jql,
            maxResults,
            fields = new[] { "summary", "status", "issuetype", "parent", "assignee", "aggregatetimeoriginalestimate", "aggregatetimespent", sprintField },
        }, ct);
        await EnsureSuccessAsync(response, ct);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);

        var items = new List<JiraSprintItem>();
        if (!document.RootElement.TryGetProperty("issues", out var issues)) return items;
        foreach (var issue in issues.EnumerateArray())
        {
            var f = issue.GetProperty("fields");
            var parent = Obj(f, "parent");
            var parentFields = parent is null ? null : Obj(parent.Value, "fields");
            var assignee = Obj(f, "assignee");
            var status = Obj(f, "status");
            var category = status is null ? null : Obj(status.Value, "statusCategory");
            var type = Obj(f, "issuetype");
            var parentType = parentFields is null ? null : Obj(parentFields.Value, "issuetype");
            items.Add(new JiraSprintItem(
                issue.GetProperty("key").GetString()!,
                Str(f, "summary") ?? "",
                status is null ? null : Str(status.Value, "name"),
                category is null ? null : Str(category.Value, "key"),
                type is null ? null : Str(type.Value, "name"),
                type is not null && type.Value.TryGetProperty("subtask", out var isSubtask) && isSubtask.ValueKind == JsonValueKind.True,
                parent is null ? null : new JiraIssueRef(Str(parent.Value, "key")!,
                    parentFields is null ? null : Str(parentFields.Value, "summary"),
                    parentType is null ? null : Str(parentType.Value, "name")),
                assignee is null ? null : Str(assignee.Value, "accountId"),
                assignee is null ? null : Str(assignee.Value, "displayName"),
                Long(f, "aggregatetimeoriginalestimate"),
                Long(f, "aggregatetimespent"),
                ParseSprints(f, sprintField)));
        }
        return items;
    }

    private static IReadOnlyList<JiraSprint> ParseSprints(JsonElement fields, string sprintField)
    {
        if (!fields.TryGetProperty(sprintField, out var value) || value.ValueKind != JsonValueKind.Array) return [];
        return value.EnumerateArray()
            .Where(s => s.ValueKind == JsonValueKind.Object)
            .Select(s => new JiraSprint(
                s.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number ? id.GetInt64() : 0,
                Str(s, "name") ?? "",
                Str(s, "state") ?? "",
                Day(Str(s, "startDate")),
                Day(Str(s, "endDate"))))
            .ToList();
    }

    private static DateOnly? Day(string? iso) =>
        iso is { Length: >= 10 } && DateOnly.TryParseExact(iso[..10], "yyyy-MM-dd", out var day) ? day : null;

    private static JsonElement? Obj(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    public async Task<IReadOnlyList<JiraTransition>> GetTransitionsAsync(string issueKey, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.GetAsync($"rest/api/3/issue/{Uri.EscapeDataString(issueKey)}/transitions", ct);
        await EnsureSuccessAsync(response, ct);
        var payload = await response.Content.ReadFromJsonAsync<TransitionsResponse>(cancellationToken: ct)
            ?? new TransitionsResponse([]);

        return payload.Transitions
            .Select(t => new JiraTransition(t.Id, t.Name, t.To?.Name, t.To?.StatusCategory?.Key))
            .ToList();
    }

    public async Task TransitionAsync(string issueKey, string transitionId, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync(
            $"rest/api/3/issue/{Uri.EscapeDataString(issueKey)}/transitions", new { transition = new { id = transitionId } }, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task SetOriginalEstimateAsync(string issueKey, string estimate, CancellationToken ct)
    {
        using var client = CreateClient();
        var response = await client.PutAsJsonAsync(
            $"rest/api/3/issue/{Uri.EscapeDataString(issueKey)}", new { fields = new { timetracking = new { originalEstimate = estimate } } }, ct);
        await EnsureSuccessAsync(response, ct);
    }

    private static object? BuildAdfDoc(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? null
            : new
            {
                type = "doc",
                version = 1,
                content = new object[]
                {
                    new
                    {
                        type = "paragraph",
                        content = new object[] { new { type = "text", text } },
                    },
                },
            };

    private static string? ExtractPlainText(JsonElement? comment)
    {
        if (comment is null || comment.Value.ValueKind != JsonValueKind.Object) return null;
        if (!comment.Value.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return null;

        var texts = new List<string>();
        foreach (var block in content.EnumerateArray())
        {
            if (!block.TryGetProperty("content", out var inline) || inline.ValueKind != JsonValueKind.Array) continue;
            foreach (var node in inline.EnumerateArray())
            {
                if (node.TryGetProperty("text", out var text)) texts.Add(text.GetString() ?? "");
            }
        }
        return texts.Count == 0 ? null : string.Join(" ", texts);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        throw new InvalidOperationException($"Jira respondió {(int)response.StatusCode} {response.ReasonPhrase}: {body}");
    }

    private record SearchResponse(IReadOnlyList<SearchIssue> Issues);
    private record SearchIssue(string Key, SearchIssueFields Fields);
    private record SearchIssueFields(string Summary, SearchIssueStatus? Status, SearchIssueProject? Project);
    private record SearchIssueStatus(string Name, [property: JsonPropertyName("statusCategory")] StatusCategoryValue? StatusCategory = null);
    private record StatusCategoryValue([property: JsonPropertyName("key")] string Key);

    private record WorkItemSearchResponse(IReadOnlyList<WorkItemIssue> Issues);
    private record WorkItemIssue(string Key, WorkItemFields Fields);
    private record WorkItemFields(string Summary, SearchIssueStatus? Status, SubtaskIssueType? Issuetype, ContextParent? Parent, TimetrackingValue? Timetracking);
    private record TimetrackingValue(
        [property: JsonPropertyName("originalEstimateSeconds")] long? OriginalEstimateSeconds,
        [property: JsonPropertyName("timeSpentSeconds")] long? TimeSpentSeconds);

    private record TransitionsResponse(IReadOnlyList<TransitionValue> Transitions);
    private record TransitionValue(string Id, string Name, SearchIssueStatus? To);
    private record SearchIssueProject(string Key);

    private record ProjectSearchResponse(IReadOnlyList<ProjectValue> Values);
    private record ProjectValue(string Key, string Name);

    private record WorklogListResponse(IReadOnlyList<WorklogValue> Worklogs);
    private record WorklogValue(
        [property: JsonPropertyName("timeSpent")] string TimeSpent,
        [property: JsonPropertyName("timeSpentSeconds")] long TimeSpentSeconds,
        [property: JsonPropertyName("started")] string? Started,
        [property: JsonPropertyName("comment")] JsonElement? Comment,
        [property: JsonPropertyName("author")] WorklogAuthor? Author);
    private record WorklogAuthor([property: JsonPropertyName("accountId")] string AccountId);

    private record FieldValue(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("schema")] FieldSchema? Schema);
    private record FieldSchema([property: JsonPropertyName("custom")] string? Custom);

    private record MyselfResponse([property: JsonPropertyName("accountId")] string AccountId);

    private record IssueProjectResponse(IssueProjectFields Fields);
    private record IssueProjectFields(SearchIssueProject Project);

    private record CreateMetaIssueTypesResponse(IReadOnlyList<CreateMetaIssueType> IssueTypes);
    private record CreateMetaIssueType(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("subtask")] bool Subtask);

    private record CreatedIssueResponse(string Id, string Key);

    private record IssueSubtasksResponse(IssueSubtasksFields Fields);
    private record IssueSubtasksFields(IReadOnlyList<SubtaskValue> Subtasks);
    private record SubtaskValue(string Key, SubtaskFields Fields);
    private record SubtaskFields(string Summary, SearchIssueStatus? Status, SubtaskIssueType? Issuetype);
    private record SubtaskIssueType(string Name);

    private record ContextSearchResponse(IReadOnlyList<ContextIssue> Issues);
    private record ContextIssue(string Key, ContextFields Fields);
    private record ContextFields(string Summary, SearchIssueStatus? Status, SubtaskIssueType? Issuetype, ContextUser? Assignee, ContextParent? Parent);
    private record ContextUser(string? DisplayName);
    private record ContextParent(string Key, ContextParentFields? Fields);
    private record ContextParentFields(string? Summary, SubtaskIssueType? Issuetype);
}
