using System.Globalization;
using System.Text;

namespace UpJira.McpServer.Tracking;

public record KeyMatch(string? Key, string Source, IReadOnlyList<string> Candidates)
{
    public static readonly KeyMatch None = new(null, "", []);
}

// Decide a qué clave Jira va un bloque de trabajo, en este orden: clave en la rama git → clave mencionada en
// los prompts → mapeo manual (map_topic) → parecido de palabras con los títulos de las claves del sprint.
// Si el parecido empata entre varias claves no elige: devuelve los candidatos para que decida el usuario.
public class KeyResolver
{
    private static readonly HashSet<string> StopWords =
    [
        "de", "la", "el", "en", "y", "a", "con", "por", "para", "del", "los", "las", "un", "una", "que", "se",
        "al", "lo", "es", "the", "and", "of", "to", "in", "net10", "net8", "src",
    ];

    private readonly IReadOnlyList<SprintKey> _sprintKeys;
    private readonly IReadOnlyList<TopicMapping> _maps;
    private readonly ISet<string> _prefixes;
    private readonly List<(SprintKey Key, HashSet<string> Words)> _sprintWords;
    private readonly Dictionary<string, int> _documentFrequency = new();

    public KeyResolver(IReadOnlyList<SprintKey> sprintKeys, IReadOnlyList<TopicMapping> maps, ISet<string> prefixes)
    {
        _sprintKeys = sprintKeys;
        _maps = maps;
        _prefixes = prefixes;
        _sprintWords = sprintKeys.Select(k => (k, Words(k.Title))).ToList();
        foreach (var word in _sprintWords.SelectMany(s => s.Words))
            _documentFrequency[word] = _documentFrequency.GetValueOrDefault(word) + 1;
    }

    public KeyMatch Resolve(string? branch, string? promptKeys, string text)
    {
        var branchKey = JiraKeys.Find(branch, _prefixes).FirstOrDefault();
        if (branchKey is not null) return new KeyMatch(branchKey, "rama", []);

        var promptKey = (promptKeys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (promptKey is not null) return new KeyMatch(promptKey, "prompt", []);

        var map = _maps
            .Where(m => text.Contains(m.Pattern, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(m => m.Pattern.Length)
            .FirstOrDefault();
        if (map is not null) return new KeyMatch(map.IssueKey, "mapa", []);

        var ranked = Rank(text);
        if (ranked.Count == 0) return KeyMatch.None;
        var tied = ranked.Where(r => Math.Abs(r.Score - ranked[0].Score) < 1e-9).Select(r => r.Key.Key).ToList();
        return tied.Count == 1
            ? new KeyMatch(tied[0], "sprint", [])
            : new KeyMatch(null, "sprint", tied.Take(5).ToList());
    }

    // Puntaje por palabras compartidas con el título, pesando menos las que aparecen en muchas claves
    // ("idm", "worker"...) y más las que distinguen ("auditlogs", "job").
    public IReadOnlyList<(SprintKey Key, double Score)> Rank(string text)
    {
        var words = Words(text);
        return _sprintWords
            .Select(s => (s.Key, Score: s.Words.Where(words.Contains).Sum(w => 1.0 / _documentFrequency[w])))
            .Where(r => r.Score >= 0.5)
            .OrderByDescending(r => r.Score)
            .ToList();
    }

    public SprintKey? FindSprintKey(string key) =>
        _sprintKeys.FirstOrDefault(k => string.Equals(k.Key, key, StringComparison.OrdinalIgnoreCase));

    private static HashSet<string> Words(string text)
    {
        var normalized = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            normalized.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return normalized.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 2 && !StopWords.Contains(w))
            .ToHashSet();
    }
}
