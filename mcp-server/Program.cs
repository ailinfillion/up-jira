using System.Net;
using System.Net.Sockets;
using UpJira.McpServer.Jira;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpContextAccessor();

// Forzamos IPv4 al conectar: en Docker/WSL2 la resolución/ruta IPv6 suele estar rota o ser muy
// lenta, y el fallback "happy eyeballs" a IPv4 agrega ~5s por request. Esto evita ese retraso.
builder.Services.AddHttpClient("Jira", client => client.Timeout = TimeSpan.FromSeconds(100))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        ConnectCallback = async (context, cancellationToken) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, AddressFamily.InterNetwork, cancellationToken);
            if (addresses.Length == 0)
                throw new SocketException((int)SocketError.HostNotFound);

            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(addresses[0], context.DnsEndPoint.Port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    });

builder.Services.AddScoped<JiraRequestContext>();
builder.Services.AddScoped<JiraClient>();

builder.Services
    .AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .WithToolsFromAssembly();

var app = builder.Build();

app.MapMcp("/mcp");
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();
