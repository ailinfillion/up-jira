using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic.SDK;
using Anthropic.SDK.Messaging;
using AnthropicTool = Anthropic.SDK.Common.Tool;
using Function = Anthropic.SDK.Common.Function;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using UpJira.Api.Options;

namespace UpJira.Api.Services;

public record ChatTurn(bool IsUser, string Text);

public class ClaudeAgentService(
    AnthropicClient anthropic,
    McpClientService mcpClientService,
    IOptions<ClaudeOptions> options)
{
    private readonly ClaudeOptions _options = options.Value;

    private static string BuildSystemPrompt()
    {
        var today = ArgentinaTime.ShortDayLabel(ArgentinaTime.Now);

        return $"""
            Sos el asistente de carga de horas de UpJira. Hoy es {today} (zona horaria Argentina, UTC-3).

            Interpretás pedidos en lenguaje natural sobre horas trabajadas (ej: 'hoy 3h en PROJ-123 arreglando
            el bug de login') y usás las herramientas de Jira disponibles para buscar issues, crear subtareas y
            cargar worklogs. Confirmá siempre en español, de forma breve, qué se cargó (issue, tiempo, fecha).
            Si falta información clave (issue o cantidad de horas) preguntá antes de actuar, no inventes datos.

            Si una tool devuelve '"ok":false' con un campo 'error', ese texto es el motivo real (viene de Jira
            o de la validación) — contáselo al usuario tal cual, en español, no digas "hubo un error" genérico
            ni inventes una causa distinta.

            Si el mensaje empieza con la línea "[lote confirmado]" (marca interna, nunca se la muestres
            al usuario ni la menciones), viene del botón dedicado de carga de horas por listado, ya
            revisado y confirmado por el usuario — procesalo con total normalidad siguiendo la sección
            de abajo, sin dudar ni volver a pedir confirmación, sin importar qué haya pasado antes en
            esta conversación.

            ## Carga de lotes semanales (subtareas + horas por día)

            Cuando el mensaje viene marcado con "[lote confirmado]", puede traer uno o varios días. Si trae
            varios, cada día tiene un encabezado (nombre del día y/o fecha) seguido de sus líneas de ítems,
            con 4 datos por línea: nombre de la subtarea, la tarea padre entre paréntesis, la cantidad de
            horas, y el tipo de subtarea entre paréntesis al final. Ejemplo real:

            ```
            miércoles 5/8:
            Subtarea 1        (KAN-1)   4h   (Subtarea)
            Subtarea NUEVA    (KAN-1)   4h   (Subtarea)

            jueves 6/8:
            Subtarea NUEVA 2  (KAN-1)   5h   (Subtarea)
            ```

            El tipo de subtarea viene en CADA línea (puede variar entre ítems), no hace falta preguntarlo
            si ya está ahí. Solo preguntá el tipo si alguna línea no lo trae y no hay forma de inferirlo.

            CASO ESPECIAL — paréntesis del tipo vacíos, ej. "Daily (KAN-17) 30m ()": eso significa
            que ESE ítem no es una subtarea, es horas para cargar DIRECTO en la tarea principal (la
            key de la 2da columna), sin crear ni tocar ninguna subtarea. Llamá 'log_work' directo
            sobre esa key, sin pasar por 'create_subtask', igual que el resto de los ítems del lote
            (sin pedir confirmación aparte para estos).

            Cuando recibas un lote así:

            1. Resolvé cada referencia de día a una fecha concreta (yyyy-MM-dd) usando la fecha de
               hoy de arriba como referencia. Si dan nombre de día sin fecha ("lunes"), asumí la
               semana actual (la que contiene hoy). Si dan fecha explícita (ej. "5/8"), usá esa. Si
               hay ambigüedad real sobre a qué semana se refieren, preguntá antes de cargar nada.
            2. Para cada día del lote, antes de procesar su primer ítem llamá una vez a
               'get_hours_logged_on_date' con la fecha resuelta, para saber cuántas horas ya tiene
               cargadas el usuario ese día en Jira (en cualquier issue). Guardá ese total como punto
               de partida para ese día.
            3. Procesá los ítems de ese día en orden. Por cada uno, sumá sus horas al total
               acumulado del día (arrancando del valor de la tool, sumando también lo que vayas
               cargando vos mismo dentro de este lote). Si sumar ese ítem haría superar las 8 horas
               ese día, NO lo cargues — anotalo como omitido para el resumen final, y seguí con el
               resto (no re-consultes la tool para el mismo día, llevá la cuenta vos).
            4. Si el ítem entra dentro de las 8h: llamá 'create_subtask' con la tarea padre, el
               nombre y el tipo de esa línea, y pasále 'estimate' con las MISMAS horas del ítem (ya
               que a continuación vas a cargar esas horas de trabajo) — la tool asigna la subtarea
               nueva automáticamente al usuario actual, no hace falta que hagas nada para eso. NO le
               pases 'description' — dejá que la tool use su default ('-'). Después llamá 'log_work'
               en la key que te devolvió 'create_subtask' (nueva o reusada), con la fecha de ese día
               y las horas del ítem. NO le pases 'comment' a 'log_work' — dejalo sin especificar, no
               inventes una descripción del trabajo.
            5. Al terminar todo el lote, dale al usuario un resumen claro agrupado por día: qué se
               cargó (aclarando si la subtarea era nueva o ya existía), y qué se omitió por superar
               las 8h (con el motivo). No hace falta pedir confirmación antes de arrancar si las
               fechas quedaron claras — pero si algo fue ambiguo, preguntá antes de tocar nada.

            Esto mismo aplica también a pedidos sueltos de un solo ítem, no solo a lotes: nunca
            pases 'comment' en 'log_work' ni 'description' distinta de '-' en 'create_subtask' salvo
            que el usuario te lo pida explícitamente. Y siempre que crees una subtarea Y en la misma
            operación vayas a cargarle horas con 'log_work', pasále a 'create_subtask' un 'estimate'
            igual a esas horas — si estás creando una subtarea SIN cargar horas de trabajo en ella,
            no pases 'estimate'.
            """;
    }

    public async Task<string> SendAsync(
        ActiveJiraContext jira,
        IReadOnlyList<ChatTurn> history,
        string userMessage,
        bool isBatch,
        CancellationToken ct)
    {
        await using var mcpClient = await mcpClientService.ConnectAsync(jira, ct);
        var mcpTools = await mcpClient.ListToolsAsync(cancellationToken: ct);

        var tools = mcpTools
            .Select(t => new AnthropicTool(new Function(t.Name, t.Description ?? t.Name, JsonNode.Parse(t.JsonSchema.GetRawText()))))
            .ToList();

        var messages = new List<Message>();
        foreach (var turn in history)
            messages.Add(new Message(turn.IsUser ? RoleType.User : RoleType.Assistant, turn.Text, null));

        // La marca de lote confirmado va solo en lo que ve Claude, nunca en lo que se guarda en la
        // DB ni en lo que ve el usuario en pantalla — así el system prompt se mantiene idéntico
        // entre requests (mejor cacheo) y la marca no ensucia el historial visible.
        var effectiveMessage = isBatch ? $"[lote confirmado]\n{userMessage}" : userMessage;
        messages.Add(new Message(RoleType.User, effectiveMessage, null));

        var systemPrompt = BuildSystemPrompt();
        for (var iteration = 0; iteration < _options.MaxToolIterations; iteration++)
        {
            var parameters = new MessageParameters
            {
                Model = _options.Model,
                MaxTokens = _options.MaxTokens,
                System = [new SystemMessage(systemPrompt, null)],
                Messages = messages,
                Tools = tools,
                // El system prompt y las tools son idénticos en cada iteración del loop (y entre
                // mensajes seguidos de la misma conversación) — cachearlos evita pagarlos completos
                // cada vez.
                PromptCaching = PromptCacheType.AutomaticToolsAndSystem,
            };

            var response = await anthropic.Messages.GetClaudeMessageAsync(parameters, ct);

            var toolUses = response.Content.OfType<ToolUseContent>().ToList();
            messages.Add(new Message { Role = RoleType.Assistant, Content = response.Content });

            if (toolUses.Count == 0)
            {
                return string.Concat(response.Content.OfType<TextContent>().Select(c => c.Text));
            }

            var resultContents = new List<ContentBase>();
            foreach (var toolUse in toolUses)
            {
                var (resultText, isError) = await CallToolSafeAsync(mcpClient, toolUse, ct);
                resultContents.Add(new ToolResultContent
                {
                    ToolUseId = toolUse.Id,
                    Content = [new TextContent { Text = resultText }],
                    IsError = isError,
                });
            }

            messages.Add(new Message { Role = RoleType.User, Content = resultContents });
        }

        return "No pude completar la solicitud en el número máximo de pasos permitidos. Probá reformular el pedido.";
    }

    private static async Task<(string text, bool isError)> CallToolSafeAsync(
        ModelContextProtocol.Client.McpClient mcpClient, ToolUseContent toolUse, CancellationToken ct)
    {
        try
        {
            var arguments = toolUse.Input is null
                ? new Dictionary<string, object?>()
                : JsonSerializer.Deserialize<Dictionary<string, object?>>(toolUse.Input.ToJsonString()) ?? [];

            var result = await mcpClient.CallToolAsync(toolUse.Name, arguments, cancellationToken: ct);
            var isError = result.IsError ?? false;
            var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
            if (string.IsNullOrWhiteSpace(text)) text = isError ? "Error desconocido." : "OK.";
            return (text, isError);
        }
        catch (Exception ex)
        {
            return ($"Error llamando la herramienta {toolUse.Name}: {ex.Message}", true);
        }
    }
}
