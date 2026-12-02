using UpJira.McpServer.Notes;
using System.Net;
using System.Net.Sockets;
using UpJira.McpServer.Jira;
using UpJira.McpServer.Tracking;

var builder = WebApplication.CreateBuilder(args);

// Configuración personal de cada usuario (proyecto Jira, marca del resumen, etc.), fuera del repo.
// Ejemplo: tracking/config.example.json. Los argumentos de línea de comandos siguen mandando sobre este archivo.
builder.Configuration.AddJsonFile(
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".upjira", "config.json"),
    optional: true, reloadOnChange: false);
builder.Configuration.AddCommandLine(args);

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

// Registro de sesiones de Claude Code (transcripts locales → SQLite) para la propuesta de horas.
builder.Services.Configure<TrackingOptions>(builder.Configuration.GetSection(TrackingOptions.Section));
builder.Services.Configure<ReportOptions>(builder.Configuration.GetSection(ReportOptions.Section));
builder.Services.AddSingleton<TrackingStore>();
builder.Services.AddSingleton<TranscriptScanner>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TranscriptScanner>());

builder.Services
    .AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .WithToolsFromAssembly();

var app = builder.Build();

app.MapMcp("/mcp");
app.MapNotes();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();
