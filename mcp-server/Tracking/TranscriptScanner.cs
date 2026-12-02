using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace UpJira.McpServer.Tracking;

// Lee de forma incremental los transcripts de Claude Code (~/.claude/projects/**/*.jsonl) y acumula, por
// sesión y día: tiempo activo, tokens (deduplicados por message.id, porque una misma respuesta aparece en
// varias líneas), tokens de subagentes, temas (primeros prompts) y claves Jira mencionadas. No llama a
// ningún modelo: todo es parseo local, así registrar no consume tokens.
public partial class TranscriptScanner(
    TrackingStore store, IOptions<TrackingOptions> options, ILogger<TranscriptScanner> logger) : BackgroundService
{
    private const int MaxTopicLength = 400;
    private const int MaxPromptSnippet = 120;
    private readonly TrackingOptions _options = options.Value;
    private readonly Lock _scanLock = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            ScanAll();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(_options.ScanIntervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    // También la llaman las tools antes de armar la propuesta, para incluir la sesión en curso.
    public void ScanAll()
    {
        lock (_scanLock)
        {
            try
            {
                if (!Directory.Exists(_options.ProjectsPath)) return;
                var prefixes = JiraKeys.KnownPrefixes(_options, store);

                foreach (var path in Directory.EnumerateFiles(_options.ProjectsPath, "*.jsonl", SearchOption.AllDirectories))
                {
                    try
                    {
                        ScanFile(path, prefixes);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "No se pudo procesar el transcript {Path}", path);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Falló el escaneo de transcripts");
            }
        }
    }

    private void ScanFile(string path, ISet<string> prefixes)
    {
        var length = new FileInfo(path).Length;
        var offset = store.GetOffset(path);
        if (length == offset) return;
        // Archivo reescrito/truncado: se relee entero. Tokens no se duplican (SeenMessage) y el tiempo
        // tampoco (SessionClock solo suma huecos hacia adelante).
        if (length < offset) offset = 0;

        byte[] buffer;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            stream.Seek(offset, SeekOrigin.Begin);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            buffer = memory.ToArray();
        }

        // Solo líneas completas: la última puede estar a medio escribir por Claude Code.
        var lastNewline = Array.LastIndexOf(buffer, (byte)'\n');
        if (lastNewline < 0) return;

        var isSubagentFile = path.Contains($"{Path.DirectorySeparatorChar}subagents{Path.DirectorySeparatorChar}");
        var text = Encoding.UTF8.GetString(buffer, 0, lastNewline + 1);

        using var batch = store.BeginBatch();
        foreach (var line in text.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                ProcessLine(batch, line, isSubagentFile, prefixes);
            }
            catch (JsonException)
            {
                // Línea corrupta o de un formato que no conocemos: se ignora, no frena el resto.
            }
        }
        batch.SetOffset(path, offset + lastNewline + 1);
        batch.Commit();
    }

    private void ProcessLine(TrackingBatch batch, string line, bool isSubagentFile, ISet<string> prefixes)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;

        var type = GetString(root, "type");
        if (type is not ("user" or "assistant")) return;

        var sessionId = GetString(root, "sessionId");
        var rawTimestamp = GetString(root, "timestamp");
        if (sessionId is null || rawTimestamp is null ||
            !DateTimeOffset.TryParse(rawTimestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp))
            return;

        var day = ArgentinaClock.Day(timestamp).ToString("yyyy-MM-dd");
        var timestampText = timestamp.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        var isSubagent = isSubagentFile || (root.TryGetProperty("isSidechain", out var sidechain) && sidechain.ValueKind == JsonValueKind.True);

        long tokensIn = 0, tokensOut = 0, cacheRead = 0;
        if (type == "assistant" &&
            root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object &&
            message.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
            GetString(message, "id") is { } messageId && batch.TryMarkSeen(messageId))
        {
            tokensIn = GetLong(usage, "input_tokens") + GetLong(usage, "cache_creation_input_tokens");
            tokensOut = GetLong(usage, "output_tokens");
            cacheRead = GetLong(usage, "cache_read_input_tokens");
        }

        // Los subagentes corren en paralelo a la sesión principal: se cuentan solo sus tokens (sumados a la
        // sesión padre), no su tiempo, para no duplicar horas.
        if (isSubagent)
        {
            var subagentTokens = tokensIn + tokensOut;
            if (subagentTokens > 0)
                batch.AddActivity(sessionId, day, "", null, null, timestampText, 0, 0, 0, 0, subagentTokens);
            return;
        }

        var cwd = GetString(root, "cwd");
        var branch = GetString(root, "gitBranch");
        if (branch is "HEAD" or "") branch = null;

        long activeSeconds = 0;
        var lastSeen = batch.GetClock(sessionId);
        if (lastSeen is not null)
        {
            var gap = (timestamp - lastSeen.Value).TotalSeconds;
            if (gap > 0 && gap <= _options.IdleGapMinutes * 60) activeSeconds = (long)gap;
        }
        if (lastSeen is null || timestamp > lastSeen.Value) batch.SetClock(sessionId, timestamp);

        batch.AddActivity(sessionId, day, ProjectFromCwd(cwd), cwd, branch, timestampText,
            activeSeconds, tokensIn, tokensOut, cacheRead, 0);

        var branchKeys = JiraKeys.Find(branch, prefixes);
        string? prompt = null;
        IReadOnlyList<string> promptKeys = [];
        if (type == "user" && !(root.TryGetProperty("isMeta", out var isMeta) && isMeta.ValueKind == JsonValueKind.True) &&
            root.TryGetProperty("message", out var userMessage) && userMessage.ValueKind == JsonValueKind.Object &&
            userMessage.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
        {
            var raw = content.GetString();
            prompt = CleanPrompt(raw);
            // Las claves salen del texto original: el enmascarado de secretos tapa URLs que suelen traerlas.
            if (prompt is not null) promptKeys = JiraKeys.Find(raw, prefixes);
        }

        if (prompt is null && branchKeys.Count == 0) return;
        UpdateTopic(batch, sessionId, day, prompt, branchKeys.Concat(promptKeys));
    }

    private static void UpdateTopic(TrackingBatch batch, string sessionId, string day, string? prompt, IEnumerable<string> newKeys)
    {
        var (topic, keys) = batch.GetTopic(sessionId, day);

        var newTopic = topic;
        if (prompt is not null && (topic?.Length ?? 0) < MaxTopicLength &&
            !(topic?.Contains(prompt, StringComparison.OrdinalIgnoreCase) ?? false))
        {
            newTopic = string.IsNullOrEmpty(topic) ? prompt : $"{topic} | {prompt}";
            if (newTopic.Length > MaxTopicLength) newTopic = newTopic[..MaxTopicLength];
        }

        var keySet = (keys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var key in newKeys)
            if (!keySet.Contains(key)) keySet.Add(key);
        var newKeysText = keySet.Count == 0 ? null : string.Join(',', keySet);

        if (newTopic != topic || newKeysText != keys) batch.SetTopic(sessionId, day, newTopic, newKeysText);
    }

    // Saca del prompt lo que no es texto del usuario (recordatorios del sistema, comandos locales) y lo recorta.
    private static string? CleanPrompt(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (text.Contains("<local-command-", StringComparison.Ordinal) || text.Contains("<command-name>", StringComparison.Ordinal))
            return null;

        text = SystemReminderRegex().Replace(text, " ");
        text = TagRegex().Replace(text, " ");
        // Tokens/JWT/secrets pegados en el prompt no se guardan: cualquier "palabra" larga sin espacios se tapa.
        text = SecretLikeRegex().Replace(text, "[…]");
        text = WhitespaceRegex().Replace(text, " ").Trim();
        if (text.Length == 0) return null;
        return text.Length > MaxPromptSnippet ? text[..MaxPromptSnippet] + "…" : text;
    }

    internal static string ProjectFromCwd(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return "";
        var parts = cwd.TrimEnd('\\', '/').Split('\\', '/');
        return parts[^1];
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long GetLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;

    [GeneratedRegex("<system-reminder>.*?</system-reminder>", RegexOptions.Singleline)]
    private static partial Regex SystemReminderRegex();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"[A-Za-z0-9_\-\.=+/~]{25,}")]
    private static partial Regex SecretLikeRegex();
}

public static class ArgentinaClock
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-3);

    public static DateOnly Day(DateTimeOffset timestamp) => DateOnly.FromDateTime(timestamp.ToOffset(Offset).DateTime);

    public static DateOnly Today => Day(DateTimeOffset.UtcNow);
}

public static partial class JiraKeys
{
    public static ISet<string> KnownPrefixes(TrackingOptions options, TrackingStore store)
    {
        var prefixes = new HashSet<string>(options.JiraProjects, StringComparer.OrdinalIgnoreCase);
        foreach (var key in store.GetSprintKeys()) prefixes.Add(key.Key.Split('-')[0]);
        return prefixes;
    }

    public static IReadOnlyList<string> Find(string? text, ISet<string> prefixes)
    {
        if (string.IsNullOrEmpty(text)) return [];
        return KeyRegex().Matches(text)
            .Select(m => m.Value.ToUpperInvariant())
            .Where(k => prefixes.Contains(k.Split('-')[0]))
            .Distinct()
            .ToList();
    }

    [GeneratedRegex(@"\b[A-Za-z][A-Za-z0-9]{1,9}-\d{1,7}\b")]
    private static partial Regex KeyRegex();
}
