using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;

namespace UpJira.Api.Services;

public record JiraCredentialsCheck(bool Ok, string? Error, string? DisplayName);

public class JiraCredentialsValidator(IHttpClientFactory httpClientFactory)
{
    public async Task<JiraCredentialsCheck> ValidateAsync(string siteUrl, string jiraEmail, string apiToken, CancellationToken ct)
    {
        if (!Uri.TryCreate(siteUrl, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
            return new JiraCredentialsCheck(false, "La URL del sitio no es válida (ej: https://tuempresa.atlassian.net).", null);

        var client = httpClientFactory.CreateClient("JiraValidation");
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{jiraEmail}:{apiToken}"));

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, "/rest/api/3/myself"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        try
        {
            var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return new JiraCredentialsCheck(false, $"Jira respondió {(int)response.StatusCode}. Revisá el email, el token y la URL del sitio.", null);
            }

            var payload = await response.Content.ReadFromJsonAsync<MyselfResponse>(cancellationToken: ct);
            return new JiraCredentialsCheck(true, null, payload?.DisplayName);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new JiraCredentialsCheck(false, $"No se pudo contactar el sitio de Jira: {ex.Message}", null);
        }
    }

    private record MyselfResponse(string? DisplayName);
}
