using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocalRag.Core.Ollama;

/// <summary>
/// Calls POST /api/chat on Ollama.
/// AskAsync sends stream = false and gets one JSON object back.
/// StreamAsync sends stream = true and gets one JSON object per line. Each has message.content, and the last has done = true.
/// </summary>
public sealed class OllamaChatModel(HttpClient http, OllamaOptions options) : IChatModel
{
    public async Task<string> AskAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        using var content = JsonContent.Create(BuildRequest(messages, stream: false));
        using var response = await OllamaHttp.PostAsync(http, "/api/chat", content, options.ChatModel, streaming: false, cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<ChatChunk>(cancellationToken)
            ?? throw new OllamaException("Ollama sent an empty chat reply.");
        if (result.Error is not null)
        {
            throw new OllamaException($"Ollama error: {result.Error}");
        }
        return result.Message?.Content ?? "";
    }

    public async IAsyncEnumerable<string> StreamAsync(
        IReadOnlyList<ChatMessage> messages,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var content = JsonContent.Create(BuildRequest(messages, stream: true));
        using var response = await OllamaHttp.PostAsync(http, "/api/chat", content, options.ChatModel, streaming: true, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var chunk = JsonSerializer.Deserialize<ChatChunk>(line)
                ?? throw new OllamaException("Ollama sent an empty chat line.");
            if (chunk.Error is not null)
            {
                throw new OllamaException($"Ollama error: {chunk.Error}");
            }
            if (!string.IsNullOrEmpty(chunk.Message?.Content))
            {
                yield return chunk.Message.Content;
            }
            if (chunk.Done)
            {
                yield break;
            }
        }
    }

    private ChatRequest BuildRequest(IReadOnlyList<ChatMessage> messages, bool stream) => new(
        options.ChatModel,
        messages.Select(m => new WireMessage(m.Role, m.Content)).ToList(),
        stream,
        new WireOptions(options.NumCtx, options.Temperature));

    private sealed record ChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] List<WireMessage> Messages,
        [property: JsonPropertyName("stream")] bool Stream,
        [property: JsonPropertyName("options")] WireOptions Options);

    private sealed record WireMessage(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content);

    private sealed record WireOptions(
        [property: JsonPropertyName("num_ctx")] int NumCtx,
        [property: JsonPropertyName("temperature")] double Temperature);

    private sealed record ChatChunk(
        [property: JsonPropertyName("message")] WireMessage? Message,
        [property: JsonPropertyName("done")] bool Done,
        [property: JsonPropertyName("error")] string? Error);
}
