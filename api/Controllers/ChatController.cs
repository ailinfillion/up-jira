using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UpJira.Api.Data;
using UpJira.Api.Entities;
using UpJira.Api.Services;

namespace UpJira.Api.Controllers;

public record SendMessageRequest(Guid SessionId, string Message, bool IsBatch = false);

[ApiController]
[Authorize]
[Route("api/chat")]
public class ChatController(
    UpJiraDbContext db,
    JiraConnectionService jiraConnections,
    ClaudeAgentService claude) : ControllerBase
{
    private const int HistoryTurns = 20;

    // "(KEY-123) ... 30m" — la firma del formato columnar de carga de horas. Si aparece sin venir
    // marcado como IsBatch, es que lo escribieron/pegaron en el chat común en vez de usar el botón
    // dedicado. Esto se decide en código, no le pedimos a Claude que lo juzgue — más confiable que
    // depender de que la respetue en medio de una conversación con turnos previos.
    private static readonly Regex BatchLinePattern = new(
        @"\([A-Za-z][A-Za-z0-9]*-\d+\)\s*[\d.,]+\s*(h|m)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string BatchFormatRedirectMessage =
        "Ese formato (subtarea, tarea entre paréntesis, horas, tipo entre paréntesis) se carga con el " +
        "botón dedicado — el ícono al lado del input (\"Cargar listado de horas\"). Tiene su propio paso " +
        "de revisión antes de mandar, pensado justo para este tipo de carga.";

    [HttpGet("sessions")]
    public async Task<IActionResult> ListSessions(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var sessions = await db.ChatSessions
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new { s.Id, s.Title, s.CreatedAt })
            .ToListAsync(ct);

        return Ok(sessions);
    }

    [HttpPost("sessions")]
    public async Task<IActionResult> CreateSession(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var session = new ChatSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = ArgentinaTime.FullDateLabel(ArgentinaTime.Now),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.ChatSessions.Add(session);
        await db.SaveChangesAsync(ct);

        return Ok(new { session.Id, session.Title, session.CreatedAt });
    }

    [HttpDelete("sessions/{sessionId:guid}")]
    public async Task<IActionResult> DeleteSession(Guid sessionId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var session = await db.ChatSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
        if (session is null) return NotFound();

        db.ChatSessions.Remove(session);
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    [HttpGet("sessions/{sessionId:guid}/messages")]
    public async Task<IActionResult> SessionMessages(Guid sessionId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var owns = await db.ChatSessions.AnyAsync(s => s.Id == sessionId && s.UserId == userId, ct);
        if (!owns) return NotFound();

        var messages = await db.ChatMessages
            .Where(m => m.ChatSessionId == sessionId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new { m.Id, Role = m.Role.ToString(), m.Content, m.CreatedAt })
            .ToListAsync(ct);

        return Ok(messages);
    }

    [HttpPost]
    public async Task<IActionResult> Send([FromBody] SendMessageRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
            return BadRequest(new { error = "El mensaje no puede estar vacío." });

        var userId = User.GetUserId();

        var session = await db.ChatSessions.FirstOrDefaultAsync(s => s.Id == request.SessionId && s.UserId == userId, ct);
        if (session is null)
            return NotFound(new { error = "La conversación no existe." });

        if (!request.IsBatch && BatchLinePattern.IsMatch(request.Message))
        {
            db.ChatMessages.Add(new ChatMessage
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ChatSessionId = session.Id,
                Role = ChatRole.User,
                Content = request.Message,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            db.ChatMessages.Add(new ChatMessage
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ChatSessionId = session.Id,
                Role = ChatRole.Assistant,
                Content = BatchFormatRedirectMessage,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);

            return Ok(new { reply = BatchFormatRedirectMessage });
        }

        ActiveJiraContext jira;
        try
        {
            jira = await jiraConnections.GetActiveContextAsync(userId, ct);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }

        var history = await db.ChatMessages
            .Where(m => m.ChatSessionId == session.Id)
            .OrderByDescending(m => m.CreatedAt)
            .Take(HistoryTurns)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new ChatTurn(m.Role == ChatRole.User, m.Content))
            .ToListAsync(ct);

        var userMessage = new ChatMessage
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ChatSessionId = session.Id,
            Role = ChatRole.User,
            Content = request.Message,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.ChatMessages.Add(userMessage);

        string reply;
        try
        {
            reply = await claude.SendAsync(jira, history, request.Message, request.IsBatch, ct);
        }
        catch (Exception ex)
        {
            return StatusCode(502, new { error = $"Error hablando con Claude o Jira: {ex.Message}" });
        }

        var assistantMessage = new ChatMessage
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ChatSessionId = session.Id,
            Role = ChatRole.Assistant,
            Content = reply,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.ChatMessages.Add(assistantMessage);

        await db.SaveChangesAsync(ct);

        return Ok(new { reply });
    }
}
