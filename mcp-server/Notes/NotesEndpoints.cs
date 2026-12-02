using UpJira.McpServer.Tracking;

namespace UpJira.McpServer.Notes;

public record NoteDto(string Text, string Kind);
public record NoteDayDto(DateOnly Day, int? JiraMinutes, IReadOnlyList<NoteDto> Notes);
public record AddNoteRequest(DateOnly Day, string Text);
public record UpdateNoteRequest(DateOnly Day, string OldText, string Text);
public record DeleteNoteRequest(DateOnly Day, string Text);

// API local del widget de notas (libreta). Solo escucha en localhost; además exige el header X-UpJira-Widget,
// que un navegador no puede mandar a otro origen sin preflight CORS (y acá no hay CORS): así una página web
// abierta no puede escribir notas por su cuenta.
public static class NotesEndpoints
{
    public const string Header = "X-UpJira-Widget";

    public static void MapNotes(this WebApplication app)
    {
        var group = app.MapGroup("/api/notes").AddEndpointFilter(async (context, next) =>
            context.HttpContext.Request.Headers.ContainsKey(Header) ? await next(context) : Results.StatusCode(403));

        group.MapGet("", (DateOnly from, DateOnly to, TrackingStore store) =>
        {
            if (to < from || to.DayNumber - from.DayNumber > 62) return Results.BadRequest("rango inválido (máx. 62 días)");
            var notes = store.GetNotes(from, to);
            var jira = store.GetJiraMinutes(from, to);
            var days = notes.Select(n => n.Day).Concat(jira.Keys).Distinct()
                .OrderByDescending(d => d)
                .Select(d => new NoteDayDto(
                    d, jira.TryGetValue(d, out var m) ? m : null,
                    notes.Where(n => n.Day == d).Select(n => new NoteDto(n.Text, n.Kind)).ToList()))
                .ToList();
            return Results.Ok(days);
        });

        group.MapPost("", (AddNoteRequest request, TrackingStore store) =>
            string.IsNullOrWhiteSpace(request.Text)
                ? Results.BadRequest("nota vacía")
                : store.AddNote(request.Day, Clean(request.Text), DayNote.Notebook) ? Results.Ok() : Results.Conflict("ya existe"));

        group.MapPut("", (UpdateNoteRequest request, TrackingStore store) =>
            string.IsNullOrWhiteSpace(request.Text)
                ? Results.BadRequest("nota vacía")
                : store.UpdateNote(request.Day, request.OldText, Clean(request.Text)) ? Results.Ok() : Results.NotFound());

        group.MapPost("/delete", (DeleteNoteRequest request, TrackingStore store) =>
            store.DeleteNote(request.Day, request.Text) ? Results.Ok() : Results.NotFound());
    }

    // Una nota por línea de la libreta: sin saltos ni el guion inicial que se escribe por costumbre.
    private static string Clean(string text) => text.ReplaceLineEndings(" ").Trim().TrimStart('-', '•', ' ').Trim();
}
