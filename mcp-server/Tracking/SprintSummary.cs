using UpJira.McpServer.Jira;

namespace UpJira.McpServer.Tracking;

// Cómo se muestra cada HU en la review: terminada, con mi parte terminada (la HU sigue abierta, en general de otra
// persona), esperando aprobación de código, en curso o sin empezar.
public enum StoryGroup { Done, MyPartDone, Review, InProgress, NotStarted }

public record SubtaskLine(JiraSprintItem Item, int MyMinutes);

public record StoryLine(JiraSprintItem Story, StoryGroup Group, int MyMinutes, IReadOnlyList<SubtaskLine> Subtasks, bool AssignedToMe);

public record IssueMinutes(JiraSprintItem Item, int Minutes);

public record SprintReport(
    JiraSprint Sprint, DateOnly From, DateOnly To, string? Person,
    IReadOnlyList<StoryLine> Stories, IReadOnlyList<IssueMinutes> Ceremonies, IReadOnlyList<IssueMinutes> Other,
    IReadOnlyList<JiraSprintItem> Next, IReadOnlyList<string> Alerts)
{
    public int StoryMinutes => Stories.Sum(s => s.MyMinutes);
    public int CeremonyMinutes => Ceremonies.Sum(c => c.Minutes);
    public int OtherMinutes => Other.Sum(o => o.Minutes);
    public int TotalMinutes => StoryMinutes + CeremonyMinutes + OtherMinutes;
    public IEnumerable<StoryLine> InGroup(StoryGroup group) => Stories.Where(s => s.Group == group);
    // Para la planning: lo que no se terminó sigue en el próximo sprint (si mi parte ya está, no la arrastro yo).
    public IEnumerable<StoryLine> CarryOver => Stories.Where(s => s.Group is not (StoryGroup.Done or StoryGroup.MyPartDone));
}

// Arma el resumen de review/planning de un sprint con lo que ya trae Jira (sin estimar ni inventar nada):
// - HU del sprint: las asignadas al usuario + las HU padre de las subtareas en las que cargó horas.
// - Horas: solo las que cargó el usuario dentro de las fechas del sprint (worklogs propios).
// - Ceremonias aparte; horas en issues sueltos (sin HU) en "otros".
// - Planning: HU no terminadas (siguen) + HU del usuario ya asignadas a sprints futuros/backlog.
public static class SprintSummary
{
    private const string Done = "done";
    private const string Pending = "new";
    private const double OverrunFactor = 1.5; // subtarea con 50 % más de horas que lo estimado → se avisa

    // sprintItems: issues del sprint asignados al usuario. worked: issues con horas del usuario en el sprint (pueden
    // repetir los anteriores). parents: HU padre que no estén en ninguno de los dos. minutes: minutos propios por issue.
    public static SprintReport Build(
        JiraSprint sprint, DateOnly from, DateOnly to, string myAccountId, string project,
        IReadOnlyList<JiraSprintItem> sprintItems, IReadOnlyList<JiraSprintItem> worked, IReadOnlyList<JiraSprintItem> parents,
        IReadOnlyDictionary<string, int> minutes, IReadOnlyList<JiraSprintItem> future)
    {
        var all = sprintItems.Concat(worked).Concat(parents).GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.First());
        int Mine(string key) => minutes.GetValueOrDefault(key);
        bool IsCeremony(JiraSprintItem i) => StatusPlanner.IsCeremony(i.IssueType) || StatusPlanner.IsCeremony(i.Parent?.IssueType);
        bool IsSubtask(JiraSprintItem i) => i.IsSubtask && i.Parent is not null && all.ContainsKey(i.Parent.Key);

        // Las HU son del proyecto del sprint; lo de otros proyectos (p. ej. AUS, día de estudio) va a "otros".
        bool InProject(JiraSprintItem i) => i.Key.StartsWith(project + "-", StringComparison.OrdinalIgnoreCase);
        var relevant = all.Values.Where(i => i.AssigneeAccountId == myAccountId || Mine(i.Key) > 0).ToList();

        var ceremonies = relevant.Where(i => IsCeremony(i) && Mine(i.Key) > 0)
            .Select(i => new IssueMinutes(i, Mine(i.Key))).OrderByDescending(c => c.Minutes).ToList();

        var subtasks = relevant.Where(i => !IsCeremony(i) && IsSubtask(i) && InProject(all[i.Parent!.Key])).ToList();
        var storyKeys = relevant.Where(i => !IsCeremony(i) && !i.IsSubtask && !IsEpic(i) && InProject(i))
            .Select(i => i.Key)
            .Concat(subtasks.Select(s => s.Parent!.Key))
            .Distinct()
            .ToList();

        var stories = storyKeys.Select(key =>
            {
                var story = all[key];
                var mineSubtasks = subtasks.Where(s => s.Parent!.Key == key)
                    .Select(s => new SubtaskLine(s, Mine(s.Key)))
                    .OrderBy(s => s.Item.Key, StringComparer.Ordinal)
                    .ToList();
                var myMinutes = Mine(key) + mineSubtasks.Sum(s => s.MyMinutes);
                return new StoryLine(story, GroupOf(story, mineSubtasks), myMinutes, mineSubtasks, story.AssigneeAccountId == myAccountId);
            })
            .OrderBy(s => s.Group).ThenByDescending(s => s.MyMinutes)
            .ToList();

        // Horas en issues que no son HU del sprint ni subtareas de una (p. ej. una tarea suelta de otro equipo).
        var placed = storyKeys.Concat(subtasks.Select(s => s.Key)).Concat(ceremonies.Select(c => c.Item.Key)).ToHashSet();
        var other = relevant.Where(i => !placed.Contains(i.Key) && Mine(i.Key) > 0)
            .Select(i => new IssueMinutes(i, Mine(i.Key))).OrderByDescending(o => o.Minutes).ToList();

        var next = future.Where(f => !all.ContainsKey(f.Key) && f.StatusCategory != Done && !f.IsSubtask && !IsCeremony(f))
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .ToList();

        return new SprintReport(sprint, from, to, relevant.FirstOrDefault(i => i.AssigneeAccountId == myAccountId)?.Assignee,
            stories, ceremonies, other, next, Alerts(stories, next));
    }

    private static bool IsEpic(JiraSprintItem item) =>
        item.IssueType?.Contains("pic", StringComparison.OrdinalIgnoreCase) == true;

    // HU terminada → Done. HU en «Pendiente de aprobación», o mis subtareas todas cerradas o en «Código pendiente de
    // aprobación» (al menos una así) → Review. Mis subtareas todas cerradas → MyPartDone. HU en Backlog sin horas
    // mías → NotStarted. El resto → InProgress.
    public static StoryGroup GroupOf(JiraSprintItem story, IReadOnlyList<SubtaskLine> mine)
    {
        if (story.StatusCategory == Done) return StoryGroup.Done;
        if (IsReview(story.Status)
            || (mine.Count > 0 && mine.All(s => s.Item.StatusCategory == Done || IsReview(s.Item.Status)) && mine.Any(s => IsReview(s.Item.Status))))
            return StoryGroup.Review;
        if (mine.Count > 0 && mine.All(s => s.Item.StatusCategory == Done))
            return StoryGroup.MyPartDone;
        if (story.StatusCategory == Pending && mine.All(s => s.Item.StatusCategory == Pending) && mine.Sum(s => s.MyMinutes) == 0)
            return StoryGroup.NotStarted;
        return StoryGroup.InProgress;
    }

    public static bool IsReview(string? status) =>
        status?.Contains("aprobaci", StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsBlocked(string? status) =>
        status?.Contains("bloque", StringComparison.OrdinalIgnoreCase) == true;

    // Puntos para conversar en la review/planning: desvíos de estimación, HU sin estimar y bloqueos.
    private static IReadOnlyList<string> Alerts(IReadOnlyList<StoryLine> stories, IReadOnlyList<JiraSprintItem> next)
    {
        var alerts = new List<string>();
        foreach (var sub in stories.SelectMany(s => s.Subtasks))
        {
            var estimate = sub.Item.OriginalEstimateSeconds;
            if (estimate > 0 && sub.Item.TimeSpentSeconds > estimate * OverrunFactor)
                alerts.Add($"Desvío: «{sub.Item.Summary}» ({sub.Item.Key}) llevó {Hours(sub.Item.TimeSpentSeconds)} con {Hours(estimate)} estimadas.");
        }
        foreach (var story in stories.Where(s => s.Group != StoryGroup.Done && s.Story.OriginalEstimateSeconds == 0))
            alerts.Add($"Sin estimación: «{story.Story.Summary}» ({story.Story.Key}).");
        foreach (var item in stories.Select(s => s.Story).Concat(next).Where(i => IsBlocked(i.Status)))
            alerts.Add($"Bloqueada: «{item.Summary}» ({item.Key}).");
        return alerts;
    }

    public static string Hours(long seconds) => Hours((int)(seconds / 60));

    public static string Hours(int minutes) => minutes <= 0 ? "0h" : StatusPlanner.FormatMinutes(minutes);
}
