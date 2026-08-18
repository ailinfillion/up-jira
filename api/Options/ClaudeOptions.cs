namespace UpJira.Api.Options;

public class ClaudeOptions
{
    public const string SectionName = "Claude";

    public required string ApiKey { get; set; }
    public string Model { get; set; } = "claude-sonnet-5";
    public int MaxTokens { get; set; } = 4096;
    // Cargas de lote (varios días x varias subtareas) necesitan bastantes más pasos que un pedido
    // suelto: crear subtarea + cargar horas son 2 llamadas por ítem, más 1 chequeo por día.
    public int MaxToolIterations { get; set; } = 60;
}
