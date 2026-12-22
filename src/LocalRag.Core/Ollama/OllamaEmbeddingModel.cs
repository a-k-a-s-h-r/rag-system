using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocalRag.Core.Ollama;

/// <summary>Calls POST /api/embed on Ollama.</summary>
public sealed class OllamaEmbeddingModel(HttpClient http, OllamaOptions options) : IEmbeddingModel
{
    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        if (texts.Count == 0)
        {
            return [];
        }

        var body = new EmbedRequest(options.EmbeddingModel, texts);
        using var content = JsonContent.Create(body);
        using var response = await OllamaHttp.PostAsync(http, "/api/embed", content, options.EmbeddingModel, streaming: false, cancellationToken);

        var result = await response.Content.ReadFromJsonAsync<EmbedResponse>(cancellationToken)
            ?? throw new OllamaException("Ollama sent an empty embedding reply.");
        if (result.Embeddings is null || result.Embeddings.Count != texts.Count)
        {
            throw new OllamaException(
                $"Expected {texts.Count} vectors from Ollama but got {result.Embeddings?.Count ?? 0}.");
        }
        return result.Embeddings;
    }

    private sealed record EmbedRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input")] IReadOnlyList<string> Input);

    private sealed record EmbedResponse(
        [property: JsonPropertyName("embeddings")] List<float[]>? Embeddings);
}
