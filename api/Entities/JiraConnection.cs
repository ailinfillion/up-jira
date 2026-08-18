namespace UpJira.Api.Entities;

public class JiraConnection
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    // Sitio Jira Cloud del usuario, ej: https://miempresa.atlassian.net
    public required string SiteUrl { get; set; }

    // Email de la cuenta de Atlassian dueña del API token (usado como usuario en Basic Auth)
    public required string JiraEmail { get; set; }

    public required string EncryptedApiToken { get; set; }

    public DateTimeOffset ConnectedAt { get; set; }
}
