using System.Net;
using System.Text;
using UpJira.McpServer.Jira;

namespace UpJira.McpServer.Tracking;

// Dos salidas del mismo resumen: texto (lo que devuelve la tool, para mostrar tal cual en la terminal) y una página
// HTML para proyectar en la review/planning. El aspecto (logo, colores, fuentes, equipo) sale de ReportOptions.
public static class SprintReportRenderer
{
    private static readonly (StoryGroup Group, string Icon, string Title)[] Groups =
    [
        (StoryGroup.Done, "✅", "Terminadas"),
        (StoryGroup.MyPartDone, "☑", "Mi parte terminada"),
        (StoryGroup.Review, "🔎", "Código en aprobación"),
        (StoryGroup.InProgress, "🔄", "En curso"),
        (StoryGroup.NotStarted, "⏸", "Sin empezar"),
    ];

    private static string H(long seconds) => SprintSummary.Hours(seconds);
    private static string H(int minutes) => SprintSummary.Hours(minutes);
    private static string Range(SprintReport r) => $"{r.From:dd/MM}–{r.To:dd/MM/yyyy}";

    private static string Owner(StoryLine s) =>
        s.AssignedToMe || string.IsNullOrWhiteSpace(s.Story.Assignee) ? "" : $", de {s.Story.Assignee}";

    private static string Estimate(JiraSprintItem item) =>
        item.OriginalEstimateSeconds > 0 ? $"estimado {H(item.OriginalEstimateSeconds)}, empleado {H(item.TimeSpentSeconds)}" : "sin estimación";

    public static string ToText(SprintReport r)
    {
        var o = new StringBuilder();
        o.AppendLine($"# {r.Sprint.Name} ({Range(r)}){(r.Person is null ? "" : $" · {r.Person}")}");
        o.AppendLine($"Horas cargadas: {H(r.TotalMinutes)} (HU {H(r.StoryMinutes)} · ceremonias {H(r.CeremonyMinutes)}" +
                     $"{(r.OtherMinutes > 0 ? $" · otros {H(r.OtherMinutes)}" : "")}) · {r.Stories.Count} HU: " +
                     string.Join(", ", Groups.Select(g => $"{r.InGroup(g.Group).Count()} {g.Title.ToLowerInvariant()}")));
        o.AppendLine();
        o.AppendLine("## Review — qué se hizo");
        foreach (var (group, icon, title) in Groups)
        {
            var stories = r.InGroup(group).ToList();
            if (stories.Count == 0) continue;
            o.AppendLine($"### {icon} {title}");
            foreach (var s in stories)
            {
                o.AppendLine($"- «{s.Story.Summary}» ({s.Story.Key} · {s.Story.Status}{Owner(s)}) — mías {H(s.MyMinutes)} · HU {Estimate(s.Story)}");
                foreach (var sub in s.Subtasks)
                    o.AppendLine($"  - «{sub.Item.Summary}» ({sub.Item.Key} · {sub.Item.IssueType} · {sub.Item.Status}) — {H(sub.MyMinutes)}");
            }
        }
        if (r.Ceremonies.Count > 0)
            o.AppendLine("### Ceremonias").AppendLine(string.Join(" · ", r.Ceremonies.Select(c => $"«{c.Item.Summary}» ({c.Item.Key}) {H(c.Minutes)}")));
        if (r.Other.Count > 0)
        {
            o.AppendLine("### Otros (fuera de HU del sprint)");
            foreach (var x in r.Other) o.AppendLine($"- «{x.Item.Summary}» ({x.Item.Key} · {x.Item.Status}) — {H(x.Minutes)}");
        }

        o.AppendLine();
        o.AppendLine("## Planning — qué sigue");
        var carry = r.CarryOver.ToList();
        o.AppendLine("### Siguen en el próximo sprint (no terminadas)");
        if (carry.Count == 0) o.AppendLine("- Nada: todas las HU quedaron terminadas.");
        foreach (var s in carry) o.AppendLine($"- «{s.Story.Summary}» ({s.Story.Key} · {s.Story.Status}{Owner(s)}) — {Estimate(s.Story)}");
        if (r.Next.Count > 0)
        {
            o.AppendLine("### Ya asignadas para más adelante");
            foreach (var n in r.Next) o.AppendLine($"- «{n.Summary}» ({n.Key} · {n.Status}) — {Estimate(n)}");
        }
        if (r.Alerts.Count > 0)
        {
            o.AppendLine("### Para conversar");
            foreach (var a in r.Alerts) o.AppendLine($"- {a}");
        }
        return o.ToString().TrimEnd();
    }

    public static string ToHtml(SprintReport r, string? jiraSite, string? logoDataUri, ReportOptions o)
    {
        string E(string? text) => WebUtility.HtmlEncode(text ?? "");
        string Link(string key) => jiraSite is null ? E(key) : $"<a href=\"{E(jiraSite.TrimEnd('/'))}/browse/{E(key)}\">{E(key)}</a>";
        string Badge(string? status, string? category) =>
            $"<span class=\"badge {(category == "done" ? "ok" : SprintSummary.IsReview(status) ? "rev" : SprintSummary.IsBlocked(status) ? "blk" : category == "new" ? "new" : "wip")}\">{E(status)}</span>";

        var logo = logoDataUri is not null ? $"<img src=\"{logoDataUri}\" alt=\"{E(o.BrandName)}\">"
            : string.IsNullOrWhiteSpace(o.BrandName) ? "" : $"<b>{E(o.BrandName)}</b>";
        var team = string.IsNullOrWhiteSpace(o.TeamName) ? ""
            : $"<div class=\"user\"><div class=\"avatar\">{E(o.TeamInitials)}</div><span>{E(o.TeamName)}</span></div>";
        var fonts = string.IsNullOrWhiteSpace(o.FontsStylesheetUrl) ? ""
            : $"<link rel=\"preconnect\" href=\"https://fonts.googleapis.com\">\n<link rel=\"stylesheet\" href=\"{E(o.FontsStylesheetUrl)}\">";
        var h = new StringBuilder();
        h.Append($$$"""
<!doctype html>
<html lang="es">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{{{E(r.Sprint.Name)}}} · {{{E(o.Title)}}}</title>
{{{fonts}}}
<style>
  :root{
    --accent:{{{o.AccentColor}}}; --accent-soft:{{{o.AccentSoftColor}}};
    --font-title:{{{o.TitleFont}}},system-ui,sans-serif; --font-text:{{{o.TextFont}}},system-ui,sans-serif; --blue-600:#4e63d7; --blue-50:#eceffb; --green:#1f8a4c; --green-50:#e6f4ec;
    --amber:#a86400; --amber-50:#fdf1dc; --gray-300:#a0a6ac;
    --bg:#fafafa; --surface:#ffffff; --title:#272a2f; --text:#4e555e; --subtle:#818891; --border:#dfe1e3;
    --shadow:0 4px 6px rgb(0 0 0 / 10%); color-scheme:light;
  }
  @media (prefers-color-scheme:dark){:root{
    --accent:{{{o.AccentColorDark}}}; --accent-soft:{{{o.AccentSoftColorDark}}}; --blue-600:#95a1e7; --blue-50:#262b45; --green:#5cc48a; --green-50:#1d3328;
    --amber:#e3a548; --amber-50:#3a2e1a; --gray-300:#616a75;
    --bg:#1d2023; --surface:#272a2f; --title:#fafafa; --text:#dfe1e3; --subtle:#a0a6ac; --border:#3a4046;
    --shadow:0 4px 6px rgb(0 0 0 / 35%); color-scheme:dark}}
  *{box-sizing:border-box}
  body{margin:0;background:var(--bg);color:var(--text);font:16px/1.5 var(--font-text)}
  h1,h2,h3{font-family:var(--font-title);color:var(--title);margin:0}
  a{color:var(--blue-600);text-decoration:none} a:hover{text-decoration:underline}
  .header{height:4rem;display:flex;align-items:center;gap:16px;padding:0 16px;background:var(--surface);box-shadow:var(--shadow)}
  .header img{height:22px}
  .header .module{font:700 16px var(--font-title);color:var(--text);padding-left:1.2rem;border-left:1px solid var(--gray-300);white-space:nowrap}
  .header .spacer{flex:1}
  .header .user{display:flex;align-items:center;gap:8px;font-size:14px}
  .avatar{width:32px;height:32px;border-radius:50%;display:grid;place-items:center;background:var(--accent-soft);color:var(--accent);font:600 13px var(--font-title)}
  main{max-width:920px;margin:0 auto;padding:32px 16px 40px;display:grid;gap:28px}
  .welcome{text-align:center;display:grid;gap:8px}
  .welcome h1{font-weight:600;font-size:2rem;line-height:2.6rem;text-wrap:balance}
  .welcome h1 span{color:var(--accent)}
  .welcome p{color:var(--subtle);margin:0}
  .kpis{display:grid;grid-template-columns:repeat(4,1fr);gap:16px}
  .kpi{background:var(--surface);border-radius:8px;box-shadow:var(--shadow);padding:18px;text-align:center}
  .kpi b{display:block;font:600 2rem/1.1 var(--font-title);color:var(--accent);font-variant-numeric:tabular-nums}
  .kpi span{color:var(--subtle);font-size:14px}
  .bar{display:flex;height:14px;border-radius:7px;overflow:hidden;background:var(--border)}
  .legend{display:flex;flex-wrap:wrap;justify-content:center;gap:6px 20px;margin-top:10px;font-size:14px;color:var(--subtle)}
  .legend span::before{content:"";display:inline-block;width:10px;height:10px;border-radius:2px;margin-right:6px;background:var(--k)}
  section > h2{font-size:1.4rem;font-weight:600;margin-bottom:12px}
  section > h2 small{font:400 15px var(--font-text);color:var(--subtle);margin-left:8px}
  .card{background:var(--surface);border-radius:8px;box-shadow:var(--shadow);overflow-x:auto}
  table{border-collapse:collapse;width:100%;font-size:15px}
  td{padding:10px 16px;border-bottom:1px solid var(--border);vertical-align:top}
  td.n{text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums;width:90px}
  td.s{white-space:nowrap;width:1%}
  tr.grupo td{font:600 16px var(--font-title);color:var(--title);padding-top:18px;border-bottom:none}
  tr.grupo td:first-child::before{content:"";display:inline-block;width:10px;height:10px;border-radius:2px;margin-right:10px;background:var(--k)}
  tr.hu td:first-child{font-weight:500;color:var(--title)}
  tr.sub td:first-child{padding-left:36px;color:var(--text)}
  .meta{display:block;font-size:13px;color:var(--subtle);font-weight:400}
  .badge{display:inline-block;padding:2px 8px;border-radius:10px;font-size:12px;font-weight:500;white-space:nowrap}
  .badge.ok{background:var(--green-50);color:var(--green)} .badge.rev{background:var(--blue-50);color:var(--blue-600)}
  .badge.wip{background:var(--amber-50);color:var(--amber)} .badge.new{background:var(--border);color:var(--text)}
  .badge.blk{background:var(--accent-soft);color:var(--accent)}
  tr.tot td{font:700 17px var(--font-title);color:var(--title);background:var(--accent-soft);border-bottom:none}
  tr.tot td.n{color:var(--accent)}
  ul.alerts{margin:0;padding:16px 16px 16px 36px;display:grid;gap:6px}
  .vacio{padding:16px;color:var(--subtle);margin:0}
  footer{text-align:center;color:var(--subtle);font-size:13px;padding-bottom:24px}
  @media (max-width:640px){.kpis{grid-template-columns:repeat(2,1fr)}.header .user span{display:none}td.s{white-space:normal}}
</style>
</head>
<body>
  <header class="header">
    {{{logo}}}
    <span class="module">{{{E(o.Title)}}}</span>
    <span class="spacer"></span>
    {{{team}}}
  </header>
  <main>
    <section class="welcome">
      <h1>{{{E(r.Sprint.Name)}}} · <span>{{{E(r.Person ?? "resumen")}}}</span></h1>
      <p>{{{Range(r)}}} · generado el {{{ArgentinaClock.Today:dd/MM/yyyy}}}</p>
    </section>
""");

        var done = r.InGroup(StoryGroup.Done).Count() + r.InGroup(StoryGroup.MyPartDone).Count();
        var review = r.InGroup(StoryGroup.Review).Count();
        h.Append($"""
    <section class="kpis" aria-label="Resumen">
      <div class="kpi"><b>{H(r.TotalMinutes)}</b><span>Horas cargadas</span></div>
      <div class="kpi"><b>{r.Stories.Count}</b><span>Historias trabajadas</span></div>
      <div class="kpi"><b>{done}</b><span>Terminadas (o mi parte)</span></div>
      <div class="kpi"><b>{review}</b><span>En aprobación de código</span></div>
    </section>
""");

        if (r.TotalMinutes > 0)
        {
            var otherLegend = r.OtherMinutes > 0 ? $"<span style=\"--k:var(--gray-300)\">Otros · {H(r.OtherMinutes)}</span>" : "";
            string Pct(int m) => (100.0 * m / r.TotalMinutes).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            h.Append($"""
    <section aria-label="En qué se fueron las horas">
      <div class="bar" role="img" aria-label="HU {H(r.StoryMinutes)}, ceremonias {H(r.CeremonyMinutes)}, otros {H(r.OtherMinutes)}">
        <i style="width:{Pct(r.StoryMinutes)}%;background:var(--accent)"></i>
        <i style="width:{Pct(r.CeremonyMinutes)}%;background:var(--blue-600)"></i>
        <i style="width:{Pct(r.OtherMinutes)}%;background:var(--gray-300)"></i>
      </div>
      <div class="legend">
        <span style="--k:var(--accent)">Historias · {H(r.StoryMinutes)}</span>
        <span style="--k:var(--blue-600)">Ceremonias · {H(r.CeremonyMinutes)}</span>
        {otherLegend}
      </div>
    </section>
""");
        }

        // Review
        string[] colors = ["var(--green)", "var(--green)", "var(--blue-600)", "var(--amber)", "var(--gray-300)"];
        h.Append("""
    <section>
      <h2>Review <small>qué se hizo</small></h2>
      <div class="card"><table><tbody>
""");
        foreach (var (group, _, title) in Groups)
        {
            var stories = r.InGroup(group).ToList();
            if (stories.Count == 0) continue;
            h.Append($"<tr class=\"grupo\" style=\"--k:{colors[(int)group]}\"><td colspan=\"2\">{E(title)}</td><td class=\"n\">{H(stories.Sum(s => s.MyMinutes))}</td></tr>\n");
            foreach (var s in stories)
            {
                h.Append($"<tr class=\"hu\"><td>{E(s.Story.Summary)}<span class=\"meta\">{Link(s.Story.Key)} · {E(Estimate(s.Story))}{E(Owner(s))}</span></td>" +
                         $"<td class=\"s\">{Badge(s.Story.Status, s.Story.StatusCategory)}</td><td class=\"n\">{H(s.MyMinutes)}</td></tr>\n");
                foreach (var sub in s.Subtasks)
                    h.Append($"<tr class=\"sub\"><td>{E(sub.Item.Summary)}<span class=\"meta\">{Link(sub.Item.Key)} · {E(sub.Item.IssueType)}</span></td>" +
                             $"<td class=\"s\">{Badge(sub.Item.Status, sub.Item.StatusCategory)}</td><td class=\"n\">{H(sub.MyMinutes)}</td></tr>\n");
            }
        }
        if (r.Ceremonies.Count > 0)
        {
            h.Append($"<tr class=\"grupo\" style=\"--k:var(--blue-600)\"><td colspan=\"2\">Ceremonias</td><td class=\"n\">{H(r.CeremonyMinutes)}</td></tr>\n");
            foreach (var c in r.Ceremonies)
                h.Append($"<tr class=\"sub\"><td>{E(c.Item.Summary)}<span class=\"meta\">{Link(c.Item.Key)}</span></td><td></td><td class=\"n\">{H(c.Minutes)}</td></tr>\n");
        }
        if (r.Other.Count > 0)
        {
            h.Append($"<tr class=\"grupo\" style=\"--k:var(--gray-300)\"><td colspan=\"2\">Otros (fuera de las historias del sprint)</td><td class=\"n\">{H(r.OtherMinutes)}</td></tr>\n");
            foreach (var x in r.Other)
                h.Append($"<tr class=\"sub\"><td>{E(x.Item.Summary)}<span class=\"meta\">{Link(x.Item.Key)}</span></td><td class=\"s\">{Badge(x.Item.Status, x.Item.StatusCategory)}</td><td class=\"n\">{H(x.Minutes)}</td></tr>\n");
        }
        h.Append($"<tr class=\"tot\"><td colspan=\"2\">Total cargado en el sprint</td><td class=\"n\">{H(r.TotalMinutes)}</td></tr>\n");
        h.Append("      </tbody></table></div>\n    </section>\n");

        // Planning
        var carry = r.CarryOver.ToList();
        h.Append("""
    <section>
      <h2>Planning <small>qué sigue</small></h2>
      <div class="card"><table><tbody>
""");
        h.Append("<tr class=\"grupo\" style=\"--k:var(--amber)\"><td colspan=\"2\">Siguen en el próximo sprint</td><td class=\"n\"></td></tr>\n");
        if (carry.Count == 0) h.Append("<tr class=\"sub\"><td colspan=\"3\">Nada: todas las historias quedaron terminadas.</td></tr>\n");
        foreach (var s in carry)
            h.Append($"<tr class=\"hu\"><td>{E(s.Story.Summary)}<span class=\"meta\">{Link(s.Story.Key)} · {E(Estimate(s.Story))}{E(Owner(s))}</span></td>" +
                     $"<td class=\"s\">{Badge(s.Story.Status, s.Story.StatusCategory)}</td><td class=\"n\"></td></tr>\n");
        if (r.Next.Count > 0)
        {
            h.Append("<tr class=\"grupo\" style=\"--k:var(--gray-300)\"><td colspan=\"2\">Ya asignadas para más adelante</td><td class=\"n\"></td></tr>\n");
            foreach (var n in r.Next)
                h.Append($"<tr class=\"hu\"><td>{E(n.Summary)}<span class=\"meta\">{Link(n.Key)} · {E(Estimate(n))}</span></td>" +
                         $"<td class=\"s\">{Badge(n.Status, n.StatusCategory)}</td><td class=\"n\"></td></tr>\n");
        }
        h.Append("      </tbody></table></div>\n    </section>\n");

        if (r.Alerts.Count > 0)
        {
            h.Append("    <section>\n      <h2>Para conversar</h2>\n      <div class=\"card\"><ul class=\"alerts\">\n");
            foreach (var a in r.Alerts) h.Append($"<li>{E(a)}</li>\n");
            h.Append("      </ul></div>\n    </section>\n");
        }

        h.Append($"""
  </main>
  <footer>{E(o.FooterText)}</footer>
</body>
</html>
""");
        return h.ToString();
    }
}
