using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using UpJira.Api.Options;

namespace UpJira.Api.Services;

public class McpClientService(IOptions<McpOptions> options)
{
    private readonly McpOptions _options = options.Value;

    public async Task<McpClient> ConnectAsync(ActiveJiraContext jira, CancellationToken ct)
    {
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(_options.ServerUrl),
            AdditionalHeaders = new Dictionary<string, string>
            {
                ["X-Jira-Site-Url"] = jira.SiteUrl,
                ["X-Jira-Email"] = jira.JiraEmail,
                ["X-Jira-Api-Token"] = jira.ApiToken,
            },
        });

        return await McpClient.CreateAsync(transport, cancellationToken: ct);
    }
}
