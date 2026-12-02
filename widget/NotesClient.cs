using System.Net.Http;
using System.Net.Http.Json;

namespace UpJira.Widget;

public record NoteDto(string Text, string Kind);
public record NoteDayDto(DateOnly Day, int? JiraMinutes, List<NoteDto> Notes);

// Habla con el servicio local de UpJira (http://localhost:5100/api/notes): las notas viven en su SQLite, la
// misma que usa /horas-jira, así la carga semanal las toma sin pasos extra.
public sealed class NotesClient : IDisposable
{
    // Sin proxy: el proxy corporativo del sistema también intercepta localhost y la llamada se queda colgada.
    private readonly HttpClient _http = new(new HttpClientHandler { UseProxy = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:5100/"),
        Timeout = TimeSpan.FromSeconds(5),
    };

    public NotesClient() => _http.DefaultRequestHeaders.Add("X-UpJira-Widget", "1");

    public async Task<List<NoteDayDto>> GetAsync(DateOnly from, DateOnly to) =>
        await _http.GetFromJsonAsync<List<NoteDayDto>>($"api/notes?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}") ?? [];

    public Task AddAsync(DateOnly day, string text) => SendAsync(_http.PostAsJsonAsync("api/notes", new { day, text }));

    public Task UpdateAsync(DateOnly day, string oldText, string text) =>
        SendAsync(_http.PutAsJsonAsync("api/notes", new { day, oldText, text }));

    public Task DeleteAsync(DateOnly day, string text) => SendAsync(_http.PostAsJsonAsync("api/notes/delete", new { day, text }));

    private static async Task SendAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(await response.Content.ReadAsStringAsync() is { Length: > 0 } body ? body.Trim('"') : response.ReasonPhrase);
    }

    public void Dispose() => _http.Dispose();
}
