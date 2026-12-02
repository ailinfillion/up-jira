using Microsoft.AspNetCore.Http;

namespace UpJira.McpServer.Jira;

public class JiraRequestContext(IHttpContextAccessor httpContextAccessor)
{
    private const string SiteUrlHeader = "X-Jira-Site-Url";
    private const string EmailHeader = "X-Jira-Email";
    private const string ApiTokenHeader = "X-Jira-Api-Token";

    public string SiteUrl => GetRequiredHeader(SiteUrlHeader);
    public string Email => GetRequiredHeader(EmailHeader);
    public string ApiToken => GetRequiredHeader(ApiTokenHeader);

    // Las tools de registro de horas funcionan sin Jira; con esto deciden si además consultan lo ya cargado.
    public bool HasCredentials =>
        httpContextAccessor.HttpContext?.Request.Headers is { } headers &&
        new[] { SiteUrlHeader, EmailHeader, ApiTokenHeader }.All(h => !string.IsNullOrWhiteSpace(headers[h]));

    private string GetRequiredHeader(string name)
    {
        var context = httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("No hay un HttpContext activo para leer las credenciales de Jira.");

        if (!context.Request.Headers.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Falta el header '{name}' con las credenciales de Jira.");

        return value.ToString();
    }
}
