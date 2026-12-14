using System.Text.Json;

namespace HireMe.Services.Ai;

public record AiToolDefinition(
    string Name,
    string Description,
    object ParametersSchema);

public interface IAiToolExecutor
{
    IReadOnlyList<AiToolDefinition> Tools { get; }
    Task<string> ExecuteAsync(string toolName, JsonElement arguments, CancellationToken cancellationToken = default);
}

public record ExtractedVirtualDocument(
    string Name,
    string Kind,
    List<string> Pages,
    string FullText)
{
    public int CharCount => FullText.Length;
    public int PageCount => Pages.Count;
}
