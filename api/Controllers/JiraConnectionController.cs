using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UpJira.Api.Data;
using UpJira.Api.Entities;
using UpJira.Api.Services;

namespace UpJira.Api.Controllers;

public record ConnectJiraRequest(string SiteUrl, string JiraEmail, string ApiToken);

[ApiController]
[Authorize]
[Route("api/jira-connection")]
public class JiraConnectionController(
    UpJiraDbContext db,
    JiraCredentialsValidator validator,
    ITokenEncryptor encryptor) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var connection = await db.JiraConnections.FirstOrDefaultAsync(c => c.UserId == userId, ct);

        if (connection is null) return Ok(new { connected = false });

        return Ok(new { connected = true, connection.SiteUrl, connection.JiraEmail });
    }

    [HttpPut]
    public async Task<IActionResult> Connect([FromBody] ConnectJiraRequest request, CancellationToken ct)
    {
        var siteUrl = request.SiteUrl.Trim().TrimEnd('/');
        var jiraEmail = request.JiraEmail.Trim();
        var apiToken = request.ApiToken.Trim();

        if (string.IsNullOrWhiteSpace(siteUrl) || string.IsNullOrWhiteSpace(jiraEmail) || string.IsNullOrWhiteSpace(apiToken))
            return BadRequest(new { error = "Faltan datos: URL del sitio, email y API token son obligatorios." });

        var check = await validator.ValidateAsync(siteUrl, jiraEmail, apiToken, ct);
        if (!check.Ok)
            return BadRequest(new { error = check.Error });

        var userId = User.GetUserId();
        var connection = await db.JiraConnections.FirstOrDefaultAsync(c => c.UserId == userId, ct);

        if (connection is null)
        {
            connection = new JiraConnection
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SiteUrl = siteUrl,
                JiraEmail = jiraEmail,
                EncryptedApiToken = encryptor.Encrypt(apiToken),
                ConnectedAt = DateTimeOffset.UtcNow,
            };
            db.JiraConnections.Add(connection);
        }
        else
        {
            connection.SiteUrl = siteUrl;
            connection.JiraEmail = jiraEmail;
            connection.EncryptedApiToken = encryptor.Encrypt(apiToken);
            connection.ConnectedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);

        return Ok(new { connected = true, siteUrl, jiraEmail, displayName = check.DisplayName });
    }

    [HttpDelete]
    public async Task<IActionResult> Disconnect(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var connection = await db.JiraConnections.FirstOrDefaultAsync(c => c.UserId == userId, ct);
        if (connection is null) return NoContent();

        db.JiraConnections.Remove(connection);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
