using System.Text.Json;

namespace LocalRag.Core.Ollama;

/// <param name="Reachable">Ollama answered.</param>
/// <param name="MissingModels">Models we need that Ollama does not have.</param>
/// <param name="Message">What is wrong and what to do, or "ready".</param>
public sealed record OllamaHealthResult(bool Reachable, IReadOnlyList<string> MissingModels, string Message)
{
    public bool Ok => Reachable && MissingModels.Count == 0;
}

/// <summary>Asks Ollama which models it has (GET /api/tags), so the page can say what is wrong before a question fails.</summary>
public static class OllamaHealth
{
    public static async Task<OllamaHealthResult> CheckAsync(
        HttpClient http,
        OllamaOptions options,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(3));

        List<string> names;
        try
        {
            using var response = await http.GetAsync("/api/tags", limit.Token);
            if (!response.IsSuccessStatusCode)
            {
                return new OllamaHealthResult(false, [], $"Ollama answered with status {(int)response.StatusCode}.");
            }
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token));
            names = document.RootElement.GetProperty("models").EnumerateArray()
                .Select(m => m.GetProperty("name").GetString() ?? "")
                .ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException
                                       || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new OllamaHealthResult(false, [], $"Could not reach Ollama at {http.BaseAddress}. Is the Ollama app running?");
        }

        var missing = new[] { options.ChatModel, options.EmbeddingModel }
            .Distinct()
            .Where(model => !names.Any(name => Matches(name, model)))
            .ToList();
        var message = missing.Count == 0
            ? "ready"
            : $"Ollama is running but is missing: {string.Join(", ", missing)}. Run: {string.Join("; ", missing.Select(m => $"ollama pull {m}"))}";
        return new OllamaHealthResult(true, missing, message);
    }

    // "nomic-embed-text" means "nomic-embed-text:latest". A name with a tag must match exactly.
    private static bool Matches(string installed, string wanted) =>
        string.Equals(installed, wanted, StringComparison.OrdinalIgnoreCase)
        || (!wanted.Contains(':') && string.Equals(installed, wanted + ":latest", StringComparison.OrdinalIgnoreCase));
}
