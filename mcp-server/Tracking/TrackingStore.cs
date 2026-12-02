using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace UpJira.McpServer.Tracking;

public record ActivityRow(
    string SessionId, DateOnly Day, string Project, string? Branch, long ActiveSeconds,
    long TokensIn, long TokensOut, long CacheRead, long SubagentTokens, string? Topic, string? Keys);
// Kind: "nota" (las del -m de /horas-jira: suman tiempo, 1h por defecto) o "libreta" (las del widget: sin duración
// son solo pista de tema; con duración escrita, "1h30", suman ese tiempo).
public record DayNote(DateOnly Day, string Text, string Kind = DayNote.Command)
{
    public const string Command = "nota";
    public const string Notebook = "libreta";
}
public record SprintKey(string Key, string Title);
public record TopicMapping(string Pattern, string IssueKey);

// SQLite local (sin EF) — el volumen es chico y así el servicio no depende de Docker ni de SQL Server.
public class TrackingStore
{
    private const string DayFormat = "yyyy-MM-dd";
    private readonly string _connectionString;

    public TrackingStore(IOptions<TrackingOptions> options)
    {
        var path = options.Value.DatabasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();

        using var connection = Open();
        Execute(connection, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS ScanState(Path TEXT PRIMARY KEY, Offset INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS SeenMessage(Id TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS SessionClock(SessionId TEXT PRIMARY KEY, LastTs TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS Activity(
                SessionId TEXT NOT NULL, Day TEXT NOT NULL, Project TEXT NOT NULL, Cwd TEXT, Branch TEXT,
                FirstTs TEXT NOT NULL, LastTs TEXT NOT NULL, ActiveSeconds INTEGER NOT NULL DEFAULT 0,
                TokensIn INTEGER NOT NULL DEFAULT 0, TokensOut INTEGER NOT NULL DEFAULT 0,
                CacheRead INTEGER NOT NULL DEFAULT 0, SubagentTokens INTEGER NOT NULL DEFAULT 0,
                Topic TEXT, Keys TEXT,
                PRIMARY KEY(SessionId, Day));
            CREATE TABLE IF NOT EXISTS DayNote(Day TEXT NOT NULL, Text TEXT NOT NULL, PRIMARY KEY(Day, Text));
            CREATE TABLE IF NOT EXISTS SprintKey(Key TEXT PRIMARY KEY, Title TEXT NOT NULL, AddedAt TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS TopicMap(Pattern TEXT PRIMARY KEY, IssueKey TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS JiraDay(Day TEXT PRIMARY KEY, Minutes INTEGER NOT NULL, UpdatedAt TEXT NOT NULL);
            """);
        if (Scalar<long>(connection, "SELECT COUNT(*) FROM pragma_table_info('DayNote') WHERE name = 'Kind'") == 0)
            Execute(connection, "ALTER TABLE DayNote ADD COLUMN Kind TEXT NOT NULL DEFAULT 'nota'");
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    public TrackingBatch BeginBatch() => new(Open());

    public long GetOffset(string path)
    {
        using var connection = Open();
        return Scalar<long?>(connection, "SELECT Offset FROM ScanState WHERE Path = $p", ("$p", path)) ?? 0;
    }

    public IReadOnlyList<ActivityRow> GetActivities(DateOnly from, DateOnly to)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SessionId, Day, Project, Branch, ActiveSeconds, TokensIn, TokensOut, CacheRead, SubagentTokens, Topic, Keys
            FROM Activity WHERE Day BETWEEN $from AND $to ORDER BY Day, FirstTs
            """;
        command.Parameters.AddWithValue("$from", from.ToString(DayFormat));
        command.Parameters.AddWithValue("$to", to.ToString(DayFormat));

        var rows = new List<ActivityRow>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new ActivityRow(
                reader.GetString(0), DateOnly.ParseExact(reader.GetString(1), DayFormat), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetInt64(4), reader.GetInt64(5),
                reader.GetInt64(6), reader.GetInt64(7), reader.GetInt64(8),
                reader.IsDBNull(9) ? null : reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetString(10)));
        }
        return rows;
    }

    public bool AddNote(DateOnly day, string text, string kind = DayNote.Command)
    {
        using var connection = Open();
        return Execute(connection, "INSERT OR IGNORE INTO DayNote(Day, Text, Kind) VALUES($d, $t, $k)",
            ("$d", day.ToString(DayFormat)), ("$t", text.Trim()), ("$k", kind)) == 1;
    }

    // Edición desde el widget: UPDATE (no borrar + insertar) para que la nota conserve su lugar en la lista.
    public bool UpdateNote(DateOnly day, string oldText, string newText)
    {
        using var connection = Open();
        return Execute(connection, "UPDATE OR IGNORE DayNote SET Text = $n WHERE Day = $d AND Text = $o",
            ("$d", day.ToString(DayFormat)), ("$o", oldText), ("$n", newText.Trim())) == 1;
    }

    public bool DeleteNote(DateOnly day, string text)
    {
        using var connection = Open();
        return Execute(connection, "DELETE FROM DayNote WHERE Day = $d AND Text = $t",
            ("$d", day.ToString(DayFormat)), ("$t", text)) == 1;
    }

    // Horas cargadas en Jira por día, guardadas cada vez que se consultan (weekly_hours) o se carga (log_work):
    // el widget las muestra sin necesitar las credenciales de Jira.
    public void SetJiraMinutes(IReadOnlyDictionary<DateOnly, int> minutesByDay)
    {
        using var connection = Open();
        var now = DateTimeOffset.UtcNow.ToString("O");
        foreach (var (day, minutes) in minutesByDay)
            Execute(connection, """
                INSERT INTO JiraDay(Day, Minutes, UpdatedAt) VALUES($d, $m, $u)
                ON CONFLICT(Day) DO UPDATE SET Minutes = excluded.Minutes, UpdatedAt = excluded.UpdatedAt
                """, ("$d", day.ToString(DayFormat)), ("$m", minutes), ("$u", now));
    }

    public IReadOnlyDictionary<DateOnly, int> GetJiraMinutes(DateOnly from, DateOnly to)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Day, Minutes FROM JiraDay WHERE Day BETWEEN $from AND $to";
        command.Parameters.AddWithValue("$from", from.ToString(DayFormat));
        command.Parameters.AddWithValue("$to", to.ToString(DayFormat));
        var result = new Dictionary<DateOnly, int>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) result[DateOnly.ParseExact(reader.GetString(0), DayFormat)] = reader.GetInt32(1);
        return result;
    }

    public int RemoveNotes(DateOnly day, string? contains)
    {
        using var connection = Open();
        return string.IsNullOrWhiteSpace(contains)
            ? Execute(connection, "DELETE FROM DayNote WHERE Day = $d", ("$d", day.ToString(DayFormat)))
            : Execute(connection, "DELETE FROM DayNote WHERE Day = $d AND Text LIKE $t",
                ("$d", day.ToString(DayFormat)), ("$t", $"%{contains.Trim()}%"));
    }

    public IReadOnlyList<DayNote> GetNotes(DateOnly from, DateOnly to)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Day, Text, Kind FROM DayNote WHERE Day BETWEEN $from AND $to ORDER BY Day, rowid";
        command.Parameters.AddWithValue("$from", from.ToString(DayFormat));
        command.Parameters.AddWithValue("$to", to.ToString(DayFormat));

        var notes = new List<DayNote>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) notes.Add(new DayNote(DateOnly.ParseExact(reader.GetString(0), DayFormat), reader.GetString(1), reader.GetString(2)));
        return notes;
    }

    public void UpsertSprintKey(string key, string title)
    {
        using var connection = Open();
        Execute(connection, """
            INSERT INTO SprintKey(Key, Title, AddedAt) VALUES($k, $t, $a)
            ON CONFLICT(Key) DO UPDATE SET Title = excluded.Title
            """, ("$k", key), ("$t", title), ("$a", DateTimeOffset.UtcNow.ToString("O")));
    }

    public IReadOnlyList<SprintKey> GetSprintKeys()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key, Title FROM SprintKey ORDER BY AddedAt DESC, Key";
        var keys = new List<SprintKey>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) keys.Add(new SprintKey(reader.GetString(0), reader.GetString(1)));
        return keys;
    }

    public void SetTopicMap(string pattern, string? issueKey)
    {
        using var connection = Open();
        if (string.IsNullOrWhiteSpace(issueKey))
            Execute(connection, "DELETE FROM TopicMap WHERE Pattern = $p", ("$p", pattern.Trim()));
        else
            Execute(connection, """
                INSERT INTO TopicMap(Pattern, IssueKey) VALUES($p, $k)
                ON CONFLICT(Pattern) DO UPDATE SET IssueKey = excluded.IssueKey
                """, ("$p", pattern.Trim()), ("$k", issueKey.Trim().ToUpperInvariant()));
    }

    public IReadOnlyList<TopicMapping> GetTopicMaps()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Pattern, IssueKey FROM TopicMap";
        var maps = new List<TopicMapping>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) maps.Add(new TopicMapping(reader.GetString(0), reader.GetString(1)));
        return maps;
    }

    internal static int Execute(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
        => Execute(connection, null, sql, parameters);

    internal static int Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command.ExecuteNonQuery();
    }

    internal static T? Scalar<T>(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
        => Scalar<T>(connection, null, sql, parameters);

    internal static T? Scalar<T>(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        var result = command.ExecuteScalar();
        if (result is null or DBNull) return default;
        var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        return (T)Convert.ChangeType(result, target);
    }
}

// Escritura del escáner: todo lo de un archivo va en una transacción, junto con el avance del offset,
// así un corte a mitad de archivo no deja tokens/tiempo contados dos veces.
public sealed class TrackingBatch : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    internal TrackingBatch(SqliteConnection connection)
    {
        _connection = connection;
        _transaction = connection.BeginTransaction();
    }

    public bool TryMarkSeen(string messageId) =>
        TrackingStore.Execute(_connection, _transaction, "INSERT OR IGNORE INTO SeenMessage(Id) VALUES($id)", ("$id", messageId)) == 1;

    public DateTimeOffset? GetClock(string sessionId)
    {
        var value = TrackingStore.Scalar<string>(_connection, _transaction,
            "SELECT LastTs FROM SessionClock WHERE SessionId = $s", ("$s", sessionId));
        return value is null ? null : DateTimeOffset.Parse(value);
    }

    public void SetClock(string sessionId, DateTimeOffset timestamp) =>
        TrackingStore.Execute(_connection, _transaction, """
            INSERT INTO SessionClock(SessionId, LastTs) VALUES($s, $t)
            ON CONFLICT(SessionId) DO UPDATE SET LastTs = excluded.LastTs
            """, ("$s", sessionId), ("$t", timestamp.ToString("O")));

    public void AddActivity(
        string sessionId, string day, string project, string? cwd, string? branch, string timestamp,
        long activeSeconds, long tokensIn, long tokensOut, long cacheRead, long subagentTokens) =>
        TrackingStore.Execute(_connection, _transaction, """
            INSERT INTO Activity(SessionId, Day, Project, Cwd, Branch, FirstTs, LastTs, ActiveSeconds,
                                 TokensIn, TokensOut, CacheRead, SubagentTokens)
            VALUES($s, $d, $p, $c, $b, $ts, $ts, $a, $ti, $to, $cr, $sub)
            ON CONFLICT(SessionId, Day) DO UPDATE SET
                Project = CASE WHEN excluded.Project <> '' THEN excluded.Project ELSE Project END,
                Cwd = COALESCE(excluded.Cwd, Cwd),
                Branch = COALESCE(excluded.Branch, Branch),
                FirstTs = MIN(FirstTs, excluded.FirstTs),
                LastTs = MAX(LastTs, excluded.LastTs),
                ActiveSeconds = ActiveSeconds + excluded.ActiveSeconds,
                TokensIn = TokensIn + excluded.TokensIn,
                TokensOut = TokensOut + excluded.TokensOut,
                CacheRead = CacheRead + excluded.CacheRead,
                SubagentTokens = SubagentTokens + excluded.SubagentTokens
            """,
            ("$s", sessionId), ("$d", day), ("$p", project), ("$c", cwd), ("$b", branch), ("$ts", timestamp),
            ("$a", activeSeconds), ("$ti", tokensIn), ("$to", tokensOut), ("$cr", cacheRead), ("$sub", subagentTokens));

    public (string? Topic, string? Keys) GetTopic(string sessionId, string day)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT Topic, Keys FROM Activity WHERE SessionId = $s AND Day = $d";
        command.Parameters.AddWithValue("$s", sessionId);
        command.Parameters.AddWithValue("$d", day);
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1))
            : (null, null);
    }

    public void SetTopic(string sessionId, string day, string? topic, string? keys) =>
        TrackingStore.Execute(_connection, _transaction,
            "UPDATE Activity SET Topic = $t, Keys = $k WHERE SessionId = $s AND Day = $d",
            ("$t", topic), ("$k", keys), ("$s", sessionId), ("$d", day));

    public void SetOffset(string path, long offset) =>
        TrackingStore.Execute(_connection, _transaction, """
            INSERT INTO ScanState(Path, Offset) VALUES($p, $o)
            ON CONFLICT(Path) DO UPDATE SET Offset = excluded.Offset
            """, ("$p", path), ("$o", offset));

    public void Commit() => _transaction.Commit();

    public void Dispose()
    {
        _transaction.Dispose();
        _connection.Dispose();
    }
}
