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
    private record SearchIssueStatus(string Name);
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
}
