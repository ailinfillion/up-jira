using Microsoft.EntityFrameworkCore;
using UpJira.Api.Data;

namespace UpJira.Api.Services;

public record ActiveJiraContext(string SiteUrl, string JiraEmail, string ApiToken);

public class JiraConnectionService(UpJiraDbContext db, ITokenEncryptor encryptor)
{
    public async Task<ActiveJiraContext> GetActiveContextAsync(Guid userId, CancellationToken ct)
    {
        var connection = await db.JiraConnections.FirstOrDefaultAsync(c => c.UserId == userId, ct)
            ?? throw new InvalidOperationException("Todavía no conectaste tu cuenta de Jira. Andá a Configuración.");

        return new ActiveJiraContext(
            connection.SiteUrl,
            connection.JiraEmail,
            encryptor.Decrypt(connection.EncryptedApiToken));
    }
}
